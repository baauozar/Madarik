using System.Diagnostics;
using Madarik.Application.Common.Behaviors;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The input cleaning runs before validation on every text field a form allows, so it must take linear time: the old
/// single regex backtracked over each unclosed "&lt;script" and a long field of them pinned a CPU.
/// </summary>
public sealed class InputCleaningStaysLinearTests
{
    [Theory]
    [InlineData("hello <script>alert(1)</script> world", "hello  world")]
    [InlineData("a<SCRIPT src=x>evil</ScRiPt>b", "ab")]
    [InlineData("<script>1</script>mid<script>2</script>", "mid")]
    [InlineData("go to javascript:alert(1)", "go to alert(1)")]
    [InlineData("JavaScript  :void(0)", "void(0)")]
    public void ScriptBlocksAndJavascriptLinks_AreRemoved(string input, string expected)
        => Assert.Equal(expected, InputText.StripDangerous(input));

    [Theory]
    [InlineData("<scripts> are a word, not a tag")]
    [InlineData("an unclosed <script tag stays as typed")]
    [InlineData("connection = 5; on load")]
    public void OrdinaryText_IsLeftAlone(string input)
        => Assert.Equal(input, InputText.StripDangerous(input));

    [Fact]
    public void ALongFieldOfUnclosedScriptTags_IsCleanedInLinearTime()
    {
        var input = string.Concat(Enumerable.Repeat("<script", 100_000));   // 700,000 characters, no closing tag

        var watch = Stopwatch.StartNew();
        var cleaned = InputText.StripDangerous(input);
        watch.Stop();

        Assert.Equal(input, cleaned);
        // Quadratic work on this input took minutes; one pass takes milliseconds. The bound leaves room for a slow CI machine.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Cleaning took {watch.Elapsed}.");
    }
}
