using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// the catalogue count is one text per case (دورة واحدة، دورتان، 5 دورات، 11 دورة), picked by the last two
/// digits: 0 and 101 take the "many" form, 3 to 10 and 103 to 110 the "few" form.
/// </summary>
public sealed class CatalogueCourseCountUsesTheArabicNounFormTests
{
    private static readonly string[] Keys = ["CoursesIndex_CountOne", "CoursesIndex_CountTwo", "CoursesIndex_CountFew", "CoursesIndex_CountMany"];

    private sealed record PluralCase(int N, string Form);

    /// <summary>
    /// The case table the browser module's node test reads too (Scripts/tests/plural-cases.json), so the server helper and
    /// the catalogue script can never disagree on a count.
    /// </summary>
    public static TheoryData<int, string> SharedCases()
    {
        var cases = System.Text.Json.JsonSerializer.Deserialize<List<PluralCase>>(
            File.ReadAllText(RepoPaths.WebUi("Scripts", "tests", "plural-cases.json")),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
        Assert.NotEmpty(cases);

        var data = new TheoryData<int, string>();
        foreach (var c in cases)
            data.Add(c.N, c.Form);
        return data;
    }

    [Theory]
    [MemberData(nameof(SharedCases))]
    public void CourseCount_PicksTheFormByTheLastTwoDigits_AsInTheSharedTable(int count, string form)
        => Assert.Equal(form, ArabicPlural.Pick(count, "one", "two", "few", "many"));

    [Fact]
    public void TheFormNames_MapToTheFourCatalogueKeys_InOrder()
        => Assert.Equal(Keys, new[] { 1, 2, 3, 11 }.Select(n => ArabicPlural.Pick(n, Keys[0], Keys[1], Keys[2], Keys[3])));

    [Theory]
    [InlineData("SharedResource.ar.resx", "دورة واحدة", "دورتان", "{0} دورات", "{0} دورة")]
    [InlineData("SharedResource.en.resx", "1 course", "2 courses", "{0} courses", "{0} courses")]
    public void CourseCountKeys_HoldTheApprovedText_AndOnlyFewAndManyTakeTheNumber(
        string file, string one, string two, string few, string many)
    {
        var text = RepoPaths.LoadResx(file).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        Assert.Equal([one, two, few, many], Keys.Select(k => text[k]));
        Assert.DoesNotContain("{0}", text["CoursesIndex_CountOne"], StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", text["CoursesIndex_CountTwo"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "دورة واحدة")]
    [InlineData(2, "دورتان")]
    [InlineData(5, "5 دورات")]
    [InlineData(11, "11 دورة")]
    [InlineData(0, "0 دورة")]
    public void TheViewHelper_ReadsTheFourKeys_AndFillsInTheNumber(int count, string expected)
    {
        var arabic = RepoPaths.LoadResx("SharedResource.ar.resx").ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        var counted = CountedText.Courses(new ResxLocalizer(arabic));

        Assert.Equal(expected, counted.For(count));
        Assert.Equal(Keys.Select(k => arabic[k]), [counted.One, counted.Two, counted.Few, counted.Many]);   // the data-* values
    }

    private sealed class ResxLocalizer(Dictionary<string, string> text) : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, text.TryGetValue(name, out var value) ? value : name, resourceNotFound: !text.ContainsKey(name));

        public LocalizedString this[string name, params object[] arguments] => this[name];

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => text.Select(e => new LocalizedString(e.Key, e.Value));
    }
}
