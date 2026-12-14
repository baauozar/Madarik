using Xunit;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// For a test that relies on file permissions outside Windows: root ignores them (a read-only folder does not stop a
/// delete, a mode-000 file is still readable), so the test is skipped there, visibly.
/// </summary>
public sealed class NotAsRootFactAttribute : FactAttribute
{
    public NotAsRootFactAttribute()
    {
        if (!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess)
            Skip = "File permissions do not apply to root.";
    }
}
