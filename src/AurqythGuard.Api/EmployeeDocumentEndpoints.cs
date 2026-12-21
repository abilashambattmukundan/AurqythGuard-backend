using AurqythGuard.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;
using AurqythGuard.Domain.Operations;
using AurqythGuard.Infrastructure.Persistence;
using AurqythGuard.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace AurqythGuard.Api;

public static class EmployeeDocumentEndpoints
{
    private const long MaxBytes = 25L * 1024 * 1024;

    public static IEndpointRouteBuilder MapEmployeeDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1");
        api.MapGet("/employees/{employeeId:guid}/documents", ListForEmployee)
            .RequireAuthorization("permission:documents.read");
        api.MapPost("/employees/{employeeId:guid}/documents", UploadForEmployee)
            .RequireAuthorization("permission:documents.manage")
            .DisableAntiforgery();
        api.MapGet("/documents/me", ListMine).RequireAuthorization();
        api.MapGet("/documents/{documentId:guid}", Download)
            .RequireAuthorization();
        return app;
    }

    private static async Task<IResult> ListForEmployee(Guid employeeId, AppDbContext db, ICurrentActor actor,
        HttpContext http, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var employee = await db.Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
            .Select(x => new { x.Id, x.BranchId }).FirstOrDefaultAsync(ct);
        if (employee is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();

        var items = await db.EmployeeDocuments.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == employeeId && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.EmployeeId, x.Name, x.ContentType, x.SizeBytes, x.UploadedBy, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> ListMine(AppDbContext db, ICurrentActor actor, CancellationToken ct)
    {
        if (actor.TenantId is null || actor.EmployeeId is null) return Results.Forbid();
        var items = await db.EmployeeDocuments.AsNoTracking()
            .Where(x => x.TenantId == actor.TenantId && x.EmployeeId == actor.EmployeeId && x.DeletedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.EmployeeId, x.Name, x.ContentType, x.SizeBytes, x.CreatedAt })
            .ToListAsync(ct);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> UploadForEmployee(Guid employeeId, [FromForm(Name = "file")] IFormFile? file, AppDbContext db,
        ICurrentActor actor, HttpContext http, IEmployeeDocumentStorage storage, AuditWriter audit,
        CancellationToken ct)
    {
        if (actor.TenantId is null || actor.UserId is null) return Results.Forbid();
        if (file is null || file.Length <= 0 || file.Length > MaxBytes)
            return Results.BadRequest(new { code = "invalid_document_size", message = "A non-empty document up to 25 MB is required." });

        var employee = await db.Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.TenantId == actor.TenantId)
            .Select(x => new { x.Id, x.BranchId }).FirstOrDefaultAsync(ct);
        if (employee is null) return Results.NotFound();
        var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, employee.BranchId, ct);
        if (!scope.Allowed) return Results.NotFound();

        var name = Path.GetFileName(file.FileName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 240)
            return Results.BadRequest(new { code = "invalid_document_name", message = "The file name must be between 1 and 240 characters." });

        var contentType = (file.ContentType ?? string.Empty).ToLowerInvariant();
        if (!new[] { "application/pdf", "image/png", "image/jpeg" }.Contains(contentType))
            return Results.BadRequest(new { code = "unsupported_document_type", message = "Only PDF, PNG and JPEG documents are supported." });

        await using var input = new MemoryStream(checked((int)file.Length));
        await file.CopyToAsync(input, ct);
        if (input.Length != file.Length)
            return Results.BadRequest(new { code = "invalid_document_size", message = "The uploaded document length could not be verified." });
        input.Position = 0;
        var header = new byte[8];
        var read = await input.ReadAsync(header.AsMemory(0, header.Length), ct);
        if (!HasValidSignature(contentType, header, read))
            return Results.BadRequest(new { code = "invalid_document_signature", message = "The uploaded file content does not match its declared document type." });
        input.Position = 0;

        string? storageKey = null;
        var metadataPersisted = false;
        try
        {
            storageKey = await storage.SaveAsync(input, file.Length, ct);
            var document = new EmployeeDocument(actor.TenantId.Value, employeeId, name, contentType,
                storageKey, file.Length, actor.UserId.Value);
            db.EmployeeDocuments.Add(document);
            await db.SaveChangesAsync(ct);
            metadataPersisted = true;
            await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "employee_document.uploaded",
                "employee_document", document.Id.ToString(), http.TraceIdentifier, ct);
            return Results.Created($"/api/v1/documents/{document.Id}",
                new { document.Id, document.EmployeeId, document.Name, document.ContentType, document.SizeBytes, document.CreatedAt });
        }
        catch
        {
            if (!metadataPersisted && !string.IsNullOrWhiteSpace(storageKey))
            {
                try { await storage.DeleteAsync(storageKey, CancellationToken.None); } catch { /* preserve original failure */ }
            }
            throw;
        }
    }

    private static async Task<IResult> Download(Guid documentId, AppDbContext db, ICurrentActor actor,
        HttpContext http, IEmployeeDocumentStorage storage, AuditWriter audit, CancellationToken ct)
    {
        if (actor.TenantId is null) return Results.Forbid();
        var document = await db.EmployeeDocuments.AsNoTracking()
            .Where(x => x.Id == documentId && x.TenantId == actor.TenantId && x.DeletedAt == null)
            .Select(x => new { x.Id, x.EmployeeId, x.Name, x.ContentType, x.StorageKey })
            .FirstOrDefaultAsync(ct);
        if (document is null) return Results.NotFound();

        if (actor.EmployeeId != document.EmployeeId)
        {
            var branchId = await db.Employees.AsNoTracking()
                .Where(x => x.Id == document.EmployeeId && x.TenantId == actor.TenantId)
                .Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (branchId is null) return Results.NotFound();
            var scope = await BranchAccessResolver.ResolveAsync(db, actor, http, actor.TenantId.Value, branchId, ct);
            if (!scope.Allowed || !http.User.HasClaim("permission", "documents.read"))
                return Results.NotFound();
        }

        var stream = await storage.OpenReadAsync(document.StorageKey, ct);
        if (stream is null) return Results.NotFound();
        await audit.WriteAsync(actor.TenantId.Value, actor.UserId, "employee_document.downloaded",
            "employee_document", document.Id.ToString(), http.TraceIdentifier, ct);
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(stream, document.ContentType, document.Name, enableRangeProcessing: false);
    }

    private static bool HasValidSignature(string contentType, byte[] bytes, int length)
    {
        if (contentType == "application/pdf")
            return length >= 5 && bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46 && bytes[4] == 0x2D;
        if (contentType == "image/png")
            return length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        if (contentType == "image/jpeg")
            return length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        return false;
    }
}
