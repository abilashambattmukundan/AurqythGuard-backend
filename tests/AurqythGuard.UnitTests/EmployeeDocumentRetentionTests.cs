using AurqythGuard.Domain.Operations;

namespace AurqythGuard.UnitTests;

public sealed class EmployeeDocumentRetentionTests
{
    [Fact]
    public void SoftDelete_StoresPurgeDeadlineAndDoesNotExtendItOnRepeatedDelete()
    {
        var document = new EmployeeDocument(Guid.NewGuid(), Guid.NewGuid(), "contract.pdf",
            "application/pdf", Guid.NewGuid().ToString("N") + ".bin", 128, Guid.NewGuid());
        var deadline = DateTimeOffset.UtcNow.AddDays(30);

        document.SoftDelete(deadline);

        Assert.NotNull(document.DeletedAt);
        Assert.Equal(deadline, document.RetentionUntil);

        document.SoftDelete(DateTimeOffset.UtcNow.AddDays(90));
        Assert.Equal(deadline, document.RetentionUntil);
    }

    [Fact]
    public void SoftDelete_RejectsRetentionDeadlineInThePast()
    {
        var document = new EmployeeDocument(Guid.NewGuid(), Guid.NewGuid(), "contract.pdf",
            "application/pdf", Guid.NewGuid().ToString("N") + ".bin", 128, Guid.NewGuid());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            document.SoftDelete(DateTimeOffset.UtcNow.AddSeconds(-1)));
        Assert.Null(document.DeletedAt);
        Assert.Null(document.RetentionUntil);
    }
}
