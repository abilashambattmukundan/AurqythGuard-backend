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
        api.MapGet("/salary-structures", ListSalaryStructures).RequireAuthorization("permission:payroll.structure.manage");
        api.MapPost("/salary-structures", CreateSalaryStructure).RequireAuthorization("permission:payroll.structure.manage");
        api.MapPost("/salary-structures/{structureId:guid}/deactivate", DeactivateSalaryStructure).RequireAuthorization("permission:payroll.structure.manage");
        api.MapGet("/tax-configurations", ListTaxConfigurations).RequireAuthorization("permission:payroll.tax.manage");
        api.MapPost("/tax-configurations", CreateTaxConfiguration).RequireAuthorization("permission:payroll.tax.manage");
        api.MapPost("/tax-configurations/{configurationId:guid}/deactivate", DeactivateTaxConfiguration).RequireAuthorization("permission:payroll.tax.manage");
        api.MapGet("/employees", ListEmployees).RequireAuthorization("permission:payroll.manage");
        api.MapPost("/calculate", Calculate).RequireAuthorization("permission:payroll.manage");
        api.MapPost("/{payrollId:guid}/publish", Publish).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/{payrollId:guid}/breakdown", GetBreakdown).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/{payrollId:guid}/payslip.pdf", DownloadPayslip).RequireAuthorization("permission:payroll.manage");
        api.MapGet("/me", ListMyPayroll).RequireAuthorization();
        api.MapGet("/me/{payrollId:guid}/pdf", DownloadMyPayslip).RequireAuthorization();
        api.MapGet("/me/{payrollId:guid}/breakdown", GetMyBreakdown).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListTaxConfigurations(
        Guid? branchId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!scope.Allowed) return Results.Forbid();
        var query = db.PayrollTaxConfigurations.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (scope.AllowedBranchIds is not null) query = query.Where(x => scope.AllowedBranchIds.Contains(x.BranchId));
        if (branchId.HasValue) query = query.Where(x => x.BranchId == branchId.Value);
        var items = await query.OrderBy(x => x.BranchId).ThenByDescending(x => x.EffectiveFrom)
            .Select(x => new { x.Id, x.BranchId, x.Name, x.EffectiveFrom, x.EffectiveTo,
                x.ComponentsJson, x.IsActive, x.Version, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items, total = items.Count });
    }

    private static async Task<IResult> CreateTaxConfiguration(
        CreatePayrollTaxConfigurationRequest request, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (request.BranchId == Guid.Empty) return Results.BadRequest(new ApiError("invalid_tax_configuration", "A branch is required.", null));
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();

        PayrollTaxConfiguration configuration;
        try
        {
            configuration = new PayrollTaxConfiguration(actor.TenantId.Value, request.BranchId,
                request.Name, request.EffectiveFrom, request.EffectiveTo,
                JsonSerializer.Serialize(request.Components ?? []), actor.UserId.Value);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new ApiError("invalid_tax_configuration", exception.Message, null));
        }
        catch (JsonException)
        {
            return Results.BadRequest(new ApiError("invalid_tax_configuration", "Tax component data is invalid.", null));
        }

        db.PayrollTaxConfigurations.Add(configuration);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/payroll/tax-configurations/{configuration.Id}", new
        {
            configuration.Id, configuration.BranchId, configuration.Name, configuration.EffectiveFrom,
            configuration.EffectiveTo, configuration.ComponentsJson, configuration.IsActive,
            configuration.Version, configuration.CreatedAt
        });
    }

    private static async Task<IResult> DeactivateTaxConfiguration(
        Guid configurationId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var configuration = await db.PayrollTaxConfigurations
            .FirstOrDefaultAsync(x => x.Id == configurationId && x.TenantId == actor.TenantId, ct);
        if (configuration is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, configuration.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        configuration.Deactivate();
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { configuration.Id, configuration.IsActive, configuration.Version, configuration.UpdatedAt });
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
            .Select(x => new { x.Id, x.BranchId, x.EmployeeCode, x.FirstName, x.LastName, fullName = (x.FirstName + " " + x.LastName).Trim() })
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

        var periodStart = new DateOnly(request.Year, request.Month, 1);
        var salaryStructure = await db.PayrollSalaryStructures.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.BranchId == employee.BranchId &&
                        x.IsActive && x.EffectiveFrom <= periodStart &&
                        (x.EffectiveTo == null || x.EffectiveTo >= periodStart) &&
                        (x.EmployeeId == request.EmployeeId || x.EmployeeId == null))
            .OrderByDescending(x => x.EmployeeId != null)
            .ThenByDescending(x => x.EffectiveFrom)
            .ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);

        var monthlyBasic = salaryStructure?.MonthlyBasic ?? request.MonthlyBasic;
        var components = salaryStructure is null
            ? (request.Components ?? []).ToList()
            : JsonSerializer.Deserialize<List<PayrollComponentInput>>(salaryStructure.ComponentsJson) ?? [];
        var taxConfiguration = await db.PayrollTaxConfigurations.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.BranchId == employee.BranchId &&
                        x.IsActive && x.EffectiveFrom <= periodStart &&
                        (x.EffectiveTo == null || x.EffectiveTo >= periodStart))
            .OrderByDescending(x => x.EffectiveFrom).ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var taxComponents = taxConfiguration is null
            ? []
            : JsonSerializer.Deserialize<List<PayrollComponentInput>>(taxConfiguration.ComponentsJson) ?? [];
        components.AddRange(taxComponents);

        PayrollCalculationResult calculation;
        try
        {
            calculation = PayrollCalculator.Calculate(
                monthlyBasic, request.PaidDays, request.PayableDays, components);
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
            salaryStructureId = salaryStructure?.Id,
            salaryStructureVersion = salaryStructure?.Version,
            salaryStructureName = salaryStructure?.Name,
            taxConfigurationId = taxConfiguration?.Id,
            taxConfigurationVersion = taxConfiguration?.Version,
            taxConfigurationName = taxConfiguration?.Name,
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
            (salaryStructure?.Currency ?? request.Currency).Trim().ToUpperInvariant(), request.Reference.Trim(), snapshot);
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


    private static async Task<IResult> DownloadPayslip(
        Guid payrollId, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();

        var payroll = await db.PayrollRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == payrollId && x.TenantId == actor.TenantId && x.State == "Published", ct);
        if (payroll is null) return Results.NotFound();

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == payroll.EmployeeId && x.TenantId == actor.TenantId, ct);
        if (employee is null ||
            !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct)).Allowed)
            return Results.NotFound();

        if (string.IsNullOrWhiteSpace(payroll.BreakdownJson))
            return Results.Conflict(new ApiError("payslip_snapshot_missing", "The published payroll snapshot is unavailable.", null));

        var pdf = PayrollPayslipPdf.Render(employee, payroll);
        http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        http.Response.Headers.Pragma = "no-cache";
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "payroll.payslip.downloaded", "payroll",
            payroll.Id.ToString(), http.TraceIdentifier, ct);
        return Results.File(pdf, "application/pdf",
            $"payslip-{employee.EmployeeCode}-{payroll.Year}-{payroll.Month:00}.pdf");
    }

    private static async Task<IResult> ListMyPayroll(
        AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var items = await db.PayrollRecords.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.State == "Published")
            .OrderByDescending(x => x.Year).ThenByDescending(x => x.Month)
            .Select(x => new { x.Id, x.Year, x.Month, netAmount = x.NetAmount, x.Currency, state = x.State, x.PublishedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items, total = items.Count });
    }

    private static async Task<IResult> DownloadMyPayslip(
        Guid payrollId, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null || actor.UserId is null)
            return Results.Forbid();

        var payroll = await db.PayrollRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == payrollId &&
                x.TenantId == actor.TenantId &&
                x.EmployeeId == actor.EmployeeId &&
                x.State == "Published", ct);
        if (payroll is null) return Results.NotFound();

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId, ct);
        if (employee is null) return Results.NotFound();

        if (string.IsNullOrWhiteSpace(payroll.BreakdownJson))
            return Results.Conflict(new ApiError("payslip_snapshot_missing", "The published payroll snapshot is unavailable.", null));

        var pdf = PayrollPayslipPdf.Render(employee, payroll);
        http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        http.Response.Headers.Pragma = "no-cache";
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "payroll.payslip.self_service_downloaded",
            "payroll", payroll.Id.ToString(), http.TraceIdentifier, ct);
        return Results.File(pdf, "application/pdf",
            $"payslip-{employee.EmployeeCode}-{payroll.Year}-{payroll.Month:00}.pdf");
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

    private static async Task<IResult> ListSalaryStructures(
        Guid? branchId, Guid? employeeId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (employeeId.HasValue)
        {
            var employeeBranch = await db.Employees.AsNoTracking()
                .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
                .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (employeeBranch is null) return Results.NotFound();
            if (branchId.HasValue && branchId.Value != employeeBranch.Value) return Results.BadRequest();
            branchId = employeeBranch;
        }

        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
        if (!scope.Allowed) return Results.Forbid();
        var query = db.PayrollSalaryStructures.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (scope.AllowedBranchIds is not null) query = query.Where(x => scope.AllowedBranchIds.Contains(x.BranchId));
        if (branchId.HasValue) query = query.Where(x => x.BranchId == branchId.Value);
        if (employeeId.HasValue) query = query.Where(x => x.EmployeeId == employeeId || x.EmployeeId == null);
        var items = await query.OrderBy(x => x.BranchId).ThenBy(x => x.EmployeeId)
            .ThenByDescending(x => x.EffectiveFrom)
            .Select(x => new { x.Id, x.BranchId, x.EmployeeId, x.Name, x.MonthlyBasic, x.Currency,
                x.EffectiveFrom, x.EffectiveTo, x.ComponentsJson, x.IsActive, x.Version, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items, total = items.Count });
    }

    private static async Task<IResult> CreateSalaryStructure(
        CreatePayrollSalaryStructureRequest request, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (request.BranchId == Guid.Empty || string.IsNullOrWhiteSpace(request.Currency) ||
            request.Currency.Trim().Length != 3 || !request.Currency.Trim().All(char.IsAsciiLetter))
            return Results.BadRequest(new ApiError("invalid_salary_structure", "A branch and three-letter currency are required.", null));

        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        if (request.EmployeeId.HasValue && !await db.Employees.AsNoTracking()
            .AnyAsync(x => x.Id == request.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == request.BranchId, ct))
            return Results.NotFound();

        PayrollSalaryStructure structure;
        try
        {
            structure = new PayrollSalaryStructure(actor.TenantId.Value, request.BranchId, request.EmployeeId,
                request.Name, request.MonthlyBasic, request.Currency, request.EffectiveFrom, request.EffectiveTo,
                JsonSerializer.Serialize(request.Components ?? []), actor.UserId.Value);
        }
        catch (ArgumentException exception)
        {
            return Results.BadRequest(new ApiError("invalid_salary_structure", exception.Message, null));
        }

        db.PayrollSalaryStructures.Add(structure);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/payroll/salary-structures/{structure.Id}", new
        {
            structure.Id, structure.BranchId, structure.EmployeeId, structure.Name, structure.MonthlyBasic,
            structure.Currency, structure.EffectiveFrom, structure.EffectiveTo, structure.IsActive,
            structure.Version, structure.CreatedAt
        });
    }

    private static async Task<IResult> DeactivateSalaryStructure(
        Guid structureId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var structure = await db.PayrollSalaryStructures
            .FirstOrDefaultAsync(x => x.Id == structureId && x.TenantId == actor.TenantId, ct);
        if (structure is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, structure.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();
        structure.Deactivate();
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { structure.Id, structure.IsActive, structure.Version, structure.UpdatedAt });
    }

}

public sealed record CreatePayrollTaxConfigurationRequest(
    Guid BranchId,
    string Name,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<PayrollComponentInput>? Components);

public sealed record CreatePayrollSalaryStructureRequest(
    Guid BranchId,
    Guid? EmployeeId,
    string Name,
    decimal MonthlyBasic,
    string Currency,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    IReadOnlyList<PayrollComponentInput>? Components);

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
