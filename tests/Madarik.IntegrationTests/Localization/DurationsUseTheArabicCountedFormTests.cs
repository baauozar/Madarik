using System.Globalization;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI;
using Madarik.WebUI.Formatting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>The course card printed «8 ساعة» and «2 ساعة و30 دقيقة»: one resx key cannot give the Arabic counted forms.</summary>
public sealed class DurationsUseTheArabicCountedFormTests(TestSite site) : IClassFixture<TestSite>
{
    [Theory]
    [InlineData("ar", 480, "8 ساعات")]
    [InlineData("ar", 720, "12 ساعة")]
    [InlineData("ar", 60, "ساعة واحدة")]
    [InlineData("ar", 150, "ساعتان و30 دقيقة")]
    [InlineData("ar", 7, "7 دقائق")]
    [InlineData("ar", 0, "0 دقيقة")]
    [InlineData("en", 150, "2 hr 30 min")]
    [InlineData("en", 480, "8 hr")]
    public void CourseLength_ReadsCorrectly(string culture, int minutes, string expected)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var localizer = site.Services.GetRequiredService<IStringLocalizer<SharedResource>>();
            Assert.Equal(expected, DurationFormatter.Format(minutes, (k, a) => localizer[k, a].Value));
        }
        finally
        {
            (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur);
        }
    }
}
