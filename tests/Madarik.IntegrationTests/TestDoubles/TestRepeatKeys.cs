using System.Text;
using Madarik.Infrastructure.Security;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The real keyed repeated-post hash under a fixed test secret.</summary>
public static class TestRepeatKeys
{
    public static RepeatedPostKeyHasher Instance { get; } = new(Encoding.UTF8.GetBytes("test-signing-secret-of-at-least-32-chars"));
}
