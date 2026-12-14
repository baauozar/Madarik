using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// every sorted or price-filtered catalogue names /courses as its canonical and is "noindex, follow", so search
/// engines index the catalogue once and still reach every course; the plain catalogue stays indexable.
/// </summary>
public sealed class SortedCataloguePagesStayOutOfTheIndexTests(TestSite site) : IClassFixture<TestSite>
{
    private const string NoIndexFollow = "<meta name=\"robots\" content=\"noindex, follow\"";

    [Theory]
    [InlineData("/courses?sort=shortest")]
    [InlineData("/courses?sort=popular")]
    [InlineData("/courses?price=free")]
    [InlineData("/courses?sort=popular&price=paid")]
    public async Task AC9_4_ASortedOrFilteredCatalogue_IsNoindexFollow_WithTheCatalogueAsCanonical(string url)
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync(url);

        Assert.Contains(NoIndexFollow, html, StringComparison.Ordinal);
        Assert.Contains("<link rel=\"canonical\" href=\"https://madarik.example/courses\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePlainCatalogue_StaysIndexable()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/courses");

        Assert.DoesNotContain("name=\"robots\"", html, StringComparison.Ordinal);
    }
}
