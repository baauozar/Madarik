using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Program.cs keeps the static Serilog logger out of the host (preserveStaticLogger), so a line written through
/// Serilog.Log goes nowhere and skips the certificate-code enricher; logs go through ILogger&lt;T&gt;.
/// </summary>
public sealed partial class SourceNeverWritesToTheStaticSerilogLogTests
{
    [GeneratedRegex(@"(^|[^\w.])Log\.\w|Serilog\.Log\b")]
    private static partial Regex StaticLogUse();

    [Fact]
    public void Source_NeverUsesTheStaticSerilogLog()
    {
        var sep = Path.DirectorySeparatorChar;
        var offenders = Directory.EnumerateFiles(RepoPaths.Src(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}"))
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: line, Number: i + 1)))
            .Where(x => !x.Line.TrimStart().StartsWith("//", StringComparison.Ordinal) && StaticLogUse().IsMatch(x.Line))
            .Select(x => $"{Path.GetRelativePath(RepoPaths.Root, x.File)}:{x.Number} {x.Line.Trim()}")
            .ToList();

        Assert.Empty(offenders);
    }
}
