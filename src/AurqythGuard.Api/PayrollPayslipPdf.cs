using System.Globalization;
using System.Text;
using System.Text.Json;
using AurqythGuard.Domain.Employees;
using AurqythGuard.Domain.Operations;

namespace AurqythGuard.Api;

internal static class PayrollPayslipPdf
{
    public static byte[] Render(Employee employee, PayrollRecord payroll)
    {
        if (string.IsNullOrWhiteSpace(payroll.BreakdownJson))
            throw new InvalidOperationException("Published payroll snapshot is unavailable.");

        using var snapshot = JsonDocument.Parse(payroll.BreakdownJson);
        var root = snapshot.RootElement;
        var lines = new List<string>
        {
            "PAYSLIP",
            $"Employee: {employee.FullName}",
            $"Employee code: {employee.EmployeeCode}",
            $"Payroll reference: {payroll.Reference}",
            $"Pay period: {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(payroll.Month)} {payroll.Year}",
            $"Published: {payroll.PublishedAt:yyyy-MM-dd HH:mm} UTC",
            $"Currency: {payroll.Currency}",
            "",
            "EARNINGS AND CONTRIBUTIONS",
            $"Basic pay (monthly): {Money(root, "monthlyBasic", payroll.Currency)}",
            $"Prorated basic: {Money(root, "proratedBasic", payroll.Currency)}"
        };

        if (root.TryGetProperty("lines", out var components) && components.ValueKind == JsonValueKind.Array)
        {
            foreach (var component in components.EnumerateArray())
            {
                var name = Text(component, "name", "Payroll component");
                var kind = Text(component, "kind", "");
                var amount = Decimal(component, "amount");
                lines.Add($"{kind}: {name} - {payroll.Currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}");
            }
        }

        lines.Add("");
        lines.Add($"Gross earnings: {Money(payroll.GrossAmount, payroll.Currency)}");
        lines.Add($"Employee deductions: {Money(payroll.DeductionAmount, payroll.Currency)}");
        lines.Add($"NET PAY: {Money(payroll.NetAmount, payroll.Currency)}");
        lines.Add("");
        lines.Add("This payslip is generated from the published payroll calculation snapshot.");
        lines.Add("Statutory rates and applicability are tenant-configured inputs.");

        return BuildPdf(lines);
    }

    private static string Money(JsonElement root, string property, string currency) =>
        $"{currency} {Decimal(root, property).ToString("N2", CultureInfo.InvariantCulture)}";

    private static string Money(decimal amount, string currency) =>
        $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";

    private static decimal Decimal(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.TryGetDecimal(out var amount) ? amount : 0m;

    private static string Text(JsonElement element, string property, string fallback) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;

    private static byte[] BuildPdf(IReadOnlyList<string> lines)
    {
        const int linesPerPage = 42;
        var pages = lines.Chunk(linesPerPage).ToArray();
        var objects = new List<string>();
        var pageIds = new List<int>();
        objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add("");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");

        for (var pageIndex = 0; pageIndex < pages.Length; pageIndex++)
        {
            var pageId = objects.Count + 1;
            var contentId = pageId + 1;
            pageIds.Add(pageId);
            var content = new StringBuilder();
            content.Append("BT /F1 10 Tf 48 790 Td 14 TL\n");
            foreach (var line in pages[pageIndex])
                content.Append('(').Append(Escape(line)).Append(") Tj T*\n");
            content.Append("ET");
            var stream = Encoding.ASCII.GetBytes(content.ToString());
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentId} 0 R >>");
            objects.Add($"<< /Length {stream.Length} >>\nstream\n{content}\nendstream");
        }

        objects[1] = $"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(x => $"{x} 0 R"))}] /Count {pageIds.Count} >>";
        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            Write(output, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        var xref = output.Position;
        Write(output, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets.Skip(1))
            Write(output, $"{offset:0000000000} 00000 n \n");
        Write(output, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return output.ToArray();
    }

    private static string Escape(string value)
    {
        var ascii = new string(value.Select(character => character is >= ' ' and <= '~' ? character : '?').ToArray());
        return ascii.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }

    private static void Write(Stream stream, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
    }
}
