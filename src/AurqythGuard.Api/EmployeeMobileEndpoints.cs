using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Net.Mail;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using AurqythGuard.Application.Abstractions;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Domain.Notifications;
using AurqythGuard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public sealed record CreateEmployeeWorkspaceRequest(string Title,string? Description,JsonElement? Payload);
public sealed record EmployeeWorkspaceTransitionRequest(string Status);
public sealed record EmployeeRequestCreate(string Category,string Description);
public sealed record EmployeeRequestResolution(bool Approve,string? Note);
public sealed record AssignEmployeeWorkspaceRequest(Guid EmployeeId,string Category,string Title,string? Description,JsonElement? Payload);
public sealed record PublishEmployeeNotificationRequest(Guid EmployeeId,string Title,string Message,string? Category);
public sealed record CreateCustomerVerificationRequest(string CustomerReference,string Email);
public sealed record VerifyCustomerCodeRequest(string Code);
public sealed record DocumentAcknowledgementRequest(bool Acknowledge,string ConsentText);
public sealed record VisitLocationRequest(double Latitude,double Longitude,double AccuracyMeters,DateTimeOffset CapturedAt,string Event);
public sealed record EmployeePrivacyRequest(bool LocationForAttendance,bool LocationForVisits,bool PushNotifications,bool ProductUpdates);
public sealed record PushTokenRequest(string DeviceId,string Platform,string Token);

