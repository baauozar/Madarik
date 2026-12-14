using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.Domain.Common;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI;
using Madarik.WebUI.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Views printed "number + bare plural" (1 دروس، 2 أقسام، 5 نتيجة), and the quiz limit said "1 hours" and «بعد 2 ساعة».
/// Counts now go through one rule (Domain ArabicCount, used by ArabicPlural and Scripts/plural.js's shared case table).
/// </summary>
public sealed class CountedNounsUseTheArabicFormTests(TestSite site) : IClassFixture<TestSite>
{
    [Theory]
    [InlineData("Count_Lessons", 1, "درس واحد")]
    [InlineData("Count_Lessons", 2, "درسان")]
    [InlineData("Count_Lessons", 5, "5 دروس")]
    [InlineData("Count_Lessons", 11, "11 درساً")]
    [InlineData("Count_Lessons", 100, "100 درس")]
    [InlineData("Count_Comments", 0, "0 تعليق")]
    [InlineData("Count_Comments", 1000, "1000 تعليق")]
    [InlineData("Count_Sections", 103, "103 أقسام")]
    [InlineData("Count_Results", 5, "5 نتائج")]
    [InlineData("Count_Transactions", 2, "عمليتان")]
    public void ArabicCounts_TakeTheRightNounForm(string prefix, int count, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("ar");
        try
        {
            var localizer = site.Services.GetRequiredService<IStringLocalizer<SharedResource>>();
            Assert.Equal(expected, CountedText.Of(localizer, prefix).For(count));
        }
        finally
        {
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(1, "1 hour", "ساعة واحدة")]
    [InlineData(2, "2 hours", "ساعتين")]
    [InlineData(5, "5 hours", "5 ساعات")]
    [InlineData(11, "11 hours", "11 ساعة")]
    public void QuizWaitHours_ReadCorrectly(int hours, string en, string ar)
        => Assert.Equal((en, ar), ArabicCount.HoursAfterPreposition(hours));

    [Theory]
    [InlineData(0, "many")]
    [InlineData(1, "one")]
    [InlineData(2, "two")]
    [InlineData(3, "few")]
    [InlineData(10, "few")]
    [InlineData(11, "many")]
    [InlineData(100, "many")]
    [InlineData(101, "many")]
    [InlineData(102, "many")]
    [InlineData(103, "few")]
    [InlineData(110, "few")]
    [InlineData(111, "many")]
    [InlineData(-3, "few")]
    public void TheCountRule_FollowsTheLastTwoDigits_AboveOneHundred(int count, string form)
        => Assert.Equal(form, ArabicCount.Pick(count, "one", "two", "few", "many"));

    [Fact]
    public void NoViewPrintsANumberBeforeABarePlural()
    {
        // The old pattern: a count, then a resx noun with no number in it.
        var pattern = new Regex(@"Count</span>\s*@L\[|\.Count\s+@L\[""(Course_Lectures|Dx_Results)""\]|Count\s*</span>\s*@L\[""Dx_");
        var offenders = Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => pattern.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.Empty(offenders);
    }
}
