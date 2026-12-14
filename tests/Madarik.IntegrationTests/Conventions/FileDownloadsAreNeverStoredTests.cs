using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Every controller action that returns a file (exports, ledgers, notes, certificates, snapshots) carries
/// [ResponseCache(... NoStore = true)]: each of them holds personal data, so no cache may keep a copy.
/// </summary>
public sealed partial class FileDownloadsAreNeverStoredTests
{
    [Fact]
    public void EveryActionThatReturnsAFile_IsMarkedNoStore()
    {
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(RepoPaths.WebUi(), "*Controller.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                                 !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("return File(", StringComparison.Ordinal))
                    continue;
                var signature = i;
                while (signature > 0 && !MethodSignature().IsMatch(lines[signature]))
                    signature--;
                var attributes = lines.Take(signature).Reverse().TakeWhile(l => l.TrimStart().StartsWith('[')).ToList();
                if (!attributes.Any(a => a.Contains("ResponseCache(", StringComparison.Ordinal) && a.Contains("NoStore = true", StringComparison.Ordinal)))
                    missing.Add($"{Path.GetFileName(file)}:{signature + 1}");
            }
        }

        Assert.Empty(missing);
    }

    [GeneratedRegex(@"^\s*public\s+(async\s+)?[\w<>]+\s+\w+\(")]
    private static partial Regex MethodSignature();
}
