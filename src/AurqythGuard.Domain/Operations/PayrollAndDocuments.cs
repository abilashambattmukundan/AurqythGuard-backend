using AurqythGuard.Domain.Common;

namespace AurqythGuard.Domain.Operations;

public sealed class PayrollRecord : Entity
{
    private PayrollRecord() { }
    public PayrollRecord(Guid tenantId, Guid employeeId, int year, int month, decimal gross, decimal deductions, string currency, string reference)
    {
        if(year<2000 || year>2200 || month<1 || month>12 || gross<0 || deductions<0 || deductions>gross) throw new ArgumentOutOfRangeException(nameof(gross));
        TenantId=tenantId; EmployeeId=employeeId; Year=year; Month=month; GrossAmount=gross; DeductionAmount=deductions; NetAmount=gross-deductions;
        Currency=currency.Trim().ToUpperInvariant(); Reference=reference.Trim(); State="Draft";
    }
    public Guid TenantId {get;private set;} public Guid EmployeeId {get;private set;}
    public int Year {get;private set;} public int Month {get;private set;}
    public decimal GrossAmount {get;private set;} public decimal DeductionAmount {get;private set;} public decimal NetAmount {get;private set;}
    public string Currency {get;private set;}="INR"; public string Reference {get;private set;}="";
    public string State {get;private set;}="Draft"; public DateTimeOffset? PublishedAt {get;private set;}
    public string? BreakdownJson { get; private set; }
    public PayrollRecord(Guid tenantId, Guid employeeId, int year, int month, decimal gross, decimal deductions, string currency, string reference, string breakdownJson)
        : this(tenantId, employeeId, year, month, gross, deductions, currency, reference)
    {
        if (string.IsNullOrWhiteSpace(breakdownJson)) throw new ArgumentException("Payroll breakdown is required.", nameof(breakdownJson));
        using var document = System.Text.Json.JsonDocument.Parse(breakdownJson);
        BreakdownJson = breakdownJson;
    }
    public void Publish(){if(State!="Draft")throw new InvalidOperationException("Only draft payroll can be published.");State="Published";PublishedAt=DateTimeOffset.UtcNow;Touch();}
}

public sealed class EmployeeDocument : Entity
{
    private EmployeeDocument() { }
    public EmployeeDocument(Guid tenantId, Guid employeeId, string name, string contentType, string storageKey, long sizeBytes, Guid uploadedBy)
    {
        if(sizeBytes<=0 || sizeBytes>25*1024*1024) throw new ArgumentOutOfRangeException(nameof(sizeBytes));
        TenantId=tenantId; EmployeeId=employeeId; Name=name.Trim(); ContentType=contentType.Trim(); StorageKey=storageKey.Trim(); SizeBytes=sizeBytes; UploadedBy=uploadedBy;
    }
    public Guid TenantId {get;private set;} public Guid EmployeeId {get;private set;}
    public string Name {get;private set;}=""; public string ContentType {get;private set;}="";
    public string StorageKey {get;private set;}=""; public long SizeBytes {get;private set;} public Guid UploadedBy {get;private set;}
    public DateTimeOffset? DeletedAt {get;private set;}
    public DateTimeOffset? RetentionUntil {get;private set;}
    public void SoftDelete(DateTimeOffset retentionUntil)
    {
        if (retentionUntil <= DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(retentionUntil), "Retention deadline must be in the future.");
        if (DeletedAt is null)
        {
            DeletedAt = DateTimeOffset.UtcNow;
            RetentionUntil = retentionUntil;
            Touch();
        }
    }
}
