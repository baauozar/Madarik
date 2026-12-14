using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Every text field (a &lt;form-field&gt; of type text, search or textarea) states its maximum length, so the browser stops a
/// too-long value before the post (the view models and columns cap them all). Password, email, number, date, link, file,
/// select and checkbox fields are left out: their type or their own attributes already bound them. A field bound with
/// asp-for takes the length from the model's attributes.
/// </summary>
public sealed partial class TextFieldsCarryTheirMaximumLengthTests
{
    [Fact]
    public void EveryTextInput_HasAMaxLength()
    {
        var webUi = Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI");
        var missing = Directory.EnumerateFiles(webUi, "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => RazorSource.Tags(File.ReadAllText(f), "<form-field")
                .Select(t => (File: Path.GetRelativePath(webUi, f), t.Line, t.Tag)))
            .Where(t => IsOneLineText(t.Tag) && !t.Tag.Contains("maxlength=", StringComparison.Ordinal) && !t.Tag.Contains("asp-for=", StringComparison.Ordinal))
            .Select(t => $"{t.File}:{t.Line}")
            .ToList();

        Assert.True(missing.Count == 0, "Text fields without maxlength:\n" + string.Join("\n", missing));
    }

    private static bool IsOneLineText(string tag)
    {
        var type = TypeAttribute().Match(tag);
        return !type.Success || type.Groups[1].Value is "text" or "search" or "textarea";
    }

    [GeneratedRegex("\\stype=\"([a-z-]+)\"")]
    private static partial Regex TypeAttribute();
}
