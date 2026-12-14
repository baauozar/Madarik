using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Every form field in the views is a &lt;form-field&gt; (TagHelpers/FormFieldTagHelper), so label, control, hint and
/// message sit in the same order and the same place on every form. A hand-written &lt;input&gt;, &lt;select&gt;,
/// &lt;textarea&gt; or &lt;div class="field"&gt; is refused. Left out: hidden inputs, the radio choice cards, the honeypot,
/// and four controls that are not labelled form fields (two search boxes with an icon inside, the command palette and
/// the chat composer).
/// </summary>
public sealed partial class FormFieldsUseTheOneComponentTests
{
    private static readonly string[] NotFormFields =
        ["journalSearch", "liveSearchQueryInput", "catalog-sort", "commandPaletteSearchInput", "courseLoungeInput"];

    [Fact]
    public void NoView_WritesAFieldByHand()
    {
        var webUi = Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI");
        var found = Views(webUi)
            .SelectMany(f =>
            {
                var text = File.ReadAllText(f);
                var file = Path.GetRelativePath(webUi, f);
                var controls = new[] { "<input", "<select", "<textarea" }
                    .SelectMany(p => RazorSource.Tags(text, p))
                    .Where(t => !Allowed(t.Tag))
                    .Select(t => $"{file}:{t.Line} {Shorten(t.Tag)}");
                var fields = HandField().Matches(text)
                    .Select(m => $"{file}:{1 + text.Take(m.Index).Count(c => c == '\n')} <div class=\"field\">");
                return controls.Concat(fields);
            })
            .ToList();

        Assert.True(found.Count == 0, "Use <form-field> instead of a hand-written field:\n" + string.Join("\n", found));
    }

    private static bool Allowed(string tag)
        => tag.Contains("type=\"hidden\"", StringComparison.Ordinal)
           || tag.Contains("type=\"radio\"", StringComparison.Ordinal)
           || tag.Contains("Honeypot", StringComparison.OrdinalIgnoreCase)
           || NotFormFields.Any(id => tag.Contains($"id=\"{id}\"", StringComparison.Ordinal));

    private static string Shorten(string tag) => tag.Length > 80 ? tag[..80] + "…" : tag;

    private static IEnumerable<string> Views(string root)
        => Directory.EnumerateFiles(root, "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    [GeneratedRegex("<div class=\"field[\" ]")]
    private static partial Regex HandField();
}
