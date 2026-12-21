using System.IO.Compression;
using System.Xml.Linq;
using AurqythGuard.Api;

namespace AurqythGuard.UnitTests;

public sealed class XlsxExportFormatterTests
{
    [Fact]
    public void Format_CreatesValidOpenXmlWorkbookWithLiteralTextCells()
    {
        var bytes = XlsxExportFormatter.Format("attendance/report", new[] { "employee", "note", "amount" },
            new[]
            {
                new object?[] { "EMP-001", "=HYPERLINK(\"https://example.invalid\")", 125.50m },
                new object?[] { "EMP-002", "Line 1\nLine 2", null }
            });

        using var stream = new MemoryStream(bytes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.NotNull(archive.GetEntry("[Content_Types].xml"));
        Assert.NotNull(archive.GetEntry("xl/workbook.xml"));
        Assert.NotNull(archive.GetEntry("xl/_rels/workbook.xml.rels"));
        var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);
        using var reader = new StreamReader(sheet!.Open());
        var document = XDocument.Parse(reader.ReadToEnd());
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal("attendance/report".Replace("/", ""), document.Root!.Element(ns + "sheetData")!.Elements(ns + "row").First().Elements(ns + "c").First().Element(ns + "is")!.Element(ns + "t")!.Value);
        var cells = document.Root!.Element(ns + "sheetData")!.Elements(ns + "row").Skip(1).First().Elements(ns + "c").ToArray();
        Assert.All(cells, cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
        Assert.Equal("=HYPERLINK(\"https://example.invalid\")", cells[1].Element(ns + "is")!.Element(ns + "t")!.Value);
        Assert.Equal("125.50", cells[2].Element(ns + "is")!.Element(ns + "t")!.Value);
    }

    [Fact]
    public void Format_ProducesWorkbookBytesForEmptyReports()
    {
        var bytes = XlsxExportFormatter.Format("Empty", new[] { "id" }, Array.Empty<object?[]>());
        Assert.True(bytes.Length > 100);
    }
}
