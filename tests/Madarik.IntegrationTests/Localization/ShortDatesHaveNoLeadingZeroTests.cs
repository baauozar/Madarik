using System.Globalization;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

public sealed class ShortDatesHaveNoLeadingZeroTests
{
    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void FormatShortDate_WithASingleDigitDay_UsesOneWesternDigitAndNoYear(string culture)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var text = CultureFormatter.FormatShortDate(new DateOnly(2026, 12, 9));

            Assert.Matches(@"^9 \S+$", text);
            Assert.DoesNotContain("2026", text, StringComparison.Ordinal);
        }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void FormatDateTime_WithASingleDigitDay_UsesWesternDigitsNoLeadingZeroAnd24HourTime(string culture)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var text = CultureFormatter.FormatDateTime(new DateTime(2026, 12, 9, 7, 5, 0, DateTimeKind.Utc));

            Assert.Matches(@"^9 \S+ 2026 07:05$", text);
        }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }
}
