using System.Security.Cryptography;
using System.Text;
using AurqythGuard.Api.Api;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Attendance;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Organization;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Identity;
using AurqythGuard.Domain.Scheduling;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Security;
using AurqythGuard.Api.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;

namespace AurqythGuard.Api;

public static class Endpoints
{
    public static IEndpointRouteBuilder MapAurqythGuardEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/health", () => Results.Ok(new { status = "ok", service = "aurqythguard-api", utc = DateTimeOffset.UtcNow })).AllowAnonymous();
        api.MapPost("/identity/bootstrap-owner", BootstrapTenantOwner).AllowAnonymous().RequireRateLimiting("bootstrap");
        api.MapPost("/identity/login", Login).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/entra", EntraLogin).RequireAuthorization("entra-admin").RequireRateLimiting("auth");
        api.MapPost("/identity/refresh", Refresh).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/logout", Logout).RequireAuthorization();
        api.MapGet("/identity/sessions", ListSessions).RequireAuthorization();
        api.MapDelete("/identity/sessions/{sessionId:guid}", RevokeSession).RequireAuthorization();
        api.MapPost("/identity/sessions/revoke-all", RevokeAllSessions).RequireAuthorization();
        api.MapPost("/identity/mfa/enroll", EnrollMfa).RequireAuthorization();
        api.MapPost("/identity/mfa/confirm", ConfirmMfa).RequireAuthorization();
        api.MapPost("/identity/mfa/disable", DisableMfa).RequireAuthorization();
        api.MapPost("/identity/mfa/recovery-codes", RegenerateRecoveryCodes).RequireAuthorization();
        api.MapGet("/identity/me", GetCurrentIdentity).RequireAuthorization();
        api.MapPost("/branches", CreateBranch).RequireAuthorization("permission:branch.manage");
        api.MapPost("/employees", CreateEmployee).RequireAuthorization("permission:employee.manage");
        api.MapGet("/employees", ListEmployees).RequireAuthorization("permission:employee.read");
        api.MapGet("/branches", ListBranches).RequireAuthorization("branch.directory.read");
        api.MapGet("/visits", ListVisits).RequireAuthorization("permission:visit.manage");
        api.MapGet("/expenses", ListExpenses).RequireAuthorization("permission:expense.manage");
        api.MapGet("/leave", ListLeaveRequests).RequireAuthorization("permission:leave.review");
        api.MapGet("/tasks", ListTasks).RequireAuthorization("permission:task.manage");
        api.MapGet("/devices", ListDevices).RequireAuthorization("permission:employee.read");
        api.MapGet("/geofences", ListGeofences).RequireAuthorization("permission:branch.manage");
        api.MapGet("/locations/live", ListLiveLocations).RequireAuthorization("permission:employee.read");
        api.MapGet("/locations/heatmap", LocationHeatmap).RequireAuthorization("permission:employee.read");
        api.MapPost("/attendance/events", RecordAttendance).RequireAuthorization("permission:attendance.record");
        api.MapPost("/attendance/sync", SyncAttendance).RequireAuthorization("permission:attendance.record");
        api.MapGet("/attendance/me", MyAttendance).RequireAuthorization();
        api.MapGet("/attendance", ListAttendance).RequireAuthorization("permission:attendance.review");
        api.MapGet("/attendance/corrections", ListAttendanceCorrections).RequireAuthorization("permission:attendance.review");
        api.MapGet("/schedules", ListSchedules).RequireAuthorization("permission:schedule.manage");
        api.MapGet("/dashboard/overview", DashboardOverview).RequireAuthorization();
        api.MapPost("/attendance/qr-challenges", CreateQrChallenge).RequireAuthorization("permission:attendance.qr.issue").RequireRateLimiting("qr");
        api.MapPost("/attendance/qr-redeem", RedeemQr).RequireAuthorization("permission:attendance.record").RequireRateLimiting("qr");
        api.MapGet("/tasks/me", ListMyTasks).RequireAuthorization();
        api.MapPost("/tasks", CreateTask).RequireAuthorization("permission:task.manage");
        api.MapPatch("/tasks/{taskId:guid}/status", UpdateTaskStatus).RequireAuthorization();
        api.MapPost("/leave", SubmitLeave).RequireAuthorization();
        api.MapGet("/leave/me", ListMyLeave).RequireAuthorization();
        api.MapPost("/leave/{leaveId:guid}/review", ReviewLeave).RequireAuthorization("permission:leave.review");
        api.MapGet("/attendance/corrections/me", ListMyAttendanceCorrections).RequireAuthorization();
        api.MapPost("/attendance/corrections", SubmitAttendanceCorrection).RequireAuthorization();
        api.MapPost("/attendance/corrections/{correctionId:guid}/review", ReviewAttendanceCorrection).RequireAuthorization("permission:attendance.review");
        api.MapPost("/schedules", CreateSchedule).RequireAuthorization("permission:schedule.manage");
        api.MapGet("/employees/{employeeId:guid}/schedules", ListEmployeeSchedules).RequireAuthorization("permission:employee.read");
        api.MapPost("/branches/geofences", CreateGeofence).RequireAuthorization("permission:branch.manage");
        api.MapGet("/branches/{branchId:guid}/geofence", GetGeofence).RequireAuthorization("permission:branch.manage");
        api.MapPost("/devices", RegisterDevice).RequireAuthorization();
        api.MapDelete("/devices/{deviceId}", RevokeDevice).RequireAuthorization();
        api.MapPost("/visits", CreateVisit).RequireAuthorization("permission:visit.manage");
        api.MapGet("/visits/me", ListMyVisits).RequireAuthorization();
        api.MapPatch("/visits/{visitId:guid}", TransitionVisit).RequireAuthorization();
        api.MapPost("/expenses", SubmitExpense).RequireAuthorization();
        api.MapGet("/expenses/me", ListMyExpenses).RequireAuthorization();
        api.MapPost("/expenses/{expenseId:guid}/review", ReviewExpense).RequireAuthorization("permission:expense.manage");
        api.MapGet("/audit", ListAuditEntries).RequireAuthorization("permission:audit.read");
        api.MapPost("/employees/{employeeId:guid}/invitations", CreateInvitation).RequireAuthorization("permission:employee.manage");
        api.MapPost("/identity/invitations/accept", AcceptInvitation).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/password-reset/request", RequestPasswordReset).AllowAnonymous().RequireRateLimiting("auth");
        api.MapPost("/identity/password-reset/complete", CompletePasswordReset).AllowAnonymous().RequireRateLimiting("auth");
        // Employee document file routes are registered by MapEmployeeDocumentEndpoints.
        // Keep the legacy DELETE route here because it is not part of the new file API.
        api.MapDelete("/documents/{documentId:guid}", DeleteEmployeeDocument).RequireAuthorization("permission:employee.manage");
        return app;
    }



    private static async Task<IResult> UploadEmployeeDocument(Guid employeeId,IFormFile file,AppDbContext db,ICurrentActor actor,
        AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        if(file is null||file.Length<=0||file.Length>25*1024*1024)return Results.BadRequest(new ApiError("invalid_file","File must be between 1 byte and 25 MB.",null));
        var allowed=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["application/pdf"]=new byte[]{0x25,0x50,0x44,0x46},
            ["image/png"]=new byte[]{0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a},
            ["image/jpeg"]=new byte[]{0xff,0xd8,0xff}
        };
        if(!allowed.TryGetValue(file.ContentType,out var signature))return Results.BadRequest(new ApiError("unsupported_file","Only PDF, PNG and JPEG documents are accepted.",null));
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==actor.TenantId,ct);
        if(employee is null)return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        await using var buffer=new MemoryStream();
        await file.CopyToAsync(buffer,ct);
        var bytes=buffer.ToArray();
        if(bytes.Length<signature.Length||!bytes.AsSpan(0,signature.Length).SequenceEqual(signature))
            return Results.BadRequest(new ApiError("invalid_file_signature","File content does not match its declared type.",null));
        buffer.Position=0;
        var key=await storage.SaveAsync(buffer,bytes.Length,ct);
        var name=Path.GetFileName(file.FileName);
        if(string.IsNullOrWhiteSpace(name))name="document";
        var document=new EmployeeDocument(actor.TenantId.Value,employeeId,name,file.ContentType,key,bytes.Length,actor.UserId.Value);
        db.EmployeeDocuments.Add(document);
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"document.uploaded","employee_document",document.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Created($"/api/v1/documents/{document.Id}",new{document.Id,document.Name,document.ContentType,document.SizeBytes});
    }

    private static async Task<IResult> ListEmployeeDocuments(Guid employeeId,AppDbContext db,ICurrentActor actor,HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is null)return Results.Forbid();
        var employeeBranchId = await db.Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (employeeBranchId is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows=await db.EmployeeDocuments.AsNoTracking().Where(x=>x.TenantId==actor.TenantId&&x.EmployeeId==employeeId&&x.DeletedAt==null)
            .OrderByDescending(x=>x.CreatedAt).Select(x=>new{x.Id,x.Name,x.ContentType,x.SizeBytes,x.CreatedAt}).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> ListMyDocuments(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        var rows=await db.EmployeeDocuments.AsNoTracking().Where(x=>x.TenantId==actor.TenantId&&x.EmployeeId==actor.EmployeeId&&x.DeletedAt==null)
            .OrderByDescending(x=>x.CreatedAt).Select(x=>new{x.Id,x.Name,x.ContentType,x.SizeBytes,x.CreatedAt}).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> DownloadEmployeeDocument(Guid documentId,AppDbContext db,ICurrentActor actor,HttpContext http,
        AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(actor.TenantId is null)return Results.Forbid();
        var document=await db.EmployeeDocuments.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==documentId&&x.TenantId==actor.TenantId&&x.DeletedAt==null,ct);
        if(document is null)return Results.NotFound();
        if(actor.EmployeeId!=document.EmployeeId&&!http.User.HasClaim("permission","employee.read"))return Results.Forbid();
        var documentBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == document.EmployeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (documentBranchId is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, documentBranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var stream=await storage.OpenReadAsync(document.StorageKey,ct);
        return stream is null?Results.NotFound():Results.File(stream,document.ContentType,document.Name);
    }

    private static async Task<IResult> DeleteEmployeeDocument(Guid documentId,AppDbContext db,ICurrentActor actor,
        AuditWriter audit,IConfiguration configuration,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var document=await db.EmployeeDocuments.FirstOrDefaultAsync(x=>x.Id==documentId&&x.TenantId==actor.TenantId&&x.DeletedAt==null,ct);
        if(document is null)return Results.NotFound();
        var documentBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == document.EmployeeId && x.TenantId == actor.TenantId)
            .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (documentBranchId is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, documentBranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var retentionDays = int.TryParse(configuration["Documents:RetentionDays"], out var configuredDays)
            ? Math.Clamp(configuredDays, 1, 3650) : 30;
        document.SoftDelete(DateTimeOffset.UtcNow.AddDays(retentionDays));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"document.deleted","employee_document",document.Id.ToString(),http.TraceIdentifier,ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateVisit(CreateVisitRequest request, AppDbContext db, ICurrentActor actor, AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if(actor.TenantId is null) return Results.Forbid();
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==request.EmployeeId&&x.TenantId==actor.TenantId&&x.Status==EmploymentStatus.Active,ct);
        if(employee is null)return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        if (request.CustomerId is Guid customerId)
        {
            var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId && x.TenantId == actor.TenantId && x.Status == AurqythGuard.Domain.Customers.CustomerStatus.Active, ct);
            if (customer is null || customer.BranchId != employee.BranchId) return Results.BadRequest(new ApiError("invalid_customer", "The customer must be active and belong to the employee branch.", http.TraceIdentifier));
        }
        var visit=new Visit(actor.TenantId.Value,employee.Id,request.Title,request.PlannedAt);
        if (request.CustomerId is Guid linkedCustomerId) visit.AssignCustomer(linkedCustomerId);
        db.Visits.Add(visit); await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"visit.created","visit",visit.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Created($"/api/v1/visits/{visit.Id}",new {visit.Id,visit.Title,visit.PlannedAt,State=visit.State.ToString()});
    }

    private static async Task<IResult> ListMyVisits(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        var rows=await db.Visits.AsNoTracking().Where(x=>x.TenantId==actor.TenantId&&x.EmployeeId==actor.EmployeeId).OrderByDescending(x=>x.PlannedAt)
            .Select(x=>new{x.Id,x.Title,x.PlannedAt,State=x.State.ToString()}).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> TransitionVisit(Guid visitId,VisitTransitionRequest request,AppDbContext db,ICurrentActor actor,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        var visit=await db.Visits.FirstOrDefaultAsync(x=>x.Id==visitId&&x.TenantId==actor.TenantId&&x.EmployeeId==actor.EmployeeId,ct);
        if(visit is null)return Results.NotFound();
        try{if(request.Action.Equals("start",StringComparison.OrdinalIgnoreCase))visit.Start();else if(request.Action.Equals("complete",StringComparison.OrdinalIgnoreCase))visit.Complete();else return Results.BadRequest(new ApiError("invalid_action","Action must be start or complete.",null));await db.SaveChangesAsync(ct);}
        catch(InvalidOperationException){return Results.Conflict(new ApiError("invalid_transition","Visit transition is not allowed.",null));}
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"visit."+request.Action,"visit",visit.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Ok(new{visit.Id,State=visit.State.ToString()});
    }

    private static async Task<IResult> SubmitExpense(CreateExpenseRequest request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        try{var claim=new ExpenseClaim(actor.TenantId.Value,actor.EmployeeId.Value,request.Amount,request.Currency,request.Description);db.ExpenseClaims.Add(claim);await db.SaveChangesAsync(ct);return Results.Created($"/api/v1/expenses/{claim.Id}",new{claim.Id,claim.Amount,claim.Currency,State=claim.State.ToString()});}
        catch(ArgumentException){return Results.BadRequest(new ApiError("invalid_expense","Amount and ISO currency code are invalid.",null));}
    }

    private static async Task<IResult> ListMyExpenses(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        var rows=await db.ExpenseClaims.AsNoTracking().Where(x=>x.TenantId==actor.TenantId&&x.EmployeeId==actor.EmployeeId).OrderByDescending(x=>x.CreatedAt)
            .Select(x=>new{x.Id,x.Amount,x.Currency,x.Description,State=x.State.ToString(),x.ReviewedAt,x.ReviewNote}).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> ReviewExpense(Guid expenseId,ReviewWorkflowRequest request,AppDbContext db,ICurrentActor actor,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var claim=await db.ExpenseClaims.FirstOrDefaultAsync(x=>x.Id==expenseId&&x.TenantId==actor.TenantId,ct);
        if(claim is null)return Results.NotFound();
        var branchId = await db.Employees.AsNoTracking().Where(x => x.Id == claim.EmployeeId && x.TenantId == actor.TenantId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (branchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct)).Allowed) return Results.NotFound();
        try{claim.Review(actor.UserId.Value,request.Approve,request.Note);await db.SaveChangesAsync(ct);}
        catch(InvalidOperationException){return Results.Conflict(new ApiError("already_reviewed","Expense claim is no longer pending.",null));}
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"expense.reviewed","expense",claim.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Ok(new{claim.Id,State=claim.State.ToString(),claim.ReviewedAt});
    }

    private static async Task<IResult> ListAuditEntries(AppDbContext db,ICurrentActor actor,int page=1,int pageSize=50,CancellationToken ct=default)
    {
        if(actor.TenantId is null)return Results.Forbid();
        page=Math.Max(1,page);pageSize=Math.Clamp(pageSize,1,100);
        var q=db.AuditEntries.AsNoTracking().Where(x=>x.TenantId==actor.TenantId);
        var total=await q.CountAsync(ct);
        var items=await q.OrderByDescending(x=>x.CreatedAt).Skip((page-1)*pageSize).Take(pageSize).ToListAsync(ct);
        return Results.Ok(new{page,pageSize,total,items});
    }

    private static async Task<IResult> CreatePayroll(CreatePayrollRequest request,AppDbContext db,ICurrentActor actor,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null)return Results.Forbid();
        var employeeBranchId = await db.Employees.AsNoTracking().Where(x=>x.Id==request.EmployeeId&&x.TenantId==actor.TenantId).Select(x=>(Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if(employeeBranchId is null)return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct)).Allowed) return Results.NotFound();
        try{var payroll=new PayrollRecord(actor.TenantId.Value,request.EmployeeId,request.Year,request.Month,request.GrossAmount,request.DeductionAmount,request.Currency,request.Reference);db.PayrollRecords.Add(payroll);await db.SaveChangesAsync(ct);await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"payroll.created","payroll",payroll.Id.ToString(),http.TraceIdentifier,ct);return Results.Created($"/api/v1/payroll/{payroll.Id}",new{payroll.Id,payroll.NetAmount,payroll.State});}
        catch(ArgumentException){return Results.BadRequest(new ApiError("invalid_payroll","Payroll period or amounts are invalid.",null));}
    }

    private static async Task<IResult> PublishPayroll(Guid payrollId,AppDbContext db,ICurrentActor actor,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null)return Results.Forbid();
        var payroll=await db.PayrollRecords.FirstOrDefaultAsync(x=>x.Id==payrollId&&x.TenantId==actor.TenantId,ct);
        if(payroll is null)return Results.NotFound();
        var employeeBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == payroll.EmployeeId && x.TenantId == actor.TenantId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (employeeBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct)).Allowed) return Results.NotFound();
        try{payroll.Publish();await db.SaveChangesAsync(ct);}catch(InvalidOperationException){return Results.Conflict(new ApiError("already_published","Payroll is not a draft.",null));}
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"payroll.published","payroll",payroll.Id.ToString(),http.TraceIdentifier,ct);
        return Results.Ok(new{payroll.Id,payroll.NetAmount,payroll.PublishedAt});
    }

    private static async Task<IResult> ListMyPayroll(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.EmployeeId is null)return Results.Forbid();
        var rows=await db.PayrollRecords.AsNoTracking().Where(x=>x.TenantId==actor.TenantId&&x.EmployeeId==actor.EmployeeId&&x.State=="Published")
            .OrderByDescending(x=>x.Year).ThenByDescending(x=>x.Month).Select(x=>new{x.Id,x.Year,x.Month,x.GrossAmount,x.DeductionAmount,x.NetAmount,x.Currency,x.Reference,x.PublishedAt}).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> CreateInvitation(Guid employeeId,CreateEmployeeRequestInvite request,AppDbContext db,ICurrentActor actor,AuditWriter audit,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var employee=await db.Employees.FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==actor.TenantId&&x.Email.ToUpper()==request.Email.Trim().ToUpper(),ct);
        if(employee is null)return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct)).Allowed) return Results.NotFound();
        if(await db.Users.AnyAsync(x=>x.TenantId==actor.TenantId&&x.EmployeeId==employeeId,ct))return Results.Conflict(new ApiError("account_exists","Employee already has an account.",null));
        var raw=Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+','-').Replace('/','_');
        var invite=new EmployeeInvitation(actor.TenantId.Value,employeeId,employee.Email,SessionService.Hash(raw),DateTimeOffset.UtcNow.AddHours(48),actor.UserId.Value);
        db.EmployeeInvitations.Add(invite);
        db.NotificationOutbox.Add(new AurqythGuard.Domain.Notifications.NotificationOutbox(actor.TenantId.Value,null,"email","employee-invitation",System.Text.Json.JsonSerializer.Serialize(new{to=employee.Email,token=raw,expiresAt=invite.ExpiresAt})));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(actor.TenantId.Value,actor.UserId,"employee.invited","employee",employeeId.ToString(),http.TraceIdentifier,ct);
        return Results.Accepted(value:new{invite.Id,invite.ExpiresAt,message="Invitation queued for configured notification delivery."});
    }

    private static async Task<IResult> AcceptInvitation(AcceptInvitationRequest request,AppDbContext db,ITenantContext tenantContext,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.Password)||request.Password.Length<12)return Results.BadRequest(new ApiError("weak_password","Password must be at least 12 characters.",null));
        var hash=SessionService.Hash(request.Token??"");
        var tenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_invitation_tenant({hash}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if(tenantId is null)return Results.Unauthorized();
        await tenantContext.ApplyAsync(db,tenantId.Value,ct);
        await using var transaction=await db.Database.BeginTransactionAsync(ct);
        var invite=await db.EmployeeInvitations.FirstOrDefaultAsync(x=>x.TokenHash==hash,ct);
        if(invite is null||!invite.IsUsable(DateTimeOffset.UtcNow))return Results.Unauthorized();
        var employee=await db.Employees.FirstOrDefaultAsync(x=>x.Id==invite.EmployeeId&&x.TenantId==invite.TenantId&&x.Email.ToUpper()==invite.Email.ToUpper(),ct);
        if(employee is null)return Results.Unauthorized();
        if(employee.Status is EmploymentStatus.Suspended or EmploymentStatus.Terminated)
            return Results.Conflict(new ApiError("employee_not_eligible","Suspended or terminated employees cannot accept an outstanding invitation. Contact an administrator.",null));
        if(await db.Users.AnyAsync(x=>x.TenantId==invite.TenantId&&x.EmployeeId==employee.Id,ct))return Results.Conflict(new ApiError("account_exists","Employee already has an account.",null));

        invite.Accept(DateTimeOffset.UtcNow);
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        var user=new User(invite.TenantId,employee.Id,employee.Email,PasswordHashing.Hash(request.Password),request.DisplayName);
        db.Users.Add(user);
        db.EmployeeEmploymentEvents.Add(new EmployeeEmploymentEvent(
            invite.TenantId, employee.Id, EmploymentEventType.Hired,
            DateOnly.FromDateTime(DateTime.UtcNow), string.Empty, user.Id));
        var defaultRole=await db.Roles.FirstOrDefaultAsync(x=>x.TenantId==invite.TenantId&&x.NormalizedName=="EMPLOYEE",ct);
        if(defaultRole is null)
        {
            defaultRole=new Role(invite.TenantId,"Employee","EMPLOYEE","Standard employee access.");
            db.Roles.Add(defaultRole);
        }
        db.UserRoles.Add(new UserRole(invite.TenantId,user.Id,defaultRole.Id));
        var attendancePermission=await db.Permissions.FirstOrDefaultAsync(x=>x.Code=="attendance.record",ct);
        if(attendancePermission is not null && !await db.RolePermissions.AnyAsync(x=>x.RoleId==defaultRole.Id&&x.PermissionId==attendancePermission.Id,ct))
            db.RolePermissions.Add(new RolePermission(defaultRole.Id,attendancePermission.Id));
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch(DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("invitation_already_used","Invitation was consumed or the employee account already exists.",null));
        }
        return Results.Ok(new{user.Id,message="Invitation accepted. Sign in to continue."});
    }

    private static async Task<IResult> RequestPasswordReset(RequestPasswordResetRequest request,AppDbContext db,ITenantContext tenantContext,CancellationToken ct)
    {
        var tenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_tenant_code({request.TenantCode.Trim().ToUpperInvariant()}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if(tenantId is not null)await tenantContext.ApplyAsync(db,tenantId.Value,ct);
        var tenant=tenantId is null?null:await db.Tenants.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==tenantId.Value&&x.IsActive,ct);
        if(tenant is not null)
        {
            var user=await db.Users.FirstOrDefaultAsync(x=>x.TenantId==tenant.Id&&x.NormalizedEmail==request.Email.Trim().ToUpper()&&x.IsActive,ct);
            if(user is not null)
            {
                var now=DateTimeOffset.UtcNow;
                var outstanding=await db.PasswordResetTokens.Where(x=>x.TenantId==tenant.Id&&x.UserId==user.Id&&x.UsedAt==null).ToListAsync(ct);
                foreach(var old in outstanding)old.Invalidate(now);
                var raw=Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+','-').Replace('/','_');
                var token=new PasswordResetToken(tenant.Id,user.Id,SessionService.Hash(raw),now.AddMinutes(30));
                db.PasswordResetTokens.Add(token);
                db.NotificationOutbox.Add(new AurqythGuard.Domain.Notifications.NotificationOutbox(tenant.Id,user.Id,"email","password-reset",System.Text.Json.JsonSerializer.Serialize(new{to=user.Email,token=raw,expiresAt=token.ExpiresAt})));
                await db.SaveChangesAsync(ct);
            }
        }
        return Results.Accepted(value:new{message="If the account exists, password reset instructions will be sent."});
    }

    private static async Task<IResult> CompletePasswordReset(ResetPasswordRequest request,AppDbContext db,ITenantContext tenantContext,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.NewPassword)||request.NewPassword.Length<12)return Results.BadRequest(new ApiError("weak_password","Password must be at least 12 characters.",null));
        var tokenHash=SessionService.Hash(request.Token??"");
        var tenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_password_reset_tenant({tokenHash}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if(tenantId is null)return Results.Unauthorized();
        await tenantContext.ApplyAsync(db,tenantId.Value,ct);
        await using var transaction=await db.Database.BeginTransactionAsync(ct);
        var token=await db.PasswordResetTokens.FirstOrDefaultAsync(x=>x.TokenHash==tokenHash,ct);
        var now=DateTimeOffset.UtcNow;
        if(token is null||!token.IsUsable(now))return Results.Unauthorized();
        var user=await db.Users.FirstOrDefaultAsync(x=>x.Id==token.UserId&&x.TenantId==token.TenantId&&x.IsActive,ct);
        if(user is null)return Results.Unauthorized();
        token.Consume(now);
        var outstanding=await db.PasswordResetTokens.Where(x=>x.TenantId==token.TenantId&&x.UserId==token.UserId&&x.Id!=token.Id&&x.UsedAt==null).ToListAsync(ct);
        foreach(var other in outstanding)other.Invalidate(now);
        user.ChangePasswordHash(PasswordHashing.Hash(request.NewPassword));
        var sessions=await db.RefreshTokens.Where(x=>x.TenantId==token.TenantId&&x.UserId==token.UserId&&x.RevokedAt==null).ToListAsync(ct);
        foreach(var session in sessions)session.Revoke(null,now);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch(DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("reset_already_used","Password reset token has already been consumed.",null));
        }
        return Results.NoContent();
    }

    private static async Task<IResult> EnrollMfa(AppDbContext db,ICurrentActor actor,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var user=await db.Users.FirstOrDefaultAsync(x=>x.Id==actor.UserId&&x.TenantId==actor.TenantId,ct);
        if(user is null)return Results.NotFound();
        if(user.MfaEnabled)return Results.Conflict(new ApiError("mfa_enabled","MFA is already enabled.",null));
        var secret=Totp.CreateSecret();
        var protectedSecret=protection.CreateProtector("AurqythGuard.UserMfa.v1").Protect(secret);
        user.SetMfaSecret(protectedSecret);
        await db.SaveChangesAsync(ct);
        var issuer=Uri.EscapeDataString("AurqythGuard");
        var account=Uri.EscapeDataString(user.Email);
        return Results.Ok(new MfaEnrollmentResponse(secret,$"otpauth://totp/{issuer}:{account}?secret={secret}&issuer={issuer}&algorithm=SHA1&digits=6&period=30"));
    }

    private static async Task<IResult> ConfirmMfa(MfaVerifyRequest request,AppDbContext db,ICurrentActor actor,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var user=await db.Users.FirstOrDefaultAsync(x=>x.Id==actor.UserId&&x.TenantId==actor.TenantId,ct);
        if(user?.MfaSecretProtected is null)return Results.NotFound();
        string secret;try{secret=protection.CreateProtector("AurqythGuard.UserMfa.v1").Unprotect(user.MfaSecretProtected);}catch(CryptographicException){return Results.Problem("MFA enrollment secret could not be decrypted.");}
        if(!Totp.Verify(secret,request.Code,DateTimeOffset.UtcNow))return Results.Unauthorized();
        user.EnableMfa();
        var activeSessions=await db.RefreshTokens
            .Where(x=>x.TenantId==user.TenantId&&x.UserId==user.Id&&x.RevokedAt==null)
            .ToListAsync(ct);
        foreach(var session in activeSessions)session.Revoke(null,DateTimeOffset.UtcNow);
        var recovery=Enumerable.Range(0,10).Select(_=>Convert.ToHexString(RandomNumberGenerator.GetBytes(6))).ToArray();
        db.MfaRecoveryCodes.AddRange(recovery.Select(code=>new MfaRecoveryCode(user.TenantId,user.Id,SessionService.Hash(code))));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new{enabled=true,recoveryCodes=recovery});
    }

    private static async Task<IResult> DisableMfa(MfaDisableRequest request,AppDbContext db,ICurrentActor actor,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var user=await db.Users.FirstOrDefaultAsync(x=>x.Id==actor.UserId&&x.TenantId==actor.TenantId,ct);
        if(user is null)return Results.NotFound();
        if(!await ValidateMfaCode(db,user,request.Code,protection,ct))return Results.Unauthorized();
        user.DisableMfa();
        var codes=await db.MfaRecoveryCodes.Where(x=>x.TenantId==user.TenantId&&x.UserId==user.Id&&x.UsedAt==null).ToListAsync(ct);
        foreach(var code in codes)code.Consume(DateTimeOffset.UtcNow);
        var activeSessions=await db.RefreshTokens
            .Where(x=>x.TenantId==user.TenantId&&x.UserId==user.Id&&x.RevokedAt==null)
            .ToListAsync(ct);
        foreach(var session in activeSessions)session.Revoke(null,DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RegenerateRecoveryCodes(MfaVerifyRequest request,AppDbContext db,ICurrentActor actor,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(actor.TenantId is null||actor.UserId is null)return Results.Forbid();
        var user=await db.Users.FirstOrDefaultAsync(x=>x.Id==actor.UserId&&x.TenantId==actor.TenantId&&x.MfaEnabled,ct);
        if(user is null)return Results.NotFound();
        if(!await ValidateMfaCode(db,user,request.Code,protection,ct))return Results.Unauthorized();
        var old=await db.MfaRecoveryCodes.Where(x=>x.TenantId==user.TenantId&&x.UserId==user.Id&&x.UsedAt==null).ToListAsync(ct);
        foreach(var item in old)item.Consume(DateTimeOffset.UtcNow);
        var recovery=Enumerable.Range(0,10).Select(_=>Convert.ToHexString(RandomNumberGenerator.GetBytes(6))).ToArray();
        db.MfaRecoveryCodes.AddRange(recovery.Select(code=>new MfaRecoveryCode(user.TenantId,user.Id,SessionService.Hash(code))));
        await db.SaveChangesAsync(ct);
        return Results.Ok(new{recoveryCodes=recovery});
    }

    private static async Task<bool> ValidateMfaCode(AppDbContext db,User user,string? code,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(code)||!user.MfaEnabled||user.MfaSecretProtected is null)return false;
        try{var secret=protection.CreateProtector("AurqythGuard.UserMfa.v1").Unprotect(user.MfaSecretProtected);if(Totp.Verify(secret,code,DateTimeOffset.UtcNow))return true;}catch(CryptographicException){return false;}
        var hash=SessionService.Hash(code.Trim().ToUpperInvariant());
        var recovery=await db.MfaRecoveryCodes.FirstOrDefaultAsync(x=>x.TenantId==user.TenantId&&x.UserId==user.Id&&x.CodeHash==hash&&x.UsedAt==null,ct);
        return recovery is not null&&recovery.Consume(DateTimeOffset.UtcNow);
    }
    private static async Task<IResult> BootstrapTenantOwner(BootstrapTenantOwnerRequest request,
        AppDbContext db, IConfiguration configuration, HttpContext context, CancellationToken ct)
    {
        if(configuration["Bootstrap:Enabled"] is { } bootstrapFlag && bool.TryParse(bootstrapFlag,out var enabled) && !enabled)
            return Results.Unauthorized();
        var configuredKey = configuration["Bootstrap:EnrollmentKey"];
        var suppliedKey = context.Request.Headers["X-Bootstrap-Key"].ToString();
        if (string.IsNullOrWhiteSpace(configuredKey) || configuredKey.Length < 32 ||
            string.IsNullOrWhiteSpace(suppliedKey) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configuredKey), Encoding.UTF8.GetBytes(suppliedKey)))
            return Results.Unauthorized();

        if (!Guid.TryParse(request.EntraTenantId, out _) || !Guid.TryParse(request.EntraObjectId, out _))
            return Results.BadRequest(new ApiError("invalid_entra_identity", "Owner Entra tenant and object IDs must be GUIDs.", null));
        var ownerEntraTenantId = Guid.Parse(request.EntraTenantId).ToString("D");
        var ownerEntraObjectId = Guid.Parse(request.EntraObjectId).ToString("D");
        var configuredEntraTenant = configuration["Entra:TenantId"];
        if (Guid.TryParse(configuredEntraTenant, out _) &&
            !string.Equals(configuredEntraTenant, ownerEntraTenantId, StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest(new ApiError("entra_tenant_mismatch", "Owner must belong to the configured Entra directory.", null));
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new ApiError("invalid_timezone", "Unknown time zone.", null)); }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7412381)", ct);
        if (await db.Tenants.AnyAsync(ct))
            return Results.Conflict(new ApiError("bootstrap_closed", "Tenant bootstrap is already closed.", null));
        var tenant = new Tenant(request.TenantName, request.TenantCode);
        db.Tenants.Add(tenant);
        var trialPlan = await db.SubscriptionPlans.FirstOrDefaultAsync(x => x.Code == "TRIAL", ct);
        if (trialPlan is null)
        {
            trialPlan = new SubscriptionPlan("TRIAL", "Trial", "Time-limited evaluation plan", "INR", 0, 0, 10, 1, 14, "{\"reports\":true,\"crm\":true,\"routePlanning\":true,\"payroll\":false}");
            db.SubscriptionPlans.Add(trialPlan);
        }
        else if (!trialPlan.IsActive) trialPlan.Activate();
        var subscriptionStart = DateTimeOffset.UtcNow;
        var trialEnd = subscriptionStart.AddDays(trialPlan.TrialDays);
        db.TenantSubscriptions.Add(new TenantSubscription(tenant.Id, trialPlan.Id, SubscriptionBillingCycle.Monthly,
            subscriptionStart, trialPlan.TrialDays > 0 ? trialEnd : subscriptionStart.AddMonths(1),
            trialPlan.TrialDays > 0 ? trialEnd : null));
        var branch = new Branch(tenant.Id, request.BranchName, request.BranchCode, request.TimeZoneId);
        db.Branches.Add(branch);
        var employee = new Employee(tenant.Id, branch.Id, request.EmployeeCode, request.FirstName,
            request.LastName, request.Email, request.Phone);
        employee.Activate(DateOnly.FromDateTime(DateTime.UtcNow));
        db.Employees.Add(employee);
        var unusableRandomPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var user = new User(tenant.Id, employee.Id, request.Email, PasswordHashing.Hash(unusableRandomPassword),
            $"{request.FirstName} {request.LastName}".Trim());
        user.LinkEntraIdentity(ownerEntraObjectId, ownerEntraTenantId);
        db.Users.Add(user);
        db.EmployeeEmploymentEvents.Add(new EmployeeEmploymentEvent(
            tenant.Id, employee.Id, EmploymentEventType.Hired,
            DateOnly.FromDateTime(DateTime.UtcNow), string.Empty, user.Id));

        var role = new Role(tenant.Id, "Owner", "OWNER", "Tenant owner with full tenant-scoped permissions.");
        db.Roles.Add(role);
        var permissionCodes = new[]
        {
            "tenant.manage", "branch.manage", "branch.access.manage", "branch.access.all", "employee.manage", "employee.read",
            "attendance.record", "attendance.qr.issue", "attendance.review", "leave.review",
            "task.manage", "schedule.manage", "visit.manage", "request.manage", "expense.manage", "audit.read", "payroll.manage", "customer.manage", "customer.read", "customer.verify", "campaign.manage", "campaign.read", "route.manage", "route.read", "hr.manage", "hr.read", "documents.manage", "documents.read", "support.read", "support.manage", "support.investigate", "notifications.read", "notifications.manage", "reports.read", "reports.export"
        };
        var permissions = permissionCodes.Select(code => new Permission(code, $"Permission: {code}")).ToList();
        db.Permissions.AddRange(permissions);
        db.UserRoles.Add(new UserRole(tenant.Id, user.Id, role.Id));
        db.RolePermissions.AddRange(permissions.Select(permission => new RolePermission(role.Id, permission.Id)));

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            return Results.Conflict(new ApiError("bootstrap_conflict", "Bootstrap could not be completed. Verify that the database is empty and identifiers are unique.", null));
        }

        return Results.Created($"/api/v1/tenants/{tenant.Id}/owner", new
        {
            tenantId = tenant.Id,
            branchId = branch.Id,
            employeeId = employee.Id,
            userId = user.Id,
            message = "Owner account created. Sign in using Microsoft Entra ID."
        });
    }

    private static async Task<IResult> ListSessions(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var now = DateTimeOffset.UtcNow;
        var items = await db.RefreshTokens.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(100)
            .Select(x => new
            {
                x.Id,
                x.DeviceId,
                x.UserAgent,
                x.IpAddress,
                x.CreatedAt,
                x.ExpiresAt,
                x.RevokedAt,
                IsActive = x.RevokedAt == null && x.ExpiresAt > now
            })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> RevokeSession(Guid sessionId, AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var owned = await db.RefreshTokens.AsNoTracking()
            .AnyAsync(x => x.Id == sessionId && x.TenantId == actor.TenantId && x.UserId == actor.UserId, ct);
        if (!owned) return Results.NotFound();

        var now = DateTimeOffset.UtcNow;
        var affected = await db.RefreshTokens
            .Where(x => x.Id == sessionId && x.TenantId == actor.TenantId &&
                x.UserId == actor.UserId && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.ReplacedByTokenHash, (string?)null)
                .SetProperty(x => x.UpdatedAt, now)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        if (affected > 0)
            await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "identity.session.revoked",
                "refresh_session", sessionId.ToString(), http.TraceIdentifier, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RevokeAllSessions(AppDbContext db, ICurrentActor actor,
        AuditWriter audit, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var now = DateTimeOffset.UtcNow;
        var affected = await db.RefreshTokens
            .Where(x => x.TenantId == actor.TenantId && x.UserId == actor.UserId &&
                x.RevokedAt == null && x.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.ReplacedByTokenHash, (string?)null)
                .SetProperty(x => x.UpdatedAt, now)
                .SetProperty(x => x.Version, x => x.Version + 1), ct);
        if (affected > 0)
            await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "identity.sessions.revoked_all",
                "refresh_session", "all", http.TraceIdentifier, ct);
        return Results.Ok(new { revokedCount = affected });
    }

    private static async Task<IResult> Login(LoginRequest request, AppDbContext db, ITokenService tokens,
        SessionService sessions, JwtOptions jwt, IDataProtectionProvider protection, ITenantContext tenantContext, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TenantCode) || string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            return Results.BadRequest(new ApiError("invalid_credentials", "Tenant code, email and password are required.", null));

        var tenantCode = request.TenantCode.Trim().ToUpperInvariant();
        var resolvedTenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_tenant_code({tenantCode}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if(resolvedTenantId is null)return Results.Unauthorized();
        await tenantContext.ApplyAsync(db,resolvedTenantId.Value,ct);
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.Id == resolvedTenantId.Value && x.IsActive, ct);
        if (tenant is null) return Results.Unauthorized();

        var user = await db.Users.FirstOrDefaultAsync(
            x => x.TenantId == tenant.Id && x.NormalizedEmail == request.Email.Trim().ToUpperInvariant() && x.IsActive, ct);
        if (user is null || !await db.Employees.AnyAsync(x => x.Id == user.EmployeeId && x.TenantId == user.TenantId && x.Status == EmploymentStatus.Active, ct)) return Results.Unauthorized();
        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        if (AuthenticationPolicy.RequiresEntra(roles)) return Results.Unauthorized();
        var loginNow=DateTimeOffset.UtcNow;
        if(user.IsLocked(loginNow)) return Results.Unauthorized();
        if(!PasswordHashing.Verify(request.Password,user.PasswordHash))
        {
            user.RecordFailedLogin(loginNow);
            await db.SaveChangesAsync(ct);
            return Results.Unauthorized();
        }
        if(user.MfaEnabled && !await ValidateMfaCode(db,user,request.MfaCode,protection,ct))
        {
            user.RecordFailedLogin(loginNow);
            await db.SaveChangesAsync(ct);
            return Results.Unauthorized();
        }

        var pair = tokens.Create(user.Id, user.TenantId, user.EmployeeId, roles, permissions, user.SecurityStamp);
        var refreshExpiry = DateTimeOffset.UtcNow.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90));
        var issued = await sessions.CreateAsync(user.TenantId, user.Id, refreshExpiry,
            context.Request.Headers["X-Device-Id"].FirstOrDefault(),
            context.Request.Headers["User-Agent"].ToString(),
            context.Connection.RemoteIpAddress?.ToString(), ct);
        user.RecordLogin();
        await db.SaveChangesAsync(ct);
        var webClient = IsWebClient(context);
        if (webClient) SetRefreshCookie(context, issued.RawToken, refreshExpiry);
        return Results.Ok(new LoginResponse(pair.AccessToken, pair.AccessTokenExpiresAt,
            webClient ? null : issued.RawToken, webClient ? null : refreshExpiry));
    }

    private static async Task<IResult> EntraLogin(AppDbContext db, ITenantContext tenantContext, ITokenService tokens, SessionService sessions,
        JwtOptions jwt, HttpContext context, CancellationToken ct)
    {
        var objectId = context.User.FindFirst("oid")?.Value;
        var entraTenantId = context.User.FindFirst("tid")?.Value;
        if (string.IsNullOrWhiteSpace(objectId) || string.IsNullOrWhiteSpace(entraTenantId)) return Results.Unauthorized();
        var resolvedTenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_entra_tenant({entraTenantId}, {objectId}) AS \"Value\"").SingleOrDefaultAsync(ct);
        if(resolvedTenantId is null)return Results.Unauthorized();
        await tenantContext.ApplyAsync(db,resolvedTenantId.Value,ct);
        var user = await db.Users.FirstOrDefaultAsync(x => x.TenantId==resolvedTenantId.Value && x.EntraObjectId == objectId && x.EntraTenantId == entraTenantId && x.IsActive, ct);
        if (user is null || !await db.Employees.AnyAsync(x => x.Id == user.EmployeeId && x.TenantId == user.TenantId && x.Status == EmploymentStatus.Active, ct)) return Results.Unauthorized();
        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        if (!AuthenticationPolicy.RequiresEntra(roles)) return Results.Forbid();
        var pair = tokens.Create(user.Id, user.TenantId, user.EmployeeId, roles, permissions, user.SecurityStamp);
        var refreshExpiry = DateTimeOffset.UtcNow.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90));
        var issued = await sessions.CreateAsync(user.TenantId, user.Id, refreshExpiry,
            context.Request.Headers["X-Device-Id"].FirstOrDefault(), context.Request.Headers["User-Agent"].ToString(),
            context.Connection.RemoteIpAddress?.ToString(), ct);
        user.RecordLogin(); await db.SaveChangesAsync(ct);
        SetRefreshCookie(context, issued.RawToken, refreshExpiry);
        return Results.Ok(new LoginResponse(pair.AccessToken, pair.AccessTokenExpiresAt, null, null));
    }

    private static async Task<IResult> Refresh(RefreshRequest request, AppDbContext db, ITokenService tokens,
        SessionService sessions, JwtOptions jwt, ITenantContext tenantContext, HttpContext context, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var customerRefreshToken = context.Request.Cookies[CustomerRefreshCookieName];
        if (!string.IsNullOrWhiteSpace(customerRefreshToken) && string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            var hash = SessionService.Hash(customerRefreshToken);
            var customerTenantId=await db.Database.SqlQuery<Guid?>($"SELECT public.app_resolve_customer_refresh_tenant({hash}) AS \"Value\"").SingleOrDefaultAsync(ct);
            if(customerTenantId is null)return Results.Unauthorized();
            await tenantContext.ApplyAsync(db,customerTenantId.Value,ct);
            await using var customerTx = await db.Database.BeginTransactionAsync(ct);
            var storedCustomerToken = await db.CustomerRefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
            if (storedCustomerToken is null) return Results.Unauthorized();
            if (!storedCustomerToken.IsActive(now))
            {
                var family = await db.CustomerRefreshTokens.Where(x => x.TenantId == storedCustomerToken.TenantId &&
                    x.CustomerId == storedCustomerToken.CustomerId && x.RevokedAt == null).ToListAsync(ct);
                foreach (var token in family) token.Revoke(null, now);
                await db.SaveChangesAsync(ct);
                await customerTx.CommitAsync(ct);
                ClearCustomerRefreshCookie(context);
                return Results.Unauthorized();
            }
            var customer = await db.Customers.FirstOrDefaultAsync(x => x.Id == storedCustomerToken.CustomerId &&
                x.TenantId == storedCustomerToken.TenantId && x.Status == AurqythGuard.Domain.Customers.CustomerStatus.Active, ct);
            if (customer is null) { ClearCustomerRefreshCookie(context); return Results.Unauthorized(); }
            var nextRaw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)).TrimEnd('=').Replace('+','-').Replace('/','_');
            var nextHash = SessionService.Hash(nextRaw);
            if (!storedCustomerToken.Revoke(nextHash, now)) return Results.Conflict();
            db.CustomerRefreshTokens.Add(new AurqythGuard.Domain.Customers.CustomerRefreshToken(
                storedCustomerToken.TenantId, storedCustomerToken.CustomerId, nextHash,
                now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90)),
                context.Request.Headers["X-Device-Id"].FirstOrDefault(),
                context.Request.Headers["User-Agent"].ToString(), context.Connection.RemoteIpAddress?.ToString()));
            try { await db.SaveChangesAsync(ct); await customerTx.CommitAsync(ct); }
            catch (DbUpdateConcurrencyException) { await customerTx.RollbackAsync(ct); return Results.Conflict(); }
            SetCustomerRefreshCookie(context, nextRaw, now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90)));
            return Results.Ok(new { accessToken = tokens.CreateCustomerAccessToken(customer.Id, customer.TenantId),
                accessTokenExpiresAt = now.AddMinutes(Math.Clamp(jwt.AccessTokenMinutes, 1, 15)), refreshToken = (string?)null });
        }
        var presentedRefreshToken = request.RefreshToken ?? context.Request.Cookies[RefreshCookieName];
        if (string.IsNullOrWhiteSpace(presentedRefreshToken)) return Results.Unauthorized();
        var rotated = await sessions.RotateAsync(presentedRefreshToken, now,
            now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90)),
            context.Request.Headers["X-Device-Id"].FirstOrDefault(),
            context.Request.Headers["User-Agent"].ToString(),
            context.Connection.RemoteIpAddress?.ToString(), ct);
        if (!rotated.Success || string.IsNullOrWhiteSpace(rotated.ReplacedBy))
            return Results.Unauthorized();

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == rotated.UserId && x.TenantId == rotated.TenantId && x.IsActive, ct);
        if (user is null || !await db.Employees.AnyAsync(x => x.Id == user.EmployeeId && x.TenantId == user.TenantId && x.Status == EmploymentStatus.Active, ct)) return Results.Unauthorized();
        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        var pair = tokens.Create(user.Id, user.TenantId, user.EmployeeId, roles, permissions, user.SecurityStamp);
        var refreshExpiry = now.AddDays(Math.Clamp(jwt.RefreshTokenDays, 1, 90));
        var webClient = IsWebClient(context);
        if (webClient) SetRefreshCookie(context, rotated.ReplacedBy, refreshExpiry);
        return Results.Ok(new RefreshResponse(pair.AccessToken, pair.AccessTokenExpiresAt,
            webClient ? null : rotated.ReplacedBy, webClient ? null : refreshExpiry));
    }

    private static bool IsWebClient(HttpContext context) =>
        string.Equals(context.Request.Headers["X-Client-Type"].FirstOrDefault(), "web", StringComparison.OrdinalIgnoreCase);

    private const string RefreshCookieName = "aurqythguard.refresh";
    private const string CustomerRefreshCookieName = "aurqythguard.customer.refresh";

    private static void SetRefreshCookie(HttpContext context, string token, DateTimeOffset expiresAt)
    {
        ClearCustomerRefreshCookie(context);
        context.Response.Cookies.Append(RefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = context.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
            Path = "/api/v1/identity",
            Expires = expiresAt,
            IsEssential = true
        });
    }

    private static void ClearRefreshCookie(HttpContext context)
    {
        ClearCustomerRefreshCookie(context);
        context.Response.Cookies.Delete(RefreshCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = context.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
            Path = "/api/v1/identity"
        });
    }

    private static void SetCustomerRefreshCookie(HttpContext context, string token, DateTimeOffset expiresAt) =>
        context.Response.Cookies.Append(CustomerRefreshCookieName, token, new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps,
            SameSite = context.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
            Path = "/api/v1", Expires = expiresAt, IsEssential = true
        });

    private static void ClearCustomerRefreshCookie(HttpContext context) =>
        context.Response.Cookies.Delete(CustomerRefreshCookieName, new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps,
            SameSite = context.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
            Path = "/api/v1"
        });

    private static async Task<IResult> GetCurrentIdentity(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Unauthorized();
        if (actor.CustomerId is Guid customerId)
        {
            var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(
                x => x.Id == customerId && x.TenantId == actor.TenantId && x.Status == AurqythGuard.Domain.Customers.CustomerStatus.Active, ct);
            if (customer is null) return Results.Unauthorized();
            return Results.Ok(new
            {
                id = customer.Id,
                userId = customer.Id,
                displayName = customer.FullName,
                email = customer.Email ?? "",
                role = "Customer",
                tenantId = customer.TenantId,
                employeeId = (Guid?)null,
                branchId = customer.BranchId,
                branchName = (string?)null,
                permissions = Array.Empty<string>()
            });
        }
        if (actor.UserId is null) return Results.Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.UserId && x.TenantId == actor.TenantId && x.IsActive, ct);
        if (user is null) return Results.Unauthorized();
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == user.EmployeeId && x.TenantId == user.TenantId, ct);
        if (employee is null || employee.Status != EmploymentStatus.Active) return Results.Unauthorized();
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == employee.BranchId && x.TenantId == user.TenantId, ct);
        var (roles, permissions) = await LoadAuthorizationAsync(db, user.TenantId, user.Id, ct);
        var role = roles.FirstOrDefault() switch
        {
            "Owner" or "Company Owner" => "Company Owner",
            "Company Admin" => "Company Admin",
            "HR Admin" => "HR Admin",
            "Field Manager" => "Field Manager",
            "Regional Manager" => "Regional Manager",
            "Finance Manager" => "Finance Manager",
            "Auditor" => "Auditor",
            "Super Admin" or "FieldGuard Super Admin" => "FieldGuard Super Admin",
            "Customer" => "Customer",
            _ => "Field Employee"
        };
        return Results.Ok(new
        {
            id = user.Id,
            userId = user.Id,
            displayName = user.DisplayName,
            email = user.Email,
            role,
            tenantId = user.TenantId,
            employeeId = user.EmployeeId,
            branchId = branch?.Id,
            branchName = branch?.Name,
            permissions
        });
    }

    private static async Task<IResult> Logout(RefreshRequest request, AppDbContext db, SessionService sessions, ICurrentActor actor, HttpContext context, CancellationToken ct)
    {
        if (!actor.IsAuthenticated || actor.TenantId is null) return Results.Unauthorized();
        if (actor.CustomerId is Guid customerId)
        {
            var customerToken = context.Request.Cookies[CustomerRefreshCookieName];
            if (!string.IsNullOrWhiteSpace(customerToken))
            {
                var hash = SessionService.Hash(customerToken);
                var stored = await db.CustomerRefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash &&
                    x.TenantId == actor.TenantId && x.CustomerId == customerId, ct);
                if (stored is not null && stored.Revoke(null, DateTimeOffset.UtcNow)) await db.SaveChangesAsync(ct);
            }
            ClearCustomerRefreshCookie(context);
            return Results.NoContent();
        }
        if (actor.UserId is null) return Results.Unauthorized();
        var refreshToken = request.RefreshToken ?? context.Request.Cookies[RefreshCookieName];
        if (!string.IsNullOrWhiteSpace(refreshToken))
            await sessions.RevokeAsync(refreshToken, actor.TenantId.Value, actor.UserId.Value, DateTimeOffset.UtcNow, ct);
        ClearRefreshCookie(context);
        return Results.NoContent();
    }

    private static async Task<(List<string> Roles, List<string> Permissions)> LoadAuthorizationAsync(
        AppDbContext db, Guid tenantId, Guid userId, CancellationToken ct)
    {
        var roles = await (from userRole in db.UserRoles
                           join role in db.Roles on userRole.RoleId equals role.Id
                           where userRole.TenantId == tenantId && userRole.UserId == userId && role.TenantId == tenantId
                           select role.Name).Distinct().ToListAsync(ct);
        var permissions = await (from userRole in db.UserRoles
                                 join rolePermission in db.RolePermissions on userRole.RoleId equals rolePermission.RoleId
                                 join permission in db.Permissions on rolePermission.PermissionId equals permission.Id
                                 where userRole.TenantId == tenantId && userRole.UserId == userId
                                 select permission.Code).Distinct().ToListAsync(ct);
        return (roles, permissions);
    }


    private static DayOfWeek NextDay(DayOfWeek day) => (DayOfWeek)(((int)day + 1) % 7);

    private static async Task<IResult> ListMyTasks(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var tasks = await db.TaskAssignments.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderBy(x => x.DueAt).Select(x => new { x.Id, x.Title, x.Description, x.DueAt, Status = x.Status.ToString() })
            .ToListAsync(ct);
        return Results.Ok(tasks);
    }

    private static async Task<IResult> CreateTask(CreateTaskRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == request.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.NotFound();
        var task = new TaskAssignment(actor.TenantId.Value, request.BranchId, request.EmployeeId, request.Title, request.Description, request.DueAt);
        db.TaskAssignments.Add(task);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tasks/{task.Id}", new { task.Id, task.Title, task.EmployeeId, Status = task.Status.ToString() });
    }

    private static async Task<IResult> UpdateTaskStatus(Guid taskId, UpdateTaskStatusRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        if (!Enum.TryParse<WorkItemStatus>(request.Status, true, out var status)) return Results.BadRequest(new ApiError("invalid_status", "Unknown task status.", null));
        var task = await db.TaskAssignments.FirstOrDefaultAsync(x => x.Id == taskId && x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId, ct);
        if (task is null) return Results.NotFound();
        try { task.Transition(status); await db.SaveChangesAsync(ct); }
        catch (InvalidOperationException) { return Results.Conflict(new ApiError("invalid_transition", "Task cannot transition to that state.", null)); }
        return Results.Ok(new { task.Id, Status = task.Status.ToString(), task.CompletedAt });
    }

    private static async Task<IResult> SubmitLeave(CreateLeaveRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var leave = new LeaveRequest(actor.TenantId.Value, actor.EmployeeId.Value, request.StartDate, request.EndDate, request.LeaveType, request.Reason);
        db.LeaveRequests.Add(leave);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/leave/{leave.Id}", new { leave.Id, State = leave.State.ToString(), leave.StartDate, leave.EndDate });
    }

    private static async Task<IResult> ListMyLeave(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var rows = await db.LeaveRequests.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderByDescending(x => x.StartDate).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> ReviewLeave(Guid leaveId, ReviewWorkflowRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var leave = await db.LeaveRequests.FirstOrDefaultAsync(x => x.Id == leaveId && x.TenantId == actor.TenantId, ct);
        if (leave is null) return Results.NotFound();
        var leaveBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == leave.EmployeeId && x.TenantId == actor.TenantId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (leaveBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, leaveBranchId, ct)).Allowed) return Results.NotFound();
        try { leave.Review(actor.UserId.Value, request.Approve, request.Note); await db.SaveChangesAsync(ct); }
        catch (InvalidOperationException) { return Results.Conflict(new ApiError("already_reviewed", "Leave request is no longer pending.", null)); }
        return Results.Ok(new { leave.Id, State = leave.State.ToString(), leave.ReviewedAt });
    }

    private static async Task<IResult> ListMyAttendanceCorrections(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var rows = await db.AttendanceCorrectionRequests.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.AttendanceRecordId, x.ProposedTime, x.Reason, State = x.State.ToString(), x.ReviewedAt, x.ReviewNote })
            .ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> SubmitAttendanceCorrection(CreateAttendanceCorrectionRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var record = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == request.AttendanceRecordId && x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId, ct);
        if (record is null) return Results.NotFound();
        var correction = new AttendanceCorrectionRequest(actor.TenantId.Value, actor.EmployeeId.Value, record.Id, request.ProposedTime, request.Reason);
        db.AttendanceCorrectionRequests.Add(correction);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/attendance/corrections/{correction.Id}", new { correction.Id, State = correction.State.ToString() });
    }

    private static async Task<IResult> ReviewAttendanceCorrection(Guid correctionId, ReviewWorkflowRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        var correction = await db.AttendanceCorrectionRequests.FirstOrDefaultAsync(x => x.Id == correctionId && x.TenantId == actor.TenantId, ct);
        if (correction is null) return Results.NotFound();
        var correctionBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == correction.EmployeeId && x.TenantId == actor.TenantId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (correctionBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, correctionBranchId, ct)).Allowed) return Results.NotFound();
        try
        {
            correction.Review(actor.UserId.Value, request.Approve, request.Note);
            if (request.Approve)
            {
                var record = await db.AttendanceRecords.FirstOrDefaultAsync(x => x.Id == correction.AttendanceRecordId && x.TenantId == actor.TenantId, ct);
                if (record is null) return Results.Conflict(new ApiError("attendance_not_found", "Linked attendance record is missing.", null));
                // Original event timestamp remains immutable; approved correction is persisted as an audited correction request.
            }
            await db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException) { return Results.Conflict(new ApiError("already_reviewed", "Correction is no longer pending.", null)); }
        return Results.Ok(new { correction.Id, State = correction.State.ToString(), correction.ReviewedAt });
    }

    private static async Task<IResult> CreateSchedule(CreateScheduleRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (request.DayOfWeek is < 0 or > 6) return Results.BadRequest(new ApiError("invalid_day", "DayOfWeek must be 0 through 6.", null));
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == request.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.NotFound();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return Results.BadRequest(new ApiError("invalid_timezone", "Unknown time zone.", null));
        }
        var schedule = new WorkSchedule(actor.TenantId.Value, request.BranchId, request.EmployeeId,
            (DayOfWeek)request.DayOfWeek, request.StartTime, request.EndTime, request.TimeZoneId, request.CrossesMidnight);
        db.WorkSchedules.Add(schedule);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/schedules/{schedule.Id}", new { schedule.Id, schedule.EmployeeId, schedule.DayOfWeek, schedule.StartTime, schedule.EndTime, schedule.TimeZoneId, schedule.CrossesMidnight });
    }

    private static async Task<IResult> ListEmployeeSchedules(Guid employeeId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var exists = await db.Employees.AnyAsync(x => x.Id == employeeId && x.TenantId == actor.TenantId, ct);
        if (!exists) return Results.NotFound();
        var employeeBranchId = await db.Employees.AsNoTracking().Where(x => x.Id == employeeId && x.TenantId == actor.TenantId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
        if (employeeBranchId is null || !(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employeeBranchId, ct)).Allowed) return Results.NotFound();
        var rows = await db.WorkSchedules.AsNoTracking().Where(x => x.TenantId == actor.TenantId && x.EmployeeId == employeeId)
            .OrderBy(x => x.DayOfWeek).Select(x => new { x.Id, x.DayOfWeek, x.StartTime, x.EndTime, x.TimeZoneId, x.CrossesMidnight, x.BranchId })
            .ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> CreateGeofence(CreateGeofenceRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == actor.TenantId, ct)) return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct)).Allowed) return Results.NotFound();
        var existing = await db.Geofences.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.BranchId == request.BranchId, ct);
        if (existing is not null) return Results.Conflict(new ApiError("geofence_exists", "Branch already has a geofence.", null));
        var geofence = new Geofence(actor.TenantId.Value, request.BranchId, request.Latitude, request.Longitude, request.RadiusMeters, request.MaxAccuracyMeters);
        db.Geofences.Add(geofence);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/branches/{request.BranchId}/geofence", new { geofence.Id, geofence.Latitude, geofence.Longitude, geofence.RadiusMeters, geofence.MaxAccuracyMeters });
    }

    private static async Task<IResult> GetGeofence(Guid branchId, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct)).Allowed) return Results.NotFound();
        var g = await db.Geofences.AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.BranchId == branchId, ct);
        return g is null ? Results.NotFound() : Results.Ok(new { g.Id, g.BranchId, g.Latitude, g.Longitude, g.RadiusMeters, g.MaxAccuracyMeters, g.IsEnabled, g.AlertEnabled, g.AlertMinimumOutsideMeters, g.AlertCooldownMinutes });
    }

    private static async Task<IResult> RegisterDevice(RegisterDeviceRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        if (!Enum.TryParse<DevicePlatform>(request.Platform, true, out var platform)) return Results.BadRequest(new ApiError("invalid_platform", "Platform must be Android, iOS or Web.", null));
        var existing = await db.DeviceRegistrations.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.DeviceId == request.DeviceId, ct);
        if (existing is not null) return Results.Conflict(new ApiError("device_exists", "Device is already registered.", null));
        var device = new DeviceRegistration(actor.TenantId.Value, actor.EmployeeId.Value, request.DeviceId, platform, request.PublicKeyHash);
        db.DeviceRegistrations.Add(device);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/devices/{device.Id}", new { device.Id, device.DeviceId, Platform = device.Platform.ToString() });
    }

    private static async Task<IResult> RevokeDevice(string deviceId, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var device = await db.DeviceRegistrations.FirstOrDefaultAsync(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.DeviceId == deviceId, ct);
        if (device is null) return Results.NotFound();
        device.Revoke();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateTenant(CreateTenantRequest request, AppDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Code))
            return Results.BadRequest(new ApiError("validation", "Name and code are required.", null));
        var tenant = new Tenant(request.Name, request.Code);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/tenants/{tenant.Id}", new { tenant.Id, tenant.Name, tenant.Code });
    }

    private static async Task<IResult> CreateBranch(CreateBranchRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(request.TimeZoneId); }
        catch (TimeZoneNotFoundException) { return Results.BadRequest(new ApiError("invalid_timezone", "Unknown time zone.", null)); }
        var branchLimit = await db.TenantSubscriptions.Where(x => x.TenantId == actor.TenantId.Value)
            .Join(db.SubscriptionPlans, s => s.PlanId, p => p.Id, (s, p) => p.MaxBranches)
            .FirstOrDefaultAsync(ct);
        if (branchLimit == 0) return Results.Problem("The tenant has no active subscription plan.", statusCode: StatusCodes.Status402PaymentRequired);
        var branchCount = await db.Branches.CountAsync(x => x.TenantId == actor.TenantId.Value && x.IsActive, ct);
        if (branchCount >= branchLimit)
            return Results.Conflict(new ApiError("subscription_limit_reached", "The current subscription plan branch limit has been reached.", null));
        var branch = new Branch(actor.TenantId.Value, request.Name, request.Code, request.TimeZoneId);
        db.Branches.Add(branch);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/branches/{branch.Id}", new { branch.Id, branch.Name, branch.Code });
    }

    private static async Task<IResult> CreateEmployee(CreateEmployeeRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == request.BranchId && x.TenantId == actor.TenantId && x.IsActive, ct);
        if (branch is null) return Results.BadRequest(new ApiError("invalid_branch", "Select an active branch within your tenant.", null));
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branch.Id, ct)).Allowed) return Results.NotFound();
        var employeeLimit = await db.TenantSubscriptions.Where(x => x.TenantId == actor.TenantId.Value)
            .Join(db.SubscriptionPlans, s => s.PlanId, p => p.Id, (s, p) => p.MaxEmployees)
            .FirstOrDefaultAsync(ct);
        if (employeeLimit == 0) return Results.Problem("The tenant has no active subscription plan.", statusCode: StatusCodes.Status402PaymentRequired);
        var employeeCount = await db.Employees.CountAsync(x => x.TenantId == actor.TenantId.Value && x.Status == EmploymentStatus.Active, ct);
        if (employeeCount >= employeeLimit)
            return Results.Conflict(new ApiError("subscription_limit_reached", "The current subscription plan active employee limit has been reached.", null));
        var employee = new Employee(actor.TenantId.Value, branch.Id, request.EmployeeCode,
            request.FirstName, request.LastName, request.Email, request.Phone);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/employees/{employee.Id}",
            new { employee.Id, employee.EmployeeCode, employee.FullName, employee.Email, employee.BranchId });
    }

    private static async Task<IResult> ListEmployees(AppDbContext db, ICurrentActor actor, HttpContext http, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.Employees.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null) query = query.Where(x => branchScope.AllowedBranchIds.Contains(x.BranchId));
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.EmployeeCode).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new { x.Id, x.EmployeeCode, x.FirstName, x.LastName, x.Email, status = x.Status.ToString(), x.BranchId })
            .ToListAsync(ct);
        return Results.Ok(new { page, pageSize, total, items });
    }

    private static async Task<IResult> RecordAttendance(AttendanceEventRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        if (!Enum.TryParse<AttendanceEventType>(request.EventType, true, out var type) ||
            !Enum.TryParse<AttendanceSource>(request.Source, true, out var source))
            return Results.BadRequest(new ApiError("invalid_event", "Unknown attendance event or source.", null));
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return Results.BadRequest(new ApiError("idempotency_required", "Idempotency key is required.", null));
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.Forbid();
        var existing = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(
            x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (existing is not null)
            return Results.Ok(new AttendanceResponse(existing.Id, existing.EventType.ToString(), existing.OccurredAt, existing.Status.ToString(), true));
        var now = DateTimeOffset.UtcNow;
        if (request.OccurredAt > now.AddMinutes(5) || request.OccurredAt < now.AddDays(-7))
            return Results.BadRequest(new ApiError("timestamp_out_of_range", "Attendance timestamp must be within the last 7 days and no more than 5 minutes ahead.", null));

        var scheduleRows = await db.WorkSchedules.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId)
            .ToListAsync(ct);
        if (scheduleRows.Count > 0)
        {
            var scheduled = scheduleRows.Any(schedule =>
            {
                TimeZoneInfo zone;
                try { zone = TimeZoneInfo.FindSystemTimeZoneById(schedule.TimeZoneId); }
                catch (TimeZoneNotFoundException) { return false; }
                var local = TimeZoneInfo.ConvertTime(request.OccurredAt, zone);
                var localDate = DateOnly.FromDateTime(local.DateTime);
                var dayMatches = schedule.DayOfWeek == local.DayOfWeek;
                var afterStart = TimeOnly.FromDateTime(local.DateTime) >= schedule.StartTime;
                var beforeEnd = schedule.CrossesMidnight
                    ? local.DayOfWeek == NextDay(schedule.DayOfWeek) && TimeOnly.FromDateTime(local.DateTime) <= schedule.EndTime
                    : TimeOnly.FromDateTime(local.DateTime) <= schedule.EndTime;
                if (schedule.CrossesMidnight)
                    return (dayMatches && afterStart) || (local.DayOfWeek == NextDay(schedule.DayOfWeek) && TimeOnly.FromDateTime(local.DateTime) <= schedule.EndTime);
                return dayMatches && afterStart && beforeEnd;
            });
            if (!scheduled)
                return Results.Conflict(new ApiError("outside_work_schedule", "Attendance event is outside the employee's configured work schedule.", null));
        }

        if (source == AttendanceSource.Gps)
        {
            if (request.Latitude is null || request.Longitude is null || request.AccuracyMeters is null)
                return Results.BadRequest(new ApiError("gps_required", "GPS attendance requires coordinates and reported accuracy.", null));
            var fence = await db.Geofences.AsNoTracking().FirstOrDefaultAsync(
                x => x.TenantId == actor.TenantId && x.BranchId == employee.BranchId && x.IsEnabled, ct);
            if (fence is not null && !fence.Contains(request.Latitude.Value, request.Longitude.Value, request.AccuracyMeters.Value))
            {
                await GeofenceAlertRecorder.RecordAsync(db, fence, employee.Id, request.Latitude.Value,
                    request.Longitude.Value, request.AccuracyMeters.Value, request.OccurredAt, ct);
                return Results.Conflict(new ApiError("outside_geofence", "Attendance location is outside the configured branch geofence or its accuracy threshold.", null));
            }
        }

        if (type is AttendanceEventType.CheckOut or AttendanceEventType.BreakStart or AttendanceEventType.BreakEnd)
        {
            var previous = await db.AttendanceRecords.AsNoTracking().Where(x =>
                x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.Status == AttendanceStatus.Accepted)
                .OrderByDescending(x => x.OccurredAt).FirstOrDefaultAsync(ct);
            var allowed = (type, previous?.EventType) switch
            {
                (AttendanceEventType.CheckOut, AttendanceEventType.CheckIn) => true,
                (AttendanceEventType.BreakStart, AttendanceEventType.CheckIn) => true,
                (AttendanceEventType.BreakStart, AttendanceEventType.BreakEnd) => true,
                (AttendanceEventType.BreakEnd, AttendanceEventType.BreakStart) => true,
                _ => false
            };
            if (!allowed) return Results.Conflict(new ApiError("invalid_attendance_transition", "Attendance event does not follow the current attendance state.", null));
        }
        else if (type == AttendanceEventType.CheckIn)
        {
            var last = await db.AttendanceRecords.AsNoTracking().Where(x =>
                x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.Status == AttendanceStatus.Accepted)
                .OrderByDescending(x => x.OccurredAt).FirstOrDefaultAsync(ct);
            if (last?.EventType is AttendanceEventType.CheckIn or AttendanceEventType.BreakStart)
                return Results.Conflict(new ApiError("already_checked_in", "An active attendance session already exists.", null));
        }

        var record = new AttendanceRecord(actor.TenantId.Value, employee.BranchId, actor.EmployeeId.Value, type,
            request.OccurredAt, source, request.IdempotencyKey, request.Latitude, request.Longitude, request.AccuracyMeters, request.EvidenceReference);
        db.AttendanceRecords.Add(record);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var duplicate = await db.AttendanceRecords.AsNoTracking().FirstAsync(
                x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == request.IdempotencyKey, ct);
            return Results.Ok(new AttendanceResponse(duplicate.Id, duplicate.EventType.ToString(), duplicate.OccurredAt, duplicate.Status.ToString(), true));
        }
        return Results.Created($"/api/v1/attendance/events/{record.Id}",
            new AttendanceResponse(record.Id, record.EventType.ToString(), record.OccurredAt, record.Status.ToString(), false));
    }

    private static async Task<IResult> SyncAttendance(AttendanceSyncRequest request, AppDbContext db,
        ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        if (request.Events is null || request.Events.Count is < 1 or > 50)
            return Results.BadRequest(new ApiError("invalid_batch", "Attendance sync must contain between 1 and 50 events.", null));
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.Forbid();

        var results = new List<AttendanceSyncItemResult>();
        var accepted = 0;
        var duplicate = 0;
        var rejected = 0;
        var ordered = request.Events.OrderBy(x => x.OccurredAt).ToList();

        foreach (var item in ordered)
        {
            if (string.IsNullOrWhiteSpace(item.IdempotencyKey) ||
                !Enum.TryParse<AttendanceEventType>(item.EventType, true, out var eventType) ||
                !Enum.TryParse<AttendanceSource>(item.Source, true, out var source))
            {
                rejected++;
                results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "invalid_event", "Event type, source and idempotency key are required."));
                continue;
            }

            var already = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(
                x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == item.IdempotencyKey, ct);
            if (already is not null)
            {
                duplicate++;
                results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "duplicate", already.Id, null, null));
                continue;
            }

            var now = DateTimeOffset.UtcNow;
            if (item.OccurredAt > now.AddMinutes(5) || item.OccurredAt < now.AddDays(-7))
            {
                rejected++;
                results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "timestamp_out_of_range", "Timestamp is outside the accepted offline synchronization window."));
                continue;
            }

            if (source == AttendanceSource.Gps)
            {
                if (item.Latitude is null || item.Longitude is null || item.AccuracyMeters is null)
                {
                    rejected++;
                    results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "gps_required", "GPS coordinates and accuracy are required for GPS source events."));
                    continue;
                }
                var fence = await db.Geofences.AsNoTracking().FirstOrDefaultAsync(
                    x => x.TenantId == actor.TenantId && x.BranchId == employee.BranchId && x.IsEnabled, ct);
                if (fence is not null && !fence.Contains(item.Latitude.Value, item.Longitude.Value, item.AccuracyMeters.Value))
                {
                    await GeofenceAlertRecorder.RecordAsync(db, fence, employee.Id, item.Latitude.Value,
                        item.Longitude.Value, item.AccuracyMeters.Value, item.OccurredAt, ct);
                    rejected++;
                    results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "outside_geofence", "GPS evidence is outside the configured geofence."));
                    continue;
                }
            }

            var previous = await db.AttendanceRecords.AsNoTracking()
                .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.OccurredAt <= item.OccurredAt && x.Status == AttendanceStatus.Accepted)
                .OrderByDescending(x => x.OccurredAt).FirstOrDefaultAsync(ct);
            var allowed = eventType switch
            {
                AttendanceEventType.CheckIn => previous?.EventType is null or AttendanceEventType.CheckOut,
                AttendanceEventType.BreakStart => previous?.EventType is AttendanceEventType.CheckIn or AttendanceEventType.BreakEnd,
                AttendanceEventType.BreakEnd => previous?.EventType == AttendanceEventType.BreakStart,
                AttendanceEventType.CheckOut => previous?.EventType is AttendanceEventType.CheckIn or AttendanceEventType.BreakEnd,
                _ => false
            };
            if (!allowed)
            {
                rejected++;
                results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "invalid_transition", "Event does not follow the previous attendance state."));
                continue;
            }

            var record = new AttendanceRecord(actor.TenantId.Value, employee.BranchId, employee.Id,
                eventType, item.OccurredAt, source, item.IdempotencyKey, item.Latitude, item.Longitude,
                item.AccuracyMeters, item.EvidenceReference);
            db.AttendanceRecords.Add(record);
            try
            {
                await db.SaveChangesAsync(ct);
                accepted++;
                results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "accepted", record.Id, null, null));
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var raced = await db.AttendanceRecords.AsNoTracking().FirstOrDefaultAsync(
                    x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.IdempotencyKey == item.IdempotencyKey, ct);
                if (raced is not null)
                {
                    duplicate++;
                    results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "duplicate", raced.Id, null, null));
                }
                else
                {
                    rejected++;
                    results.Add(new AttendanceSyncItemResult(item.IdempotencyKey, "rejected", null, "persistence_conflict", "Event could not be persisted."));
                }
            }
        }

        return Results.Ok(new AttendanceSyncResponse(accepted, duplicate, rejected, results));
    }

    private static async Task<IResult> MyAttendance(AppDbContext db, ICurrentActor actor, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var start = from ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30));
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (end < start || end.DayNumber - start.DayNumber > 93)
            return Results.BadRequest(new ApiError("invalid_range", "Range must be 94 days or less.", null));
        var lower = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var upper = end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var records = await db.AttendanceRecords.AsNoTracking().Where(x =>
            x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.OccurredAt >= lower && x.OccurredAt < upper)
            .OrderBy(x => x.OccurredAt).ToListAsync(ct);
        return Results.Ok(records);
    }

    private static async Task<IResult> CreateQrChallenge(CreateQrChallengeRequest request, AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        if (!await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.TenantId == actor.TenantId && x.IsActive, ct))
            return Results.NotFound();
        if (!(await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, request.BranchId, ct)).Allowed)
            return Results.NotFound();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var challenge = new QrChallenge(actor.TenantId.Value, request.BranchId, hash,
            DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(request.LifetimeSeconds, 15, 120)));
        db.QrChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new QrChallengeResponse(token, challenge.ExpiresAt));
    }

    private static async Task<IResult> RedeemQr(RedeemQrRequest request, AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var employee = await db.Employees.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == actor.EmployeeId && x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.Status == EmploymentStatus.Active, ct);
        if (employee is null) return Results.Forbid();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Token)));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var challenge = await db.QrChallenges.FirstOrDefaultAsync(
            x => x.TenantId == actor.TenantId && x.BranchId == request.BranchId && x.TokenHash == hash, ct);
        if (challenge is null || !challenge.TryRedeem(actor.EmployeeId.Value, DateTimeOffset.UtcNow))
            return Results.Conflict(new ApiError("qr_expired_or_used", "QR challenge invalid, expired or already redeemed.", null));
        var record = new AttendanceRecord(actor.TenantId.Value, employee.BranchId, employee.Id, AttendanceEventType.CheckIn,
            request.OccurredAt, AttendanceSource.Qr, request.IdempotencyKey, null, null, null, null);
        db.AttendanceRecords.Add(record);
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException) { await tx.RollbackAsync(ct); return Results.Conflict(new ApiError("attendance_conflict", "QR redemption conflict.", null)); }
        return Results.Created($"/api/v1/attendance/events/{record.Id}",
            new AttendanceResponse(record.Id, record.EventType.ToString(), record.OccurredAt, record.Status.ToString(), false));
    }

    private static async Task<IResult> ListAttendance(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from record in db.AttendanceRecords.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { record.TenantId, record.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          join branch in db.Branches.AsNoTracking() on new { record.TenantId, record.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where record.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(record.BranchId))
                          orderby record.OccurredAt descending
                          select new
                          {
                              id = record.Id,
                              employeeId = employee.Id,
                              employeeName = employee.FirstName + " " + employee.LastName,
                              branchId = branch.Id,
                              branchName = branch.Name,
                              eventType = record.EventType.ToString(),
                              occurredAt = record.OccurredAt,
                              source = record.Source.ToString(),
                              status = record.Status.ToString(),
                              accuracyMeters = record.AccuracyMeters,
                              reviewReason = record.ReviewReason
                          }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListAttendanceCorrections(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from correction in db.AttendanceCorrectionRequests.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { correction.TenantId, correction.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where correction.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby correction.CreatedAt descending
                          select new
                          {
                              id = correction.Id,
                              employeeId = employee.Id,
                              employeeName = employee.FirstName + " " + employee.LastName,
                              attendanceRecordId = correction.AttendanceRecordId,
                              proposedTime = correction.ProposedTime,
                              reason = correction.Reason,
                              status = correction.State.ToString(),
                              submittedAt = correction.CreatedAt,
                              reviewedAt = correction.ReviewedAt,
                              reviewNote = correction.ReviewNote
                          }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListSchedules(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from schedule in db.WorkSchedules.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { schedule.TenantId, schedule.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          join branch in db.Branches.AsNoTracking() on new { schedule.TenantId, schedule.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where schedule.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(schedule.BranchId))
                          orderby schedule.DayOfWeek, schedule.StartTime
                          select new
                          {
                              id = schedule.Id,
                              employeeId = employee.Id,
                              employeeName = employee.FirstName + " " + employee.LastName,
                              branchId = branch.Id,
                              branchName = branch.Name,
                              dayOfWeek = schedule.DayOfWeek,
                              startTime = schedule.StartTime,
                              endTime = schedule.EndTime,
                              timeZoneId = schedule.TimeZoneId,
                              crossesMidnight = schedule.CrossesMidnight
                          }).ToListAsync(ct);
        var items = rows.Select(x => new
        {
            x.id, x.employeeId, x.employeeName, x.branchId, x.branchName,
            dayOfWeek = x.dayOfWeek.ToString(),
            startTime = x.startTime.ToString("HH:mm"),
            endTime = x.endTime.ToString("HH:mm"),
            x.timeZoneId, x.crossesMidnight, status = "Active"
        });
        return Results.Ok(new { items });
    }

    private static async Task<IResult> DashboardOverview(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var tenantId = actor.TenantId.Value;
        var canReadTeam = http.User.HasClaim("permission", "employee.read");
        var employeeScope = canReadTeam ? (Guid?)null : actor.EmployeeId;
        if (!canReadTeam && employeeScope is null) return Results.Forbid();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var startToday = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var startWeek = startToday.AddDays(-6);
        var scopedEmployeeIds = db.Employees.AsNoTracking()
            .Where(x => x.TenantId == tenantId &&
                (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(x.BranchId)))
            .Select(x => x.Id);
        if (employeeScope is not null) scopedEmployeeIds = scopedEmployeeIds.Where(x => x == employeeScope.Value);
        var employeesQuery = db.Employees.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.Status == EmploymentStatus.Active && scopedEmployeeIds.Contains(x.Id));
        var totalEmployees = await employeesQuery.CountAsync(ct);
        var attendanceQuery = db.AttendanceRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.OccurredAt >= startToday);
        attendanceQuery = attendanceQuery.Where(x => scopedEmployeeIds.Contains(x.EmployeeId));
        var todayEvents = await attendanceQuery.Select(x => new { x.EmployeeId, x.EventType, x.OccurredAt }).ToListAsync(ct);
        var onDuty = todayEvents.GroupBy(x => x.EmployeeId)
            .Count(group => group.OrderByDescending(x => x.OccurredAt).First().EventType == AttendanceEventType.CheckIn);
        var visitsQuery = db.Visits.AsNoTracking().Where(x => x.TenantId == tenantId && x.PlannedAt >= startWeek);
        visitsQuery = visitsQuery.Where(x => scopedEmployeeIds.Contains(x.EmployeeId));
        var visits = await visitsQuery.Select(x => new { x.PlannedAt, State = x.State.ToString() }).ToListAsync(ct);
        var trend = Enumerable.Range(0, 7).Select(offset =>
        {
            var day = today.AddDays(offset - 6);
            var count = visits.Count(x => DateOnly.FromDateTime(x.PlannedAt.UtcDateTime) == day);
            return new { day = day.ToString("ddd"), visits = count, target = 0 };
        }).ToArray();
        var pendingLeaveQuery = db.LeaveRequests.AsNoTracking().Where(x => x.TenantId == tenantId && x.State == LeaveState.Submitted);
        pendingLeaveQuery = pendingLeaveQuery.Where(x => scopedEmployeeIds.Contains(x.EmployeeId));
        var pendingLeave = await pendingLeaveQuery.CountAsync(ct);
        var pendingCorrectionsQuery = db.AttendanceCorrectionRequests.AsNoTracking().Where(x => x.TenantId == tenantId && x.State == CorrectionState.Submitted);
        pendingCorrectionsQuery = pendingCorrectionsQuery.Where(x => scopedEmployeeIds.Contains(x.EmployeeId));
        var pendingCorrections = await pendingCorrectionsQuery.CountAsync(ct);
        var totalVisits = visits.Count;
        var metrics = new[]
        {
            new { label = "Active employees", value = totalEmployees.ToString(), change = "Current tenant scope", tone = "positive", icon = "users" },
            new { label = "Today's check-ins", value = onDuty.ToString(), change = "Accepted check-in events", tone = "positive", icon = "badge-check" },
            new { label = "Visits this week", value = totalVisits.ToString(), change = "Scheduled and recorded visits", tone = "positive", icon = "clock" },
            new { label = "Items awaiting review", value = (pendingLeave + pendingCorrections).ToString(), change = "Leave and attendance corrections", tone = "warning", icon = "shield-alert" }
        };
        return Results.Ok(new
        {
            metrics,
            activity = Array.Empty<object>(),
            trend,
            summary = new { totalVisits, changePercent = 0 },
            teamPulse = new
            {
                score = totalEmployees == 0 ? 0 : Math.Round(onDuty * 100d / totalEmployees, 1),
                onDuty,
                totalEmployees,
                approvedBreaks = 0,
                awaitingCheckIn = Math.Max(0, totalEmployees - onDuty),
                statusLabel = onDuty == totalEmployees && totalEmployees > 0 ? "All active employees checked in" : "Live workforce status",
                description = "Calculated from accepted attendance check-in events for the current UTC day."
            },
            attention = new
            {
                count = pendingLeave + pendingCorrections,
                items = Array.Empty<object>()
            }
        });
    }


    private static async Task<IResult> ListBranches(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var branchQuery = db.Branches.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        if (branchScope.AllowedBranchIds is not null) branchQuery = branchQuery.Where(x => branchScope.AllowedBranchIds.Contains(x.Id));
        if (http.User.HasClaim("permission", "branch.access.manage"))
            branchQuery = db.Branches.AsNoTracking().Where(x => x.TenantId == actor.TenantId);
        var rows = await branchQuery
            .OrderBy(x => x.Name).Select(x => new { id = x.Id, name = x.Name, code = x.Code, timeZoneId = x.TimeZoneId, status = x.IsActive ? "Active" : "Inactive" }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListVisits(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from visit in db.Visits.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { visit.TenantId, visit.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where visit.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby visit.PlannedAt descending
                          select new { id = visit.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, customerId = visit.CustomerId, title = visit.Title, plannedAt = visit.PlannedAt, status = visit.State.ToString() }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListExpenses(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from claim in db.ExpenseClaims.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { claim.TenantId, claim.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where claim.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby claim.CreatedAt descending
                          select new { id = claim.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, amount = claim.Amount, currency = claim.Currency, description = claim.Description, status = claim.State.ToString(), createdAt = claim.CreatedAt, reviewedAt = claim.ReviewedAt, reviewNote = claim.ReviewNote }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListLeaveRequests(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from leave in db.LeaveRequests.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { leave.TenantId, leave.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where leave.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby leave.CreatedAt descending
                          select new { id = leave.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, startDate = leave.StartDate, endDate = leave.EndDate, leaveType = leave.LeaveType, reason = leave.Reason, status = leave.State.ToString(), createdAt = leave.CreatedAt, reviewedAt = leave.ReviewedAt }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListPayroll(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from payroll in db.PayrollRecords.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { payroll.TenantId, payroll.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where payroll.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby payroll.Year descending, payroll.Month descending
                          select new { id = payroll.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, year = payroll.Year, month = payroll.Month, grossAmount = payroll.GrossAmount, deductionAmount = payroll.DeductionAmount, netAmount = payroll.NetAmount, currency = payroll.Currency, reference = payroll.Reference, state = payroll.State, publishedAt = payroll.PublishedAt }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListTasks(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from task in db.TaskAssignments.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { task.TenantId, task.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where task.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby task.DueAt
                          select new { id = task.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, title = task.Title, description = task.Description, dueAt = task.DueAt, status = task.Status.ToString() }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListDevices(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from device in db.DeviceRegistrations.AsNoTracking()
                          join employee in db.Employees.AsNoTracking() on new { device.TenantId, device.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                          where device.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(employee.BranchId))
                          orderby device.CreatedAt descending
                          select new { id = device.Id, employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, deviceId = device.DeviceId, platform = device.Platform.ToString(), status = device.IsActive ? "Active" : "Revoked", lastSeenAt = device.LastSeenAt, createdAt = device.CreatedAt }).Take(500).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }

    private static async Task<IResult> ListGeofences(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var rows = await (from fence in db.Geofences.AsNoTracking()
                          join branch in db.Branches.AsNoTracking() on new { fence.TenantId, fence.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                          where fence.TenantId == actor.TenantId && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(branch.Id))
                          select new { id = fence.Id, branchId = branch.Id, branchName = branch.Name, latitude = fence.Latitude, longitude = fence.Longitude, radiusMeters = fence.RadiusMeters, maxAccuracyMeters = fence.MaxAccuracyMeters, alertEnabled = fence.AlertEnabled, alertMinimumOutsideMeters = fence.AlertMinimumOutsideMeters, alertCooldownMinutes = fence.AlertCooldownMinutes, status = fence.IsEnabled ? "Enabled" : "Disabled" }).ToListAsync(ct);
        return Results.Ok(new { items = rows });
    }


    private static async Task<IResult> ListLiveLocations(AppDbContext db, ICurrentActor actor, HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var since = DateTimeOffset.UtcNow.AddHours(-12);
        var records = await (from record in db.AttendanceRecords.AsNoTracking()
                             join employee in db.Employees.AsNoTracking() on new { record.TenantId, record.EmployeeId } equals new { employee.TenantId, EmployeeId = employee.Id }
                             join branch in db.Branches.AsNoTracking() on new { record.TenantId, record.BranchId } equals new { branch.TenantId, BranchId = branch.Id }
                             where record.TenantId == actor.TenantId && record.OccurredAt >= since && record.Latitude != null && record.Longitude != null && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(record.BranchId))
                             orderby record.OccurredAt descending
                             select new { employeeId = employee.Id, employeeName = employee.FirstName + " " + employee.LastName, branchName = branch.Name, latitude = record.Latitude, longitude = record.Longitude, status = record.Status.ToString(), lastUpdatedAt = record.OccurredAt, accuracyMeters = record.AccuracyMeters }).Take(2000).ToListAsync(ct);
        var latest = records.GroupBy(x => x.employeeId).Select(group => group.First()).ToList();
        return Results.Ok(new { items = latest });
    }

    private static async Task<IResult> LocationHeatmap(AppDbContext db, ICurrentActor actor, HttpContext http, int? windowMinutes, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var branchScope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, null, ct);
        if (!branchScope.Allowed) return Results.NotFound();
        var window = Math.Clamp(windowMinutes ?? 60, 5, 1440);
        var since = DateTimeOffset.UtcNow.AddMinutes(-window);
        var records = await db.AttendanceRecords.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.OccurredAt >= since && x.Latitude != null && x.Longitude != null && (branchScope.AllowedBranchIds == null || branchScope.AllowedBranchIds.Contains(x.BranchId)))
            .Select(x => new { x.Latitude, x.Longitude, EventType = x.EventType.ToString(), Status = x.Status.ToString() })
            .Take(10000).ToListAsync(ct);
        var points = records.GroupBy(x => new
        {
            Latitude = Math.Round(x.Latitude!.Value, 2),
            Longitude = Math.Round(x.Longitude!.Value, 2)
        }).Select(group => new
        {
            latitude = group.Key.Latitude,
            longitude = group.Key.Longitude,
            checkInCount = group.Count(x => x.EventType == "CheckIn"),
            breachCount = group.Count(x => x.Status == "Rejected"),
            intensity = Math.Min(1d, group.Count() / 50d)
        }).ToList();
        return Results.Ok(new { windowMinutes = window, items = points });
    }

}
