using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>CodeQL #307-#308 (log forging): a client chooses the method token, so only known names reach a log line.</summary>
public sealed class LoggedRequestMethodsAreKnownNamesTests
{
    // CR and LF written as char codes, so the source holds no escape an editor could turn into raw bytes.
    private static readonly string LineBreakInjection = $"X{(char)13}{(char)10}Y";

    [Fact]
    public void LogValuesMethod_ReturnsOnlyKnownMethodNames()
    {
        Assert.Equal("GET", Method("get"));
        Assert.Equal("DELETE", Method("DELETE"));
        Assert.Equal("OPTIONS", Method("options"));
        Assert.Equal("TRACE", Method("TRACE"));
        Assert.Equal("OTHER", Method("PROPFIND"));
        Assert.Equal("OTHER", Method(LineBreakInjection));
    }

    private static string Method(string method)
        => LogValues.Method(new DefaultHttpContext { Request = { Method = method } }.Request);
}