public static class EmployeeMobileEndpoints
{
    private static readonly HashSet<string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        "route-plans","territory-assignments","campaigns","visit-evidence","support-tickets","notifications",
        "document-signatures","onboarding","privacy-preferences","reimbursement-notes","daily-reports",
        "activity","customer-verifications","customer-discovery"
    };

    public static IEndpointRouteBuilder MapEmployeeMobileEndpoints(this IEndpointRouteBuilder app)
    {
        var group=app.MapGroup("/api/v1").RequireAuthorization();
        group.MapGet("/mobile/{category}",List);
        group.MapPost("/mobile/{category}",Create);
        group.MapPatch("/mobile/{category}/{id:guid}",Transition);
        group.MapGet("/schedules/me",MySchedules);
        group.MapGet("/attendance/exceptions/me",MyAttendanceExceptions);
        group.MapGet("/reimbursements/me",MyReimbursements);
        group.MapGet("/crm/leads/me",MyLeads);
        group.MapPost("/crm/leads/{leadId:guid}/follow-ups/me",CreateMyLeadFollowUp);
        group.MapPost("/visits/me/{visitId:guid}/evidence",UploadVisitEvidence).DisableAntiforgery();
        group.MapPost("/visits/me/{visitId:guid}/location",RecordVisitLocation);
        group.MapPost("/expenses/me/{expenseId:guid}/evidence",UploadExpenseEvidence).DisableAntiforgery();
        group.MapGet("/expenses/me/{expenseId:guid}/evidence/{evidenceId:guid}",DownloadExpenseEvidence);
        group.MapGet("/visits/me/{visitId:guid}/evidence/{evidenceId:guid}",DownloadVisitEvidence);
        group.MapGet("/mobile/admin/{category}",AdminList).RequireAuthorization("permission:request.manage");
        group.MapPost("/mobile/admin",AdminCreate).RequireAuthorization("permission:request.manage");
        group.MapPatch("/mobile/admin/{category}/{id:guid}",AdminTransition).RequireAuthorization("permission:request.manage");
        group.MapPost("/notifications",PublishNotification).RequireAuthorization("permission:employee.manage");
        group.MapGet("/requests/me",MyRequests);
        group.MapPost("/requests/me",CreateRequest);
        group.MapGet("/requests",ListTenantRequests).RequireAuthorization("permission:request.manage");
        group.MapPost("/requests/{requestId:guid}/resolve",ResolveEmployeeRequest).RequireAuthorization("permission:request.manage");
        group.MapPost("/customer-verifications/challenges",CreateCustomerVerification).RequireRateLimiting("auth");
        group.MapPost("/customer-verifications/{id:guid}/verify",VerifyCustomer).RequireRateLimiting("auth");
        group.MapPost("/documents/me/{documentId:guid}/acknowledge",AcknowledgeDocument);
        group.MapGet("/privacy/me",GetPrivacy);
        group.MapPut("/privacy/me",SetPrivacy);
        group.MapPost("/devices/push-token",RegisterPushToken);
        group.MapGet("/devices/push-token/me",ListPushTokens);
        group.MapDelete("/devices/push-token/me/{deviceId}",RevokePushToken);
        return app;
    }

    private static bool Scope(ICurrentActor actor,out Guid tenantId,out Guid employeeId)
    {
        tenantId=actor.TenantId??Guid.Empty; employeeId=actor.EmployeeId??Guid.Empty;
        return tenantId!=Guid.Empty&&employeeId!=Guid.Empty;
    }

    private static async Task<IResult> List(string category,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(!Categories.Contains(category))return Results.NotFound();
        var key=category.ToLowerInvariant();
        var items=await db.EmployeeWorkspaceItems.AsNoTracking()
            .Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category==key)
            .OrderByDescending(x=>x.CreatedAt).Take(300)
            .Select(x=>new{x.Id,x.Category,x.Title,x.Description,x.PayloadJson,x.Status,x.CreatedAt,x.UpdatedAt,x.CompletedAt})
            .ToListAsync(ct);
        return Results.Ok(new{items=items.Select(x=>new{id=x.Id,category=x.Category,title=x.Title,description=x.Description,
            payload=SafePayload(x.Category,x.PayloadJson),status=x.Status,createdAt=x.CreatedAt,updatedAt=x.UpdatedAt,completedAt=x.CompletedAt})});
    }

    private static async Task<IResult> Create(string category,CreateEmployeeWorkspaceRequest request,AppDbContext db,
        ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(!Categories.Contains(category))return Results.NotFound();
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Trim().Length>180||(request.Description??"").Length>4000)return Results.BadRequest(new{code="invalid_workspace_content",message="Title is required (maximum 180 characters) and description must not exceed 4000 characters."});
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==tenantId&&x.Status==AurqythGuard.Domain.Employees.EmploymentStatus.Active,ct);
        if(employee is null)return Results.Forbid();
        var payload=request.Payload is null? "{}":request.Payload.Value.GetRawText();
        if(payload.Length>16000)return Results.BadRequest(new{code="payload_too_large",message="Payload exceeds 16 KB."});
        try{using var _=JsonDocument.Parse(payload);}catch(JsonException){return Results.BadRequest(new{code="invalid_payload",message="Payload must be valid JSON."});}
        if(new[]{"notifications","customer-verifications","visit-evidence","privacy-preferences","document-signatures"}.Contains(category,StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest(new{code="dedicated_workflow_required",message="This category must use its dedicated secure API workflow."});
        var item=new EmployeeWorkspaceItem(tenantId,employeeId,employee.BranchId,category,request.Title,request.Description??"",payload);
        db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/mobile/{category}/{item.Id}",new{id=item.Id,category=item.Category,title=item.Title,status=item.Status,createdAt=item.CreatedAt});
    }

    private static async Task<IResult> Transition(string category,Guid id,EmployeeWorkspaceTransitionRequest request,
        AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(!Categories.Contains(category))return Results.NotFound();
        var item=await db.EmployeeWorkspaceItems.FirstOrDefaultAsync(x=>x.Id==id&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category==category.ToLowerInvariant(),ct);
        if(item is null)return Results.NotFound();
        if(category.Equals("support-tickets",StringComparison.OrdinalIgnoreCase)&&request.Status!="Cancelled")return Results.Forbid();
        if(category.Equals("notifications",StringComparison.OrdinalIgnoreCase)&&request.Status!="Acknowledged")return Results.Forbid();
        if(new[]{"customer-verifications","visit-evidence","privacy-preferences","document-signatures"}.Contains(category,StringComparer.OrdinalIgnoreCase))return Results.Forbid();
        try{item.Transition(request.Status);await db.SaveChangesAsync(ct);}
        catch(InvalidOperationException){return Results.Conflict(new{code="invalid_transition",message="The requested status transition is not allowed."});}
        return Results.Ok(new{id=item.Id,status=item.Status,updatedAt=item.UpdatedAt});
    }




    private static async Task<IResult> AcknowledgeDocument(Guid documentId,DocumentAcknowledgementRequest request,AppDbContext db,
        ICurrentActor actor,AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(!request.Acknowledge||string.IsNullOrWhiteSpace(request.ConsentText)||request.ConsentText.Trim().Length>1000)
            return Results.BadRequest(new{code="explicit_consent_required",message="Explicit acknowledgement and consent text are required."});
        var document=await db.EmployeeDocuments.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==documentId&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.DeletedAt==null,ct);
        if(document is null)return Results.NotFound();
        var stream=await storage.OpenReadAsync(document.StorageKey,ct);
        if(stream is null)return Results.NotFound();
        await using var ownedStream=stream;
        var hash=await SHA256.HashDataAsync(ownedStream,ct);
        var digest=Convert.ToHexString(hash);
        var payload=JsonSerializer.Serialize(new{documentId=document.Id,documentName=document.Name,sha256=digest,
            acknowledgedAt=DateTimeOffset.UtcNow,employeeId,consentText=request.ConsentText.Trim()});
        var signatureTitle="Document acknowledgement: "+document.Name;
        if(signatureTitle.Length>180)signatureTitle=signatureTitle[..180];
        var item=new EmployeeWorkspaceItem(tenantId,employeeId,null,"document-signatures",signatureTitle,
            "Employee acknowledged the current document version.",payload);
        db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/mobile/document-signatures/{item.Id}",new{id=item.Id,documentId,sha256=digest,status=item.Status,acknowledgedAt=item.CreatedAt});
    }

    private static async Task<IResult> CreateCustomerVerification(CreateCustomerVerificationRequest request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(string.IsNullOrWhiteSpace(request.CustomerReference)||request.CustomerReference.Trim().Length>120||
           !MailAddress.TryCreate(request.Email,out var address))return Results.BadRequest(new{code="invalid_customer_contact",message="A customer reference and valid email address are required."});
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==tenantId&&x.Status==AurqythGuard.Domain.Employees.EmploymentStatus.Active,ct);
        if(employee is null)return Results.Forbid();
        var code=RandomNumberGenerator.GetInt32(0,1_000_000).ToString("D6");
        var expires=DateTimeOffset.UtcNow.AddMinutes(5);
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
        var payload=JsonSerializer.Serialize(new{customerReference=request.CustomerReference.Trim(),email=address.Address,codeHash=hash,expiresAt=expires,attempts=0,verifiedAt=(DateTimeOffset?)null});
        var challenge=new EmployeeWorkspaceItem(tenantId,employeeId,employee.BranchId,"customer-verifications","Customer contact verification",request.CustomerReference.Trim(),payload);
        db.EmployeeWorkspaceItems.Add(challenge);
        db.NotificationOutbox.Add(new NotificationOutbox(tenantId,null,"email","customer-verification-otp",
            JsonSerializer.Serialize(new{to=address.Address,code,expiresAt=expires,customerReference=request.CustomerReference.Trim()})));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/customer-verifications/{challenge.Id}",new{id=challenge.Id,expiresAt=expires,deliveryQueued=true});
    }

    private static async Task<IResult> VerifyCustomer(Guid id,VerifyCustomerCodeRequest request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var challenge=await db.EmployeeWorkspaceItems.FirstOrDefaultAsync(x=>x.Id==id&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category=="customer-verifications",ct);
        if(challenge is null)return Results.NotFound();
        if(challenge.Status!="Submitted")return Results.Conflict(new{code="challenge_used",message="This verification challenge is no longer active."});
        using var payload=JsonDocument.Parse(challenge.PayloadJson);
        var root=payload.RootElement;
        var expiry=root.GetProperty("expiresAt").GetDateTimeOffset();
        var attempts=root.GetProperty("attempts").GetInt32();
        if(DateTimeOffset.UtcNow>expiry)return Results.Conflict(new{code="challenge_expired",message="The verification code has expired."});
        if(attempts>=5)return Results.Conflict(new{code="attempt_limit",message="The maximum verification attempts have been reached."});
        if(string.IsNullOrWhiteSpace(request.Code)||request.Code.Length!=6||request.Code.Any(ch=>!char.IsDigit(ch)))return Results.BadRequest(new{code="invalid_code_format",message="Enter the six-digit verification code."});
        var expected=Convert.FromHexString(root.GetProperty("codeHash").GetString()??"");
        var supplied=SHA256.HashData(Encoding.UTF8.GetBytes(request.Code??""));
        if(!CryptographicOperations.FixedTimeEquals(expected,supplied)){
            var updated=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(challenge.PayloadJson)!;
            updated["attempts"]=JsonSerializer.SerializeToElement(attempts+1);
            challenge.UpdatePayload(JsonSerializer.Serialize(updated));await db.SaveChangesAsync(ct);
            return Results.BadRequest(new{code="invalid_code",message="The verification code is incorrect."});
        }
        var verified=JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(challenge.PayloadJson)!;
        verified["verifiedAt"]=JsonSerializer.SerializeToElement(DateTimeOffset.UtcNow);
        challenge.UpdatePayload(JsonSerializer.Serialize(verified));challenge.Transition("Acknowledged");await db.SaveChangesAsync(ct);
        return Results.Ok(new{id=challenge.Id,status="Verified",verifiedAt=DateTimeOffset.UtcNow});
    }

    private static async Task<IResult> UploadVisitEvidence(Guid visitId,IFormFile file,[FromForm] string? caption,AppDbContext db,
        ICurrentActor actor,AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId)||actor.UserId is not Guid userId)return Results.Forbid();
        if(file is null||file.Length<=0||file.Length>15*1024*1024||Path.GetFileName(file.FileName).Length>240||(caption?.Trim().Length??0)>180)return Results.BadRequest(new{code="invalid_file",message="Evidence must be between 1 byte and 15 MB and caption must not exceed 180 characters."});
        var visit=await db.Visits.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==visitId&&x.TenantId==tenantId&&x.EmployeeId==employeeId,ct);
        if(visit is null)return Results.NotFound();
        var signatures=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase){
            ["application/pdf"]=new byte[]{0x25,0x50,0x44,0x46},
            ["image/png"]=new byte[]{0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a},
            ["image/jpeg"]=new byte[]{0xff,0xd8,0xff}
        };
        if(!signatures.TryGetValue(file.ContentType,out var signature))return Results.BadRequest(new{code="unsupported_file",message="Only PDF, PNG and JPEG evidence is accepted."});
        await using var buffer=new MemoryStream();await file.CopyToAsync(buffer,ct);var bytes=buffer.ToArray();
        if(bytes.Length<signature.Length||!bytes.AsSpan(0,signature.Length).SequenceEqual(signature))return Results.BadRequest(new{code="invalid_signature",message="File content does not match its declared type."});
        buffer.Position=0;var key=await storage.SaveAsync(buffer,bytes.Length,ct);
        try{
            var document=new EmployeeDocument(tenantId,employeeId,Path.GetFileName(file.FileName),file.ContentType,key,bytes.Length,userId);
            db.EmployeeDocuments.Add(document);
            var payload=JsonSerializer.Serialize(new{documentId=document.Id,visitId,fileName=document.Name,contentType=document.ContentType,sizeBytes=document.SizeBytes});
            var title=string.IsNullOrWhiteSpace(caption)?document.Name:caption.Trim();
            var item=new EmployeeWorkspaceItem(tenantId,employeeId,null,"visit-evidence",title, "Evidence uploaded for visit "+visitId,payload);
            db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/visits/me/{visitId}/evidence/{item.Id}",new{id=item.Id,visitId,fileName=document.Name,contentType=document.ContentType,sizeBytes=document.SizeBytes,createdAt=item.CreatedAt});
        }catch{await storage.DeleteAsync(key,ct);throw;}
    }



    private static async Task<IResult> RecordVisitLocation(Guid visitId,VisitLocationRequest request,AppDbContext db,
        ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(request.Latitude is <-90 or >90||request.Longitude is <-180 or >180||request.AccuracyMeters is <0 or >1000)
            return Results.BadRequest(new{code="invalid_location",message="Valid coordinates and accuracy up to 1000 metres are required."});
        if(request.CapturedAt>DateTimeOffset.UtcNow.AddMinutes(5)||request.CapturedAt<DateTimeOffset.UtcNow.AddHours(-1))
            return Results.BadRequest(new{code="invalid_timestamp",message="Visit location timestamp is outside the accepted window."});
        if(request.Event is not ("start" or "complete"))return Results.BadRequest(new{code="invalid_event",message="Event must be start or complete."});
        var visit=await db.Visits.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==visitId&&x.TenantId==tenantId&&x.EmployeeId==employeeId,ct);
        if(visit is null)return Results.NotFound();
        if(request.Event=="start"&&visit.State!=VisitState.Started||request.Event=="complete"&&visit.State!=VisitState.Completed)
            return Results.Conflict(new{code="visit_state_mismatch",message="Visit location must be recorded after the matching visit transition."});
        var payload=JsonSerializer.Serialize(new{visitId,eventType=request.Event,latitude=request.Latitude,longitude=request.Longitude,
            accuracyMeters=request.AccuracyMeters,capturedAt=request.CapturedAt});
        var item=new EmployeeWorkspaceItem(tenantId,employeeId,null,"activity","Visit "+request.Event+" location",
            "Location captured during an explicit visit action.",payload);
        db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/mobile/activity/{item.Id}",new{id=item.Id,visitId,request.Event,request.CapturedAt});
    }

    private static async Task<IResult> UploadExpenseEvidence(Guid expenseId,IFormFile file,AppDbContext db,ICurrentActor actor,
        AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId)||actor.UserId is not Guid userId)return Results.Forbid();
        if(file is null||file.Length<=0||file.Length>15*1024*1024||Path.GetFileName(file.FileName).Length>240)return Results.BadRequest(new{code="invalid_file",message="Receipt must be between 1 byte and 15 MB with a filename up to 240 characters."});
        var claim=await db.ExpenseClaims.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==expenseId&&x.TenantId==tenantId&&x.EmployeeId==employeeId,ct);
        if(claim is null)return Results.NotFound();
        var signatures=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase){
            ["application/pdf"]=new byte[]{0x25,0x50,0x44,0x46},["image/png"]=new byte[]{0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a},["image/jpeg"]=new byte[]{0xff,0xd8,0xff}
        };
        if(!signatures.TryGetValue(file.ContentType,out var signature))return Results.BadRequest(new{code="unsupported_file",message="Only PDF, PNG and JPEG receipts are accepted."});
        await using var buffer=new MemoryStream();await file.CopyToAsync(buffer,ct);var bytes=buffer.ToArray();
        if(bytes.Length<signature.Length||!bytes.AsSpan(0,signature.Length).SequenceEqual(signature))return Results.BadRequest(new{code="invalid_signature",message="Receipt content does not match its declared type."});
        buffer.Position=0;var key=await storage.SaveAsync(buffer,bytes.Length,ct);
        try{
            var document=new EmployeeDocument(tenantId,employeeId,Path.GetFileName(file.FileName),file.ContentType,key,bytes.Length,userId);
            db.EmployeeDocuments.Add(document);
            var payload=JsonSerializer.Serialize(new{documentId=document.Id,expenseId,fileName=document.Name,contentType=document.ContentType,sizeBytes=document.SizeBytes});
            var item=new EmployeeWorkspaceItem(tenantId,employeeId,null,"reimbursement-notes",document.Name,"Receipt for expense claim "+expenseId,payload);
            db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/expenses/me/{expenseId}/evidence/{item.Id}",new{id=item.Id,expenseId,fileName=document.Name,sizeBytes=document.SizeBytes});
        }catch{await storage.DeleteAsync(key,ct);throw;}
    }

    private static async Task<IResult> DownloadExpenseEvidence(Guid expenseId,Guid evidenceId,AppDbContext db,ICurrentActor actor,
        AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(!await db.ExpenseClaims.AnyAsync(x=>x.Id==expenseId&&x.TenantId==tenantId&&x.EmployeeId==employeeId,ct))return Results.NotFound();
        var item=await db.EmployeeWorkspaceItems.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==evidenceId&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category=="reimbursement-notes",ct);
        if(item is null)return Results.NotFound();
        using var payload=JsonDocument.Parse(item.PayloadJson);
        if(!payload.RootElement.TryGetProperty("expenseId",out var linked)||linked.GetGuid()!=expenseId||!payload.RootElement.TryGetProperty("documentId",out var docId))return Results.NotFound();
        var document=await db.EmployeeDocuments.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==docId.GetGuid()&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.DeletedAt==null,ct);
        if(document is null)return Results.NotFound();
        var stream=await storage.OpenReadAsync(document.StorageKey,ct);
        return stream is null?Results.NotFound():Results.File(stream,document.ContentType,document.Name);
    }

    private static async Task<IResult> DownloadVisitEvidence(Guid visitId,Guid evidenceId,AppDbContext db,
        ICurrentActor actor,AurqythGuard.Infrastructure.Storage.IEmployeeDocumentStorage storage,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        // Verify the parent visit independently. An employee-owned evidence row
        // must never be sufficient to authorize a download for an unrelated visit.
        var visitExists=await db.Visits.AsNoTracking().AnyAsync(
            x=>x.Id==visitId&&x.TenantId==tenantId&&x.EmployeeId==employeeId,ct);
        if(!visitExists)return Results.NotFound();
        var item=await db.EmployeeWorkspaceItems.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==evidenceId&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category=="visit-evidence",ct);
        if(item is null)return Results.NotFound();
        using var payload=JsonDocument.Parse(item.PayloadJson);
        if(!payload.RootElement.TryGetProperty("visitId",out var linkedVisit)||linkedVisit.GetGuid()!=visitId||
           !payload.RootElement.TryGetProperty("documentId",out var docId))return Results.NotFound();
        var document=await db.EmployeeDocuments.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==docId.GetGuid()&&x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.DeletedAt==null,ct);
        if(document is null)return Results.NotFound();
        var stream=await storage.OpenReadAsync(document.StorageKey,ct);
        return stream is null?Results.NotFound():Results.File(stream,document.ContentType,document.Name);
    }



    private static async Task<IResult> RegisterPushToken(PushTokenRequest request,AppDbContext db,ICurrentActor actor,
        IDataProtectionProvider protection,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var deviceId=(request.DeviceId??"").Trim();
        var platform=(request.Platform??"").Trim().ToLowerInvariant();
        var token=(request.Token??"").Trim();
        if(deviceId.Length is <3 or >128||platform is not ("android" or "ios")||token.Length is <20 or >4096)
            return Results.BadRequest(new{code="invalid_push_registration",message="Device, platform and push token are invalid."});
        var protectedToken=protection.CreateProtector("AurqythGuard.EmployeePushToken.v1").Protect(token);
        var registration=await db.EmployeePushRegistrations.FirstOrDefaultAsync(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.DeviceId==deviceId,ct);
        if(registration is null){registration=new EmployeePushRegistration(tenantId,employeeId,deviceId,platform,protectedToken);db.EmployeePushRegistrations.Add(registration);}
        else{
            if(!string.Equals(registration.Platform,platform,StringComparison.Ordinal))return Results.Conflict(new{code="device_platform_mismatch",message="This device identifier is already registered for another platform."});
            registration.Register(protectedToken);
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new{id=registration.Id,deviceId=registration.DeviceId,platform=registration.Platform,lastRegisteredAt=registration.LastRegisteredAt});
    }

    private static async Task<IResult> ListPushTokens(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var items=await db.EmployeePushRegistrations.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.RevokedAt==null)
            .OrderByDescending(x=>x.LastRegisteredAt).Select(x=>new{id=x.Id,deviceId=x.DeviceId,platform=x.Platform,lastRegisteredAt=x.LastRegisteredAt}).ToListAsync(ct);
        return Results.Ok(new{items});
    }

    private static async Task<IResult> RevokePushToken(string deviceId,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var item=await db.EmployeePushRegistrations.FirstOrDefaultAsync(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.DeviceId==deviceId,ct);
        if(item is null)return Results.NotFound();
        item.Revoke();await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MyAttendanceExceptions(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var items=await db.AttendanceRecords.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&
            (x.Status==AurqythGuard.Domain.Attendance.AttendanceStatus.PendingReview||x.Status==AurqythGuard.Domain.Attendance.AttendanceStatus.Rejected))
            .OrderByDescending(x=>x.OccurredAt).Take(200)
            .Select(x=>new{id=x.Id,eventType=x.EventType.ToString(),occurredAt=x.OccurredAt,source=x.Source.ToString(),status=x.Status.ToString(),reason=x.ReviewReason}).ToListAsync(ct);
        return Results.Ok(new{items});
    }

    private static async Task<IResult> MySchedules(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var schedules=await db.WorkSchedules.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId)
            .OrderBy(x=>x.DayOfWeek).Select(x=>new{dayOfWeek=x.DayOfWeek,startTime=x.StartTime,endTime=x.EndTime,
                timeZoneId=x.TimeZoneId,crossesMidnight=x.CrossesMidnight}).ToListAsync(ct);
        var exceptions=await db.ScheduleExceptions.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId)
            .OrderByDescending(x=>x.Date).Take(180).Select(x=>new{x.Id,x.Date,type=x.Type.ToString(),x.Reason,x.StartTime,x.EndTime}).ToListAsync(ct);
        return Results.Ok(new{schedules,exceptions});
    }

    private static async Task<IResult> MyReimbursements(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var items=await db.ExpenseClaims.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.State==WorkflowState.Approved)
            .OrderByDescending(x=>x.ReviewedAt).Select(x=>new{id=x.Id,x.Amount,x.Currency,x.Description,status=x.State.ToString(),approvedAt=x.ReviewedAt,note=x.ReviewNote}).ToListAsync(ct);
        return Results.Ok(new{items});
    }

    private static async Task<IResult> MyLeads(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var items=await db.Leads.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.AssignedEmployeeId==employeeId)
            .OrderByDescending(x=>x.CreatedAt).Take(300).Select(x=>new{id=x.Id,x.CompanyName,x.ContactName,x.Email,x.Phone,x.Source,x.Notes,status=x.Status.ToString(),x.BranchId,x.CreatedAt}).ToListAsync(ct);
        return Results.Ok(new{items});
    }

    private static async Task<IResult> CreateMyLeadFollowUp(Guid leadId,CreateEmployeeWorkspaceRequest request,
        AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var lead=await db.Leads.FirstOrDefaultAsync(x=>x.Id==leadId&&x.TenantId==tenantId&&x.AssignedEmployeeId==employeeId,ct);
        if(lead is null)return Results.NotFound();
        var scheduled=DateTimeOffset.UtcNow.AddDays(1);
        if(request.Payload is JsonElement payload&&payload.ValueKind==JsonValueKind.Object&&payload.TryGetProperty("scheduledAt",out var date)&&date.TryGetDateTimeOffset(out var parsed))scheduled=parsed;
        try{var followUp=new AurqythGuard.Domain.Crm.LeadFollowUp(tenantId,leadId,employeeId,scheduled,request.Description??request.Title);db.LeadFollowUps.Add(followUp);await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/crm/leads/{leadId}/follow-ups/{followUp.Id}",new{id=followUp.Id,scheduledAt=followUp.ScheduledAt,notes=followUp.Notes});}
        catch(ArgumentException ex){return Results.BadRequest(new{code="validation",message=ex.Message});}
    }



    private static async Task<IResult> AdminList(string category,Guid? employeeId,AppDbContext db,ICurrentActor actor,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId)return Results.Forbid();
        if(!Categories.Contains(category))return Results.NotFound();
        var branchScope=await BranchAccessResolver.ResolveAsync(db,actor,http,tenantId,null,ct);
        if(!branchScope.Allowed)return Results.NotFound();
        var query=db.EmployeeWorkspaceItems.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.Category==category.ToLowerInvariant());
        if(branchScope.AllowedBranchIds is not null)query=query.Where(x=>x.BranchId!=null&&branchScope.AllowedBranchIds.Contains(x.BranchId.Value));
        if(employeeId is not null)query=query.Where(x=>x.EmployeeId==employeeId.Value);
        var rows=await query.OrderByDescending(x=>x.CreatedAt).Take(500).ToListAsync(ct);
        return Results.Ok(new{items=rows.Select(x=>new{id=x.Id,x.EmployeeId,x.BranchId,x.Category,x.Title,x.Description,payload=SafePayload(x.Category,x.PayloadJson),x.Status,x.CreatedAt})});
    }

    private static async Task<IResult> AdminCreate(AssignEmployeeWorkspaceRequest request,AppDbContext db,ICurrentActor actor,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId)return Results.Forbid();
        if(!Categories.Contains(request.Category)||new[]{"notifications","customer-verifications","visit-evidence","privacy-preferences"}.Contains(request.Category,StringComparer.OrdinalIgnoreCase))
            return Results.BadRequest(new{code="invalid_category",message="Unsupported assignment category."});
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==request.EmployeeId&&x.TenantId==tenantId&&x.Status==AurqythGuard.Domain.Employees.EmploymentStatus.Active,ct);
        if(employee is null)return Results.NotFound();
        if(!(await BranchAccessResolver.ResolveAsync(db,actor,http,tenantId,employee.BranchId,ct)).Allowed)return Results.NotFound();
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Trim().Length>180||(request.Description??"").Length>4000)return Results.BadRequest(new{code="invalid_workspace_content",message="Title or description exceeds its permitted size."});
        var payload=request.Payload?.GetRawText()??"{}";
        if(payload.Length>16000)return Results.BadRequest(new{code="payload_too_large",message="Payload exceeds 16 KB."});
        try{using var _=JsonDocument.Parse(payload);}catch(JsonException){return Results.BadRequest(new{code="invalid_payload",message="Payload must be valid JSON."});}
        try{
            var item=new EmployeeWorkspaceItem(tenantId,employee.Id,employee.BranchId,request.Category,request.Title,request.Description??"",payload);
            item.Assign();
            db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/mobile/admin/{item.Category}/{item.Id}",new{id=item.Id,employeeId=item.EmployeeId,category=item.Category,status=item.Status});
        }catch(ArgumentException ex){return Results.BadRequest(new{code="validation",message=ex.Message});}
    }


    private static async Task<IResult> AdminTransition(string category,Guid id,EmployeeWorkspaceTransitionRequest request,
        AppDbContext db,ICurrentActor actor,HttpContext http,CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId)return Results.Forbid();
        if(!Categories.Contains(category))return Results.NotFound();
        var item=await db.EmployeeWorkspaceItems.FirstOrDefaultAsync(x=>x.Id==id&&x.TenantId==tenantId&&x.Category==category.ToLowerInvariant(),ct);
        if(item is null)return Results.NotFound();
        if(!(await BranchAccessResolver.ResolveAsync(db,actor,http,tenantId,item.BranchId,ct)).Allowed)return Results.NotFound();
        if(new[]{"customer-verifications","visit-evidence","privacy-preferences","document-signatures"}.Contains(category,StringComparer.OrdinalIgnoreCase))return Results.Forbid();
        try{item.Transition(request.Status);await db.SaveChangesAsync(ct);}
        catch(InvalidOperationException){return Results.Conflict(new{code="invalid_transition",message="The requested workflow transition is not allowed."});}
        return Results.Ok(new{id=item.Id,status=item.Status,updatedAt=item.UpdatedAt});
    }

    private static async Task<IResult> PublishNotification(PublishEmployeeNotificationRequest request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId)return Results.Forbid();
        if(string.IsNullOrWhiteSpace(request.Title)||request.Title.Trim().Length>180||string.IsNullOrWhiteSpace(request.Message)||request.Message.Length>4000)
            return Results.BadRequest(new{code="invalid_notification",message="Title and message are required; message limit is 4000 characters."});
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==request.EmployeeId&&x.TenantId==tenantId&&x.Status==AurqythGuard.Domain.Employees.EmploymentStatus.Active,ct);
        if(employee is null)return Results.NotFound();
        var payload=JsonSerializer.Serialize(new{message=request.Message,category=request.Category??"general"});
        var item=new EmployeeWorkspaceItem(tenantId,employee.Id,employee.BranchId,"notifications",request.Title,request.Message,payload);
        db.EmployeeWorkspaceItems.Add(item);
        var user=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.TenantId==tenantId&&x.EmployeeId==employee.Id&&x.IsActive,ct);
        var preferenceJson=await db.EmployeeWorkspaceItems.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employee.Id&&x.Category=="privacy-preferences")
            .OrderByDescending(x=>x.CreatedAt).Select(x=>x.PayloadJson).FirstOrDefaultAsync(ct);
        var pushEnabled=true;
        if(!string.IsNullOrWhiteSpace(preferenceJson)){
            try{using var preferences=JsonDocument.Parse(preferenceJson);if(preferences.RootElement.TryGetProperty("pushNotifications",out var enabled))pushEnabled=enabled.GetBoolean();}
            catch(JsonException){pushEnabled=false;}
        }
        if(user is not null&&pushEnabled)db.NotificationOutbox.Add(new NotificationOutbox(tenantId,user.Id,"webhook","employee-notification",JsonSerializer.Serialize(new{userId=user.Id,employeeId=employee.Id,title=request.Title,message=request.Message,category=request.Category??"general",notificationId=item.Id})));
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/mobile/notifications/{item.Id}",new{id=item.Id,employeeId=employee.Id,title=item.Title,status=item.Status});
    }


    private static async Task<IResult> ListTenantRequests(AppDbContext db,ICurrentActor actor,int page=1,int pageSize=50,CancellationToken ct=default)
    {
        if(actor.TenantId is not Guid tenantId)return Results.Forbid();
        page=Math.Max(1,page);pageSize=Math.Clamp(pageSize,1,100);
        var query=db.EmployeeRequests.AsNoTracking().Where(x=>x.TenantId==tenantId);
        var total=await query.CountAsync(ct);
        var items=await query.OrderByDescending(x=>x.CreatedAt).Skip((page-1)*pageSize).Take(pageSize)
            .Select(x=>new{id=x.Id,x.EmployeeId,x.Category,x.Description,status=x.State.ToString(),x.CreatedAt,x.ResolvedBy,x.ResolutionNote}).ToListAsync(ct);
        return Results.Ok(new{items,total,page,pageSize});
    }

    private static async Task<IResult> ResolveEmployeeRequest(Guid requestId,EmployeeRequestResolution request,AppDbContext db,
        ICurrentActor actor,CancellationToken ct)
    {
        if(actor.TenantId is not Guid tenantId||actor.UserId is not Guid userId)return Results.Forbid();
        var item=await db.EmployeeRequests.FirstOrDefaultAsync(x=>x.Id==requestId&&x.TenantId==tenantId,ct);
        if(item is null)return Results.NotFound();
        if((request.Note??"").Length>1000)return Results.BadRequest(new{code="note_too_long",message="Resolution note must not exceed 1000 characters."});
        try{item.Resolve(userId,request.Approve,request.Note);await db.SaveChangesAsync(ct);}
        catch(InvalidOperationException){return Results.Conflict(new{code="already_resolved",message="This request is no longer awaiting review."});}
        return Results.Ok(new{id=item.Id,status=item.State.ToString(),item.ResolvedBy,item.ResolutionNote});
    }

    private static async Task<IResult> MyRequests(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var items=await db.EmployeeRequests.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId)
            .OrderByDescending(x=>x.CreatedAt).Take(250)
            .Select(x=>new{id=x.Id,category=x.Category,description=x.Description,status=x.State.ToString(),x.CreatedAt,x.ResolutionNote}).ToListAsync(ct);
        return Results.Ok(new{items});
    }

    private static async Task<IResult> CreateRequest(EmployeeRequestCreate request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        if(string.IsNullOrWhiteSpace(request.Category)||request.Category.Trim().Length>80||
           string.IsNullOrWhiteSpace(request.Description)||request.Description.Trim().Length>2000)
            return Results.BadRequest(new{code="invalid_request",message="A category and description are required."});
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==tenantId&&x.Status==AurqythGuard.Domain.Employees.EmploymentStatus.Active,ct);
        if(employee is null)return Results.Forbid();
        var item=new EmployeeRequest(tenantId,employeeId,request.Category,request.Description);
        db.EmployeeRequests.Add(item);await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/requests/me/{item.Id}",new{id=item.Id,category=item.Category,description=item.Description,status=item.State.ToString(),item.CreatedAt});
    }

    private static async Task<IResult> GetPrivacy(AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var item=await db.EmployeeWorkspaceItems.AsNoTracking().Where(x=>x.TenantId==tenantId&&x.EmployeeId==employeeId&&x.Category=="privacy-preferences")
            .OrderByDescending(x=>x.CreatedAt).FirstOrDefaultAsync(ct);
        return Results.Ok(item is null?new{locationForAttendance=true,locationForVisits=true,pushNotifications=true,productUpdates=false}:
            ParsePayload(item.PayloadJson));
    }

    private static async Task<IResult> SetPrivacy(EmployeePrivacyRequest request,AppDbContext db,ICurrentActor actor,CancellationToken ct)
    {
        if(!Scope(actor,out var tenantId,out var employeeId))return Results.Forbid();
        var employee=await db.Employees.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==employeeId&&x.TenantId==tenantId,ct);
        if(employee is null)return Results.Forbid();
        var json=JsonSerializer.Serialize(new{locationForAttendance=request.LocationForAttendance,locationForVisits=request.LocationForVisits,
            pushNotifications=request.PushNotifications,productUpdates=request.ProductUpdates});
        var item=new EmployeeWorkspaceItem(tenantId,employeeId,employee.BranchId,"privacy-preferences","Employee privacy preferences","Updated by employee",json);
        db.EmployeeWorkspaceItems.Add(item);await db.SaveChangesAsync(ct);
        return Results.Ok(new{locationForAttendance=request.LocationForAttendance,locationForVisits=request.LocationForVisits,
            pushNotifications=request.PushNotifications,productUpdates=request.ProductUpdates,updatedAt=item.CreatedAt});
    }

    private static object SafePayload(string category,string json)
    {
        try{
            using var document=JsonDocument.Parse(json);
            if(category=="customer-verifications"){
                var root=document.RootElement;
                return new{
                    customerReference=root.TryGetProperty("customerReference",out var reference)?reference.GetString():null,
                    email=root.TryGetProperty("email",out var email)?email.GetString():null,
                    expiresAt=root.TryGetProperty("expiresAt",out var expiry)?expiry.GetDateTimeOffset():DateTimeOffset.MinValue,
                    attempts=root.TryGetProperty("attempts",out var count)?count.GetInt32():0,
                    verifiedAt=root.TryGetProperty("verifiedAt",out var verified)&&verified.ValueKind!=JsonValueKind.Null?verified.GetDateTimeOffset():(DateTimeOffset?)null
                };
            }
            return document.RootElement.Clone();
        }catch{return new{ };}
    }

    private static object ParsePayload(string json)
    {try{return JsonSerializer.Deserialize<JsonElement>(json);}catch{return new{ };}}

    // Minimal valid PDF 1.4 output; all values are server-derived from the authenticated employee's published payroll.
    private static byte[] CreatePdf(IReadOnlyList<string> lines)
    {
        static string Escape(string s)=>s.Replace("\\","\\\\").Replace("(","\\(").Replace(")","\\)");
        var stream=new StringBuilder("BT /F1 12 Tf 50 790 Td 16 TL ");
        foreach(var line in lines)stream.Append('(').Append(Escape(line)).Append(") Tj T* ");
        stream.Append("ET");
        var objects=new[]{ "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(stream.ToString())} >>\nstream\n{stream}\nendstream" };
        var output=new StringBuilder("%PDF-1.4\n");var offsets=new List<int>{0};
        for(var i=0;i<objects.Length;i++){offsets.Add(Encoding.ASCII.GetByteCount(output.ToString()));output.Append($"{i+1} 0 obj\n{objects[i]}\nendobj\n");}
        var xref=Encoding.ASCII.GetByteCount(output.ToString());output.Append($"xref\n0 {objects.Length+1}\n0000000000 65535 f \n");
        foreach(var offset in offsets.Skip(1))output.Append($"{offset:D10} 00000 n \n");
        output.Append($"trailer\n<< /Size {objects.Length+1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(output.ToString());
    }
}
