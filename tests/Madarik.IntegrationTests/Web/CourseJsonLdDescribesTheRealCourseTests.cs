using System.Text.Json;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Seeding;
using Madarik.Infrastructure.Seeding.Data;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The course JSON-LD carried the raw Markdown body ("## What you will learn\r\n- ...", 1253 characters) and a constant
/// "PT1H" workload while the page showed 6 hr 24 min. The description is now a plain-text summary and the workload the
/// lessons' sum.
/// </summary>
public sealed class CourseJsonLdDescribesTheRealCourseTests
{
    private const string Base = "https://example.test";

    private static JsonElement CourseNode(string json) => JsonDocument.Parse(json).RootElement[0];

    private static string DemoJson(out int minutes)
    {
        var demo = DemoCourses.All.Single(c => c.Slug == "csharp-fundamentals");
        var instructor = new InstructorProfile("Instructor", "مدرّس", "T", "ل", "B", "ن", "B", "ن", null, "user");
        minutes = DatabaseSeeder.LessonMinutes(demo);
        return StructuredData.Course(Base, $"{Base}/courses/{demo.Slug}", demo.TitleEn, DatabaseSeeder.DescriptionEn(demo, instructor),
            demo.Price, "Instructor", null, 0m, 0, "en", totalDurationMinutes: minutes);
    }

    [Fact]
    public void TheDemoCourse_HasAPlainTextDescription()
    {
        var description = CourseNode(DemoJson(out _)).GetProperty("description").GetString()!;

        Assert.InRange(description.Length, 40, StructuredData.SummaryMaxLength);
        Assert.DoesNotContain("##", description, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"(^|\s)#", description);   // no heading marker; the "#" of C# stays
        Assert.DoesNotContain("*", description, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", description, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", description, StringComparison.Ordinal);
        Assert.StartsWith("A thorough start in C# and .NET", description, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDemoCourse_WorkloadIsTheSumOfItsLessons()
    {
        var json = DemoJson(out var minutes);

        Assert.Equal(384, minutes);
        Assert.Equal("PT6H24M", CourseNode(json).GetProperty("hasCourseInstance").GetProperty("courseWorkload").GetString());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(45, "PT45M")]
    [InlineData(120, "PT2H")]
    [InlineData(384, "PT6H24M")]
    public void Workload_IsIso8601(int minutes, string? expected) => Assert.Equal(expected, StructuredData.Workload(minutes));

    [Fact]
    public void ACourseWithNoTimedLesson_PublishesNoWorkload()
    {
        var json = StructuredData.Course(Base, $"{Base}/courses/c", "Course", "Desc", 0m, "Teacher", null, 0m, 0, "en");

        Assert.False(CourseNode(json).GetProperty("hasCourseInstance").TryGetProperty("courseWorkload", out _));
    }

    [Theory]
    [InlineData("## Heading\r\n- one\r\n- **two**", "Heading one two")]
    [InlineData("Intro with a [link](https://x.test) and `code`.\r\n\r\n## More\r\nHidden", "Intro with a link and code.")]
    [InlineData("snake_case stays, __bold__ goes", "snake_case stays, bold goes")]
    public void PlainSummary_StripsMarkdown(string markdown, string expected)
        => Assert.Equal(expected, StructuredData.PlainSummary(markdown));

    [Fact]
    public void PlainSummary_IsCutAtAWord()
    {
        var summary = StructuredData.PlainSummary(string.Join(' ', Enumerable.Repeat("word", 100)));

        Assert.True(summary.Length <= StructuredData.SummaryMaxLength);
        Assert.EndsWith("word…", summary, StringComparison.Ordinal);
    }
}
