using System.IO.Compression;
using System.Text;
using AurqythGuard.Api;
using Xunit;

namespace AurqythGuard.UnitTests;

public sealed class XlsxExportFormatterTests
{
    [Fact]
    public void Xlsx_contains_workbook_and_inline_text_cells_without_formulas()
    {
        var bytes = XlsxExportFormatter.Format(
            new[] { "employeeCode", "amount", "note" },
            new[] { new object?[] { "EMP-01", 1250.50m, "=HYPERLINK(\"https://example.test\")" } });

        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        Assert.NotNull(archive.GetEntry("xl/worksheets/sheet1.xml"));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();
        Assert.Contains("inlineStr", xml);
        Assert.Contains("EMP-01", xml);
        Assert.Contains("1250.50", xml);
        Assert.Contains("=HYPERLINK", xml);
        Assert.DoesNotContain("<f>", xml);
    }

    [Fact]
    public void Xlsx_writes_dates_as_iso_text_and_boolean_as_boolean_cells()
    {
        var bytes = XlsxExportFormatter.Format(
            new[] { "occurredAt", "consent" },
            new[] { new object?[] { new DateTimeOffset(2026, 12, 22, 10, 30, 0, TimeSpan.Zero), true } });
        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open(), Encoding.UTF8);
        var xml = reader.ReadToEnd();
        Assert.Contains("2026-12-22T10:30:00.0000000+00:00", xml);
        Assert.Contains("t=\"b\"", xml);
    }
}
