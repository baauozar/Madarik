using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Work inside CreateExecutionStrategy().ExecuteAsync starts with ResetTracking, so a retried attempt never
/// sees the failed attempt's tracked changes. Checkout detached only two entities by hand and the housekeeping job
/// cleared nothing.
/// </summary>
public sealed class RetriedWorkStartsCleanTests
{
    [Fact]
    public void EveryExecutionStrategy_ResetsTheChangeTracker()
    {
        var offenders = Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (File: f, Text: File.ReadAllText(f)))
            .Where(x => x.Text.Contains("CreateExecutionStrategy()", StringComparison.Ordinal))
            // Every strategy call needs its own reset: one reset in a file with two strategies used to pass.
            .Where(x => Count(x.Text, ".ExecuteAsync(") > Count(x.Text, "ResetTracking()") + Count(x.Text, "ChangeTracker.Clear()"))
            .Select(x => Path.GetRelativePath(RepoPaths.Root, x.File))
            .ToList();

        Assert.Empty(offenders);
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }
}
