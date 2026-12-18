using System.Text;
using AurqythGuard.Api;

namespace AurqythGuard.UnitTests;

public sealed class CsvExportFormatterTests
{
    [Fact]
    public void Format_EmitsUtf8BomAndEscapesCsvValues()
    {
        var bytes = CsvExportFormatter.Format(
            new[] { "name", "description", "amount" },
            new[] { new object?[] { "Acme", "A, \"quoted\" value", 1250.50m } });

        var csv = Encoding.UTF8.GetString(bytes);

        Assert.StartsWith("\uFEFFname,description,amount\r\n", csv);
        Assert.Contains("\"A, \"\"quoted\"\" value\"", csv);
        Assert.Contains("1250.50", csv);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"https://example.invalid\")")]
    [InlineData("  +SUM(A1:A2)")]
    [InlineData("@cmd")]
    public void Format_PrefixesFormulaLikeUntrustedText(string value)
    {
        var csv = Encoding.UTF8.GetString(CsvExportFormatter.Format(
            new[] { "value" }, new[] { new object?[] { value } }));

        var expectedCsvValue = "'"+value.Replace("\"", "\"\"");
        Assert.Contains(expectedCsvValue, csv);
    }
}
