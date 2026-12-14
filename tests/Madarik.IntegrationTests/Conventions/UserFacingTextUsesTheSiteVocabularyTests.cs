// School words are banned site-wide. The site says دورة / درس / مدرّس / وحدة / المشروع النهائي, and in
// English course / lesson / instructor / section / final project. This scans every resx value, every C# string literal in
// src that a person could read (Arabic letters, or English with a space), the views, the scripts and the web manifest, so
// new text cannot bring the words back.
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

public sealed class UserFacingTextUsesTheSiteVocabularyTests
{
    // «مسار» as a course word, and every form of «محاضرة» / «المحاضر».
    private static readonly Regex BannedArabic = new("مسار|محاضر", RegexOptions.Compiled);

    // "term" is singular on purpose: "the terms" and "Terms of use" are the legal page, not a school term.
    private static readonly Regex BannedEnglish = new(
        @"\b(lectures?|tracks?|term|semesters?|admissions?|cohorts?|faculty|tuition|capstones?)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Meanings the owner kept: a URL path (breadcrumb label), a career path, and "track" as a verb.
    private static readonly string[] AllowedPhrases = ["مسار الصفحة", "المسار المهني", "track your progress"];

    private static readonly Regex StringLiteral = new(@"""(?:[^""\\\r\n]|\\.)*""", RegexOptions.Compiled);
    private static readonly Regex AnyQuotedLiteral = new(@"""(?:[^""\\\r\n]|\\.)*""|'(?:[^'\\\r\n]|\\.)*'|`[^`]*`", RegexOptions.Compiled);
    private static readonly Regex ArabicLetter = new(@"\p{IsArabic}", RegexOptions.Compiled);

    // Views: comments are dropped; any Arabic is visible text; English is checked in text nodes and in the attributes people
    // read (identifiers and routes such as "create-lecture" are not text).
    private static readonly Regex RazorComment = new(@"@\*.*?\*@", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex HtmlComment = new(@"<!--.*?-->", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex ArabicRun = new(@"\p{IsArabic}[\p{IsArabic}\s]*", RegexOptions.Compiled);
    private static readonly Regex TextNode = new(@">([^<>@{}]*[A-Za-z][^<>@{}]*)<", RegexOptions.Compiled);
    private static readonly Regex ReadableAttribute = new(
        @"\b(?:placeholder|title|alt|aria-label|data-cmd-label|content)=""([^""@]*)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    [Theory]
    [InlineData("SharedResource.ar.resx")]
    [InlineData("SharedResource.en.resx")]
    public void ResourceValues_AvoidTheBannedSchoolWords(string file)
    {
        var offenders = RepoPaths.LoadResx(file)
            .Where(e => UsesBannedWord(e.Value))
            .Select(e => $"{e.Key}: {e.Value}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void SourceStringLiterals_AvoidTheBannedSchoolWords()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (IsBuildOutput(file) || file.Contains($"{sep}Migrations{sep}"))
                continue;

            offenders.AddRange(ReadableLiterals(file, StringLiteral));
        }

        Assert.Empty(offenders);
    }

    // Views, scripts and the web manifest were outside the scan, and «المسارات» survived in the command palette and in the
    // installed-app description.
    [Fact]
    public void ViewText_AvoidsTheBannedSchoolWords()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
                continue;
            offenders.AddRange(ViewText(File.ReadAllText(file))
                .Where(UsesBannedWord)
                .Select(t => $"{Path.GetRelativePath(RepoPaths.Root, file)}: {t.Trim()}"));
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void ScriptAndManifestText_AvoidsTheBannedSchoolWords()
    {
        var files = Directory.EnumerateFiles(RepoPaths.WebUi("Scripts"), "*.js", SearchOption.AllDirectories)
            .Append(RepoPaths.WebUi("wwwroot", "manifest.webmanifest"));

        Assert.Empty(files.SelectMany(f => ReadableLiterals(f, AnyQuotedLiteral)));
    }

    [Theory]
    [InlineData("أكمل المحاضرات السابقة أولاً")]
    [InlineData("هذا المسار ليس له مشروع")]
    [InlineData("Your capstone review")]
    [InlineData("Tuition payment is required")]
    [InlineData("Madarik Faculty")]
    [InlineData("Complete the earlier lectures first")]
    public void BannedWordCheck_CatchesTheOldWording(string text) => Assert.True(UsesBannedWord(text));

    [Theory]
    [InlineData("<a data-cmd-label=\"catalog courses الفهرس المسارات\">x</a>")]
    [InlineData("<p>Your lectures</p>")]
    [InlineData("<input placeholder=\"Lecture title\" />")]
    public void ViewCheck_CatchesTheOldWording(string html) => Assert.Contains(ViewText(html), UsesBannedWord);

    [Theory]
    [InlineData("<form action=\"/instructor/curriculum/create-lecture\"><button>Save</button></form>")]
    [InlineData("@* the old faculty page *@<p>Instructors</p>")]
    public void ViewCheck_IgnoresRoutesAndComments(string html) => Assert.DoesNotContain(ViewText(html), UsesBannedWord);

    [Theory]
    [InlineData("مسار الصفحة")]
    [InlineData("مقالات عن الممارسة الهندسية والمسار المهني.")]
    [InlineData("Enroll in courses and track your progress")]
    [InlineData("Accept the terms and the privacy policy.")]
    [InlineData("أكمل الدروس السابقة أولاً: هذه الدورة تفتح دروسها بالترتيب.")]
    public void BannedWordCheck_AllowsTheKeptMeanings(string text) => Assert.False(UsesBannedWord(text));

    private static IEnumerable<string> ViewText(string html)
    {
        html = RazorComment.Replace(HtmlComment.Replace(html, string.Empty), string.Empty);
        return ArabicRun.Matches(html).Select(m => m.Value)
            .Concat(TextNode.Matches(html).Select(m => m.Groups[1].Value))
            .Concat(ReadableAttribute.Matches(html).Select(m => m.Groups[1].Value));
    }

    private static IEnumerable<string> ReadableLiterals(string file, Regex literalPattern)
    {
        var lines = File.ReadAllLines(file);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                continue;

            foreach (Match literal in literalPattern.Matches(lines[i]))
            {
                var text = literal.Value;
                var readable = ArabicLetter.IsMatch(text) || text.Contains(' ', StringComparison.Ordinal);
                if (readable && UsesBannedWord(text))
                    yield return $"{Path.GetRelativePath(RepoPaths.Root, file)}:{i + 1} {text}";
            }
        }
    }

    private static bool IsBuildOutput(string file)
    {
        var sep = Path.DirectorySeparatorChar;
        return file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}node_modules{sep}");
    }

    private static bool UsesBannedWord(string text)
    {
        foreach (var phrase in AllowedPhrases)
            text = text.Replace(phrase, string.Empty, StringComparison.OrdinalIgnoreCase);
        return BannedArabic.IsMatch(text) || BannedEnglish.IsMatch(text);
    }
}
