using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// A title that ends in Latin punctuation reordered in Arabic: «أساسيات لغة C#» was drawn «أساسيات لغة #C». Any element whose
/// text is a bare title or a picked name must carry <c>bidi</c> (BidiTagHelper), or print through BidiText.Isolate or a bdi.
/// </summary>
public sealed partial class TitlesAreBidiSafeTests
{
    // <tag attrs>@expr  : the element's text starts with a Razor expression.
    [GeneratedRegex(@"<(?<tag>[a-z][a-z0-9-]*)(?<attrs>(?:[^<>@]|@\([^)]*\)|@\w+)*)>\s*@(?<expr>ViewData\[""\w+""\]|[\w.]+(?:\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\))?)", RegexOptions.IgnoreCase)]
    private static partial Regex ElementStartingWithExpression();

    // Titles and picked names that someone typed; labels from resx (L["..."]) are ours and are not in scope.
    [GeneratedRegex(@"title|CultureFormatter\.Pick\(", RegexOptions.IgnoreCase)]
    private static partial Regex LooksLikeATitle();

    private static readonly string[] ExemptTags = ["option", "title", "textarea", "script", "style", "a-meta"];

    [Fact]
    public void EveryElementThatPrintsATitle_IsolatesItsLatinRuns()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            foreach (Match m in ElementStartingWithExpression().Matches(text))
            {
                var expr = m.Groups["expr"].Value;
                // Free text that visitors typed (reviews, questions, notes, comments, messages) sits in dir="auto" elements:
                // every one of them must isolate its Latin runs ("C++" and ".NET" were drawn reversed in Arabic text).
                if (m.Groups["attrs"].Value.Contains("dir=\"auto\"", StringComparison.Ordinal)
                    && !Regex.IsMatch(m.Groups["attrs"].Value, @"\bbidi\b")
                    && !expr.StartsWith("BidiText.", StringComparison.Ordinal) && expr != "L")
                {
                    var autoLine = text.AsSpan(0, m.Index).Count('\n') + 1;
                    offenders.Add($"{Path.GetRelativePath(RepoPaths.Root, file)}:{autoLine}  <{m.Groups["tag"].Value} dir=auto> @{expr}");
                    continue;
                }
                if (!LooksLikeATitle().IsMatch(expr)) continue;
                if (expr.StartsWith("BidiText.", StringComparison.Ordinal) || expr.StartsWith("SeoText.", StringComparison.Ordinal)) continue;
                if (ExemptTags.Contains(m.Groups["tag"].Value, StringComparer.OrdinalIgnoreCase)) continue;
                var attrs = m.Groups["attrs"].Value;
                if (Regex.IsMatch(attrs, @"\bbidi\b") || attrs.Contains("dir=\"ltr\"", StringComparison.Ordinal)) continue;
                var line = text.AsSpan(0, m.Index).Count('\n') + 1;
                offenders.Add($"{Path.GetRelativePath(RepoPaths.Root, file)}:{line}  <{m.Groups["tag"].Value}> @{expr}");
            }
        }
        Assert.True(offenders.Count == 0, "Add the bidi attribute (or BidiText.Isolate) to:\n" + string.Join('\n', offenders));
    }
}
