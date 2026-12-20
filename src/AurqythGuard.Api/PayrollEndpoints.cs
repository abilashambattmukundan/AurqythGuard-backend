using System.Text.Json;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class PayrollEndpoints
{
    public static IEndpointRouteBuilder MapPayrollEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/payroll");
        api.MapGet("", List).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/employees", ListEmployees).RequireAuthorization("permission:payroll.manage");
        api.MapPost("/calculate", Calculate).RequireAuthorization("permission:payroll.manage");
        api.MapPost("/{payrollId:guid}/publish", Publish).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/{payrollId:guid}/breakdown", GetBreakdown).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/me/{payrollId:guid}/breakdown", GetMyBreakdown).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListEmployees(
        AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();

        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!scope.Allowed) return Results.Forbid();

        var query = db.Employees.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.Status == EmploymentStatus.Active);
        if (scope.AllowedBranchIds is not null)
            query = query.Where(x => scope.AllowedBranchIds.Contains(x.BranchId));

        var items = await query.OrderBy(x => x.FirstName).ThenBy(x => x.LastName).ThenBy(x => x.EmployeeCode)
            .Select(x => new { x.Id, x.EmployeeCode, x.FirstName, x.LastName, fullName = (x.FirstName + " " + x.LastName).Trim() })
            .ToListAsync(ct);
        return Results.Ok(new { items, total = items.Count });
    }

    private static async Task<IResult> List(
        int? year, int? month, int page, int pageSize,
        AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (year is not null && year is < 2000 or > 2200)
            return Results.BadRequest(new ApiError("invalid_period", "Payroll year is invalid.", null));
        if (month is not null && month is < 1 or > 12)
            return Results.BadRequest(new ApiError("invalid_period", "Payroll month is invalid.", null));
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize == 0 ? 50 : pageSize, 1, 100);

        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!scope.Allowed) return Results.Forbid();

        var query = from payroll in db.PayrollRecords.AsNoTracking()
                    join employee in db.Employees.AsNoTracking()
                        on new { payroll.TenantId, payroll.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                    where payroll.TenantId == actor.TenantId
                    select new { payroll, employee.BranchId, employee.EmployeeCode, employee.FirstName, employee.LastName };
        if (year.HasValue) query = query.Where(x => x.payroll.Year == year.Value);
        if (month.HasValue) query = query.Where(x => x.payroll.Month == month.Value);
        if (scope.AllowedBranchIds is not null)
            query = query.Where(x => scope.AllowedBranchIds.Contains(x.BranchId));

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.payroll.Year).ThenByDescending(x => x.payroll.Month)
            .ThenBy(x => x.EmployeeCode).ThenBy(x => x.payroll.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.payroll.Id, x.payroll.EmployeeId, employeeName = (x.FirstName + " " + x.LastName).Trim(),
                x.payroll.Year, x.payroll.Month, x.payroll.GrossAmount, x.payroll.DeductionAmount,
                x.payroll.NetAmount, x.payroll.Currency, x.payroll.Reference, x.payroll.State,
                x.payroll.PublishedAt
            }).ToListAsync(ct);
        return Results.Ok(new { items, total, page, pageSize });
    }

    private static async Task<IResult> Calculate(
        CalculatePayrollRequest request,
        AppDbContext db,
        ICurrentActor actor,
        AuditWriter audit,
        HttpContext http,
        CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (request.Year is < 2000 or > 2200 || request.Month is < 1 or > 12)
            return Results.BadRequest(new ApiError("invalid_period", "Payroll year or month is invalid.", null));
        if (string.IsNullOrWhiteSpace(request.Currency) || request.Currency.Trim().Length != 3 ||
            !request.Currency.Trim().All(char.IsAsciiLetter) ||
            string.IsNullOrWhiteSpace(request.Reference) || request.Reference.Trim().Length > 120)
            return Results.BadRequest(new ApiError("invalid_payroll_metadata", "A three-letter currency and payroll reference are required.", null));

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.EmployeeId && x.TenantId == actor.TenantId, ct);
        if (employee is null) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct)).Allowed)
            return Results.NotFound();
        if (employee.Status != EmploymentStatus.Active)
            return Results.Conflict(new ApiError("employee_inactive", "Payroll can only be calculated for an active employee.", null));

        PayrollCalculationResult calculation;
        try
        {
            calculation = PayrollCalculator.Calculate(
                request.MonthlyBasic, request.PaidDays, request.PayableDays, request.Components ?? []);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new ApiError("invalid_payroll_components", "Payroll inputs or component configuration are invalid.", null));
        }
        catch (InvalidOperationException exception)
        {
            return Results.UnprocessableEntity(new ApiError("payroll_calculation_rejected", exception.Message, null));
        }

        var snapshot = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            calculatedAt = DateTimeOffset.UtcNow,
            calculation.MonthlyBasic,
            calculation.ProratedBasic,
            calculation.PaidDays,
            calculation.PayableDays,
            calculation.GrossEarnings,
            calculation.EmployeeDeductions,
            calculation.EmployerContributions,
            calculation.NetPay,
            statutoryDisclaimer = "Statutory rates and applicability are tenant-configured inputs. Verify current legal rules before payroll approval.",
            lines = calculation.Lines
        });

        var payroll = new PayrollRecord(
            actor.TenantId.Value, request.EmployeeId, request.Year, request.Month,
            calculation.GrossEarnings, calculation.EmployeeDeductions,
            request.Currency.Trim().ToUpperInvariant(), request.Reference.Trim(), snapshot);
        db.PayrollRecords.Add(payroll);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Results.Conflict(new ApiError("payroll_period_exists", "A payroll record already exists for this employee and period, or a persistence constraint was violated.", null));
        }

        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "payroll.calculated", "payroll", payroll.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Created($"/api/v1/payroll/{payroll.Id}/breakdown", new
        {
            payroll.Id, payroll.EmployeeId, payroll.Year, payroll.Month, payroll.Currency,
            payroll.Reference, payroll.State, calculation.MonthlyBasic, calculation.ProratedBasic,
            calculation.PaidDays, calculation.PayableDays, calculation.GrossEarnings,
            calculation.EmployeeDeductions, calculation.EmployerContributions, calculation.NetPay,
            lines = calculation.Lines
        });
    }

    private static async Task<IResult> Publish(
        Guid payrollId, AppDbContext db, ICurrentActor actor, AuditWriter audit,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var payroll = await db.PayrollRecords
            .FirstOrDefaultAsync(x => x.Id == payrollId && x.TenantId == actor.TenantId, ct);
        if (payroll is null) return Results.NotFound();
        var branchId = await db.Employees.AsNoTracking()
            .Where(x => x.Id == payroll.EmployeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (branchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct)).Allowed)
            return Results.NotFound();
        try
        {
            payroll.Publish();
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new ApiError("payroll_not_draft", "Only draft payroll records can be published.", null));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new ApiError("payroll_concurrent_update", "The payroll record changed concurrently. Refresh and retry.", null));
        }
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "payroll.published", "payroll", payroll.Id.ToString(), http.TraceIdentifier, ct);
        return Results.Ok(new { payroll.Id, payroll.State, payroll.PublishedAt });
    }

    private static async Task<IResult> GetBreakdown(
        Guid payrollId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var payroll = await db.PayrollRecords.AsNoTracking()
            .Where(x => x.Id == payrollId && x.TenantId == actor.TenantId)
            .Select(x => new { x.Id, x.EmployeeId, x.Year, x.Month, x.GrossAmount, x.DeductionAmount, x.NetAmount, x.Currency, x.Reference, x.State, x.PublishedAt, x.BreakdownJson })
            .FirstOrDefaultAsync(ct);
        if (payroll is null) return Results.NotFound();
        var employeeBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == payroll.EmployeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (employeeBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct)).Allowed)
            return Results.NotFound();
        return Results.Ok(new
        {
            payroll.Id, payroll.EmployeeId, payroll.Year, payroll.Month, payroll.GrossAmount,
            payroll.DeductionAmount, payroll.NetAmount, payroll.Currency, payroll.Reference,
            payroll.State, payroll.PublishedAt,
            breakdown = payroll.BreakdownJson is null ? (JsonElement?)null : JsonDocument.Parse(payroll.BreakdownJson).RootElement
        });
    }

    private static async Task<IResult> GetMyBreakdown(
        Guid payrollId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var payroll = await db.PayrollRecords.AsNoTracking()
            .Where(x => x.Id == payrollId && x.TenantId == actor.TenantId &&
                        x.EmployeeId == actor.EmployeeId && x.State == "Published")
            .Select(x => new { x.Id, x.Year, x.Month, x.GrossAmount, x.DeductionAmount, x.NetAmount, x.Currency, x.Reference, x.PublishedAt, x.BreakdownJson })
            .FirstOrDefaultAsync(ct);
        if (payroll is null) return Results.NotFound();
        return Results.Ok(new
        {
            payroll.Id, payroll.Year, payroll.Month, payroll.GrossAmount,
            payroll.DeductionAmount, payroll.NetAmount, payroll.Currency,
            payroll.Reference, payroll.PublishedAt,
            breakdown = payroll.BreakdownJson is null ? (JsonElement?)null : JsonDocument.Parse(payroll.BreakdownJson).RootElement
        });
    }
}

public sealed record CalculatePayrollRequest(
    Guid EmployeeId,
    int Year,
    int Month,
    decimal MonthlyBasic,
    int PaidDays,
    int PayableDays,
    string Currency,
    string Reference,
    IReadOnlyList<PayrollComponentInput>? Components);
