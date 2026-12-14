using System.Globalization;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>A price shows its cents: rounding 49.99 to $50 made a coupon total disagree with the receipt.</summary>
public sealed class PricesKeepTheirCentsTests
{
    [Theory]
    [InlineData(49.99, "$49.99")]
    [InlineData(39.5, "$39.50")]
    [InlineData(50, "$50")]
    [InlineData(1250, "$1,250")]
    [InlineData(0.5, "$0.50")]
    public void FormatPrice_KeepsCents(decimal amount, string expected)
        => Assert.Equal(expected, CultureFormatter.FormatPrice(amount));

    [Fact]
    public void FormatPrice_OnAnArabicPage_KeepsWesternDigitsAndThePoint()
    {
        // Western digits everywhere, and an Arabic decimal comma would read 49,99 as forty-nine thousand.
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ar-SA");
            Assert.Equal("$1,249.99", CultureFormatter.FormatPrice(1249.99m));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }
}
