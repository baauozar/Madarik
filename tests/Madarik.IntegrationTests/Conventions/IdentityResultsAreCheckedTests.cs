using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// A refused Identity change must not look like a success .
/// A statement that awaits a UserManager/RoleManager call and drops its result is refused; a deliberate discard
/// is written `_ = await ...` with the reason next to it.
/// </summary>
public sealed partial class IdentityResultsAreCheckedTests
{
    [GeneratedRegex(@"^\s*await\s+(?!signInManager)\w*(?i:users|roles|manager)\w*\.(?!Find|Get|Is|Has|Check|Generate|Verify|Count|Promote)\w+Async\(", RegexOptions.Multiline)]
    private static partial Regex DroppedResult();

    [Fact]
    public void NoIdentityResult_IsDroppedSilently()
    {
        var offenders = Directory.EnumerateFiles(Path.Combine(RepoPaths.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => DroppedResult().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)}: {m.Value.Trim()}"))
            .ToList();

        Assert.True(offenders.Count == 0, "Check the IdentityResult or discard it with `_ =` and a reason:\n" + string.Join("\n", offenders));
    }
}
