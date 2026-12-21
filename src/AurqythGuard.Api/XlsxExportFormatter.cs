using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace AurqythGuard.Api;

public static class XlsxExportFormatter
{
    private const string SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static byte[] Format(IReadOnlyList<string> headers, IReadOnlyList<object?[]> rows)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "[Content_Types].xml", writer =>
            {
                writer.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
                writer.WriteStartElement("Default"); writer.WriteAttributeString("Extension", "rels"); writer.WriteAttributeString("ContentType", "application/vnd.openxmlformats-package.relationships+xml"); writer.WriteEndElement();
                writer.WriteStartElement("Default"); writer.WriteAttributeString("Extension", "xml"); writer.WriteAttributeString("ContentType", "application/xml"); writer.WriteEndElement();
                writer.WriteStartElement("Override"); writer.WriteAttributeString("PartName", "/xl/workbook.xml"); writer.WriteAttributeString("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"); writer.WriteEndElement();
                writer.WriteStartElement("Override"); writer.WriteAttributeString("PartName", "/xl/worksheets/sheet1.xml"); writer.WriteAttributeString("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"); writer.WriteEndElement();
                writer.WriteEndElement();
            });
            WriteEntry(archive, "_rels/.rels", writer =>
            {
                writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
                writer.WriteStartElement("Relationship"); writer.WriteAttributeString("Id", "rId1"); writer.WriteAttributeString("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"); writer.WriteAttributeString("Target", "xl/workbook.xml"); writer.WriteEndElement();
                writer.WriteEndElement();
            });
            WriteEntry(archive, "xl/workbook.xml", writer =>
            {
                writer.WriteStartElement("workbook", SpreadsheetNs);
                writer.WriteAttributeString("xmlns", "r", null, OfficeRelNs);
                writer.WriteStartElement("sheets", SpreadsheetNs);
                writer.WriteStartElement("sheet", SpreadsheetNs); writer.WriteAttributeString("name", "Report"); writer.WriteAttributeString("sheetId", "1"); writer.WriteAttributeString("r", "id", OfficeRelNs, "rId1"); writer.WriteEndElement();
                writer.WriteEndElement(); writer.WriteEndElement();
            });
            WriteEntry(archive, "xl/_rels/workbook.xml.rels", writer =>
            {
                writer.WriteStartElement("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships");
                writer.WriteStartElement("Relationship"); writer.WriteAttributeString("Id", "rId1"); writer.WriteAttributeString("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"); writer.WriteAttributeString("Target", "worksheets/sheet1.xml"); writer.WriteEndElement();
                writer.WriteEndElement();
            });
            WriteEntry(archive, "xl/worksheets/sheet1.xml", writer =>
            {
                writer.WriteStartElement("worksheet", SpreadsheetNs);
                writer.WriteStartElement("sheetData", SpreadsheetNs);
                WriteRow(writer, 1, headers.Cast<object?>());
                for (var i = 0; i < rows.Count; i++) WriteRow(writer, i + 2, rows[i]);
                writer.WriteEndElement(); writer.WriteEndElement();
            });
        }
        return output.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string path, Action<XmlWriter> write)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            CloseOutput = false
        });
        writer.WriteStartDocument();
        write(writer);
        writer.WriteEndDocument();
    }

    private static void WriteRow(XmlWriter writer, int rowNumber, IEnumerable<object?> values)
    {
        writer.WriteStartElement("row", SpreadsheetNs);
        writer.WriteAttributeString("r", rowNumber.ToString(CultureInfo.InvariantCulture));
        var column = 0;
        foreach (var value in values)
        {
            var reference = ColumnName(++column) + rowNumber.ToString(CultureInfo.InvariantCulture);
            WriteCell(writer, reference, value);
        }
        writer.WriteEndElement();
    }

    private static void WriteCell(XmlWriter writer, string reference, object? value)
    {
        writer.WriteStartElement("c", SpreadsheetNs);
        writer.WriteAttributeString("r", reference);
        if (value is bool boolean)
        {
            writer.WriteAttributeString("t", "b");
            writer.WriteElementString("v", SpreadsheetNs, boolean ? "1" : "0");
        }
        else if (value is byte or sbyte or short or ushort or int or uint or long or ulong or decimal or double or float)
        {
            var number = ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
            writer.WriteElementString("v", SpreadsheetNs, number);
        }
        else
        {
            writer.WriteAttributeString("t", "inlineStr");
            writer.WriteStartElement("is", SpreadsheetNs);
            writer.WriteStartElement("t", SpreadsheetNs);
            var text = value switch
            {
                null => "",
                DateTimeOffset timestamp => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IFormattable formatted => formatted.ToString(null, CultureInfo.InvariantCulture) ?? "",
                _ => value.ToString() ?? ""
            };
            if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1])))
                writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
            writer.WriteString(text);
            writer.WriteEndElement(); writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static string ColumnName(int column)
    {
        var name = new StringBuilder();
        while (column > 0)
        {
            var remainder = (column - 1) % 26;
            name.Insert(0, (char)('A' + remainder));
            column = (column - 1) / 26;
        }
        return name.ToString();
    }
}
