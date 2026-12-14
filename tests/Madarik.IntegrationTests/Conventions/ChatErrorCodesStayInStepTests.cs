using System.Reflection;
using Madarik.Infrastructure.Hubs;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The lounge hub sent English sentences, so the page could not localize them, and a removed enrolment made the chat
/// retry forever. The hub now sends stable codes; the page knows the same codes (Scripts/hub-errors.js), treats
/// "not-enrolled" as permanent, and its keyboard shortcuts match physical keys (Scripts/keys.js; node tests in Scripts/tests).
/// </summary>
public sealed class ChatErrorCodesStayInStepTests
{
    [Fact]
    public void EveryHubCode_IsKnownToThePage()
    {
        var script = File.ReadAllText(RepoPaths.WebUi("Scripts", "hub-errors.js"));
        var codes = typeof(CourseChatHubErrors).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetValue(null)!).ToList();

        Assert.NotEmpty(codes);
        Assert.All(codes, code => Assert.Contains($"\"{code}\"", script, StringComparison.Ordinal));
    }

    [Fact]
    public void TheHub_ThrowsOnlyCodes()
    {
        var hub = File.ReadAllText(RepoPaths.Src("Madarik.Infrastructure", "Hubs", "CourseChatHub.cs"));
        Assert.DoesNotContain("new HubException(\"", hub, StringComparison.Ordinal);
    }

    // The user comes from the hub's own Context.UserIdentifier, never from the HTTP-context accessor behind ICurrentUser,
    // which can be empty during a long-polling invocation.
    [Fact]
    public void TheHub_ReadsTheUserFromItsOwnContext()
        => Assert.DoesNotContain(typeof(CourseChatHub).GetConstructors().Single().GetParameters(),
            p => p.ParameterType == typeof(Madarik.Application.Common.Interfaces.ICurrentUser));

    [Fact]
    public void Shortcuts_UseThePhysicalKey()
    {
        foreach (var file in new[] { "classroom.js", "shell.js", "editor.js" })
        {
            var script = File.ReadAllText(RepoPaths.WebUi("Scripts", file));
            Assert.DoesNotContain("e.key.toLowerCase()", script, StringComparison.Ordinal);
            Assert.Contains("shortcutKey(e)", script, StringComparison.Ordinal);
        }
    }
}
