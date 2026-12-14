using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>CSV cells written by a user (course title, name) must not run as a formula when opened in Excel.</summary>
public sealed class CsvExportTests
{
    [Theory]
    [InlineData("=HYPERLINK(\"https://evil.example\",\"x\")")]
    [InlineData("+1+1")]
    [InlineData("-2+3")]
    [InlineData("@SUM(A1)")]
    public void SafeCsvCell_NeutralizesFormulas(string value)
    {
        var cell = SecuritySanitizer.SafeCsvCell(value);
        Assert.StartsWith("\"'", cell);
    }

    [Fact]
    public void SafeCsvCell_QuotesPlainText()
        => Assert.Equal("\"Clean \"\"Architecture\"\"\"", SecuritySanitizer.SafeCsvCell("Clean \"Architecture\""));
}
