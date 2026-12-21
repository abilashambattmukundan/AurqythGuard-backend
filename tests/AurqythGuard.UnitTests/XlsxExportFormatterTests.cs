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
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var workbook = archive.GetEntry("xl/workbook.xml");
        Assert.NotNull(workbook);
        using (var workbookReader = new StreamReader(workbook!.Open()))
        {
            var workbookDocument = XDocument.Parse(workbookReader.ReadToEnd());
            Assert.Equal("attendancereport", (string?)workbookDocument.Root!.Element(ns + "sheets")!.Element(ns + "sheet")!.Attribute("name"));
        }
        var sheet = archive.GetEntry("xl/worksheets/sheet1.xml");
        Assert.NotNull(sheet);
        using var reader = new StreamReader(sheet!.Open());
        var document = XDocument.Parse(reader.ReadToEnd());
        var rows = document.Root!.Element(ns + "sheetData")!.Elements(ns + "row").ToArray();
        Assert.Equal("employee", rows[0].Elements(ns + "c").First().Element(ns + "is")!.Element(ns + "t")!.Value);
        var cells = rows.Skip(1).First().Elements(ns + "c").ToArray();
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
