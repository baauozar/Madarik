using System.Globalization;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// A bare «$49» inside Arabic text is drawn «49$». Views print a price only through
/// CultureFormatter.PriceHtml, which wraps it in a left-to-right isolate; FormatPrice is for JSON, JSON-LD and plain text.
/// </summary>
public sealed class PricesAreDirectionSafeTests
{
    [Fact]
    public void NoViewPrintsABarePrice()
    {
        var offenders = Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("CultureFormatter.FormatPrice(", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();
        Assert.True(offenders.Count == 0, "Use CultureFormatter.PriceHtml in:\n" + string.Join('\n', offenders));
    }

    [Theory]
    [InlineData("ar", 49, "<bdi dir=\"ltr\" class=\"price-ltr\">$49</bdi>")]
    [InlineData("en", 49.5, "<bdi dir=\"ltr\" class=\"price-ltr\">$49.50</bdi>")]
    public void PriceHtml_IsALeftToRightIsolate_InBothLanguages(string culture, double amount, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(culture);
            Assert.Equal(expected, CultureFormatter.PriceHtml((decimal)amount).ToString());
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }
}
