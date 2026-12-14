using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Excel with a ';' list separator splits a comma file on ';' too and ignores the quotes of a field that does not start
/// the line, so a formula after a separator inside one cell could run as a cell of its own. Every formula character right
/// after a possible separator gets the same apostrophe as a leading one.
/// </summary>
public sealed class CsvCellsNeutralizeFormulasAfterSeparatorsTests
{
    [Theory]
    [InlineData("Sara;=HYPERLINK(\"http://x\")", "\"Sara;'=HYPERLINK(\"\"http://x\"\")\"")]
    [InlineData("a,+1", "\"a,'+1\"")]
    [InlineData("a|@SUM(A1)", "\"a|'@SUM(A1)\"")]
    [InlineData("line\n-2", "\"line\n'-2\"")]
    [InlineData("=1;=2", "\"'=1;'=2\"")]
    [InlineData("a;\"=X", "\"a;\"\"'=X\"")]          // a quote between the separator and the formula
    [InlineData("a; =X", "\"a; '=X\"")]               // a space between them
    [InlineData("\"=X", "\"'\"\"=X\"")]               // a quote in front of a leading formula
    public void AFormulaAfterAnySeparator_IsNeutralized(string input, string expected)
        => Assert.Equal(expected, SecuritySanitizer.SafeCsvCell(input));

    [Theory]
    [InlineData("Sara Ali", "\"Sara Ali\"")]
    [InlineData("a, b; c", "\"a, b; c\"")]
    [InlineData("score 5-3", "\"score 5-3\"")]
    public void OrdinaryText_IsOnlyQuoted(string input, string expected)
        => Assert.Equal(expected, SecuritySanitizer.SafeCsvCell(input));
}
