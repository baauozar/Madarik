using System.Text;
using Madarik.Infrastructure.Security;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The real keyed network hash under a fixed test secret.</summary>
public static class TestNetworkKeys
{
    public static NetworkKeyHasher Instance { get; } = new(Encoding.UTF8.GetBytes("test-signing-secret-of-at-least-32-chars"));
}
