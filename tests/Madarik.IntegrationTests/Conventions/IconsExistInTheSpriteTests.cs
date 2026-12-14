using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// An icon named in a view but missing from the sprite renders as an empty box with no error anywhere: every literal
/// <c>&lt;icon name="…"&gt;</c> must be a symbol of wwwroot/img/icons.svg.
/// </summary>
public sealed partial class IconsExistInTheSpriteTests
{
    [Fact]
    public void EveryIconAViewNames_IsInTheSprite()
    {
        var webUi = Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI");
        var symbols = SymbolId().Matches(File.ReadAllText(Path.Combine(webUi, "wwwroot", "img", "icons.svg")))
            .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

        var missing = Directory.EnumerateFiles(webUi, "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .SelectMany(f => IconName().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetRelativePath(webUi, f), Name: m.Groups[1].Value)))
            .Where(i => !symbols.Contains(i.Name))
            .Select(i => $"{i.File}: {i.Name}")
            .Distinct()
            .ToList();

        Assert.NotEmpty(symbols);
        Assert.True(missing.Count == 0, "Icons missing from the sprite:\n" + string.Join("\n", missing));
    }

    [GeneratedRegex("<symbol id=\"([a-z0-9-]+)\"")]
    private static partial Regex SymbolId();

    // Literal names only: a name built with @(...) is checked where it is chosen.
    [GeneratedRegex("<icon name=\"([a-z0-9-]+)\"")]
    private static partial Regex IconName();
}
