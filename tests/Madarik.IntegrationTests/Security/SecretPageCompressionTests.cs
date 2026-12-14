using System.Reflection;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>The security page shows the two-factor key and recovery codes: it is not compressed (BREACH).</summary>
public sealed class SecretPageCompressionTests
{
    private sealed class CompressionFeature : IHttpsCompressionFeature
    {
        public HttpsCompressionMode Mode { get; set; } = HttpsCompressionMode.Default;
    }

    [Fact]
    public void SecurityPage_TurnsOffResponseCompression()
    {
        Assert.NotNull(typeof(AccountSecurityController).GetCustomAttribute<NoResponseCompressionAttribute>());

        var http = new DefaultHttpContext();
        var feature = new CompressionFeature();
        http.Features.Set<IHttpsCompressionFeature>(feature);
        var context = new ResultExecutingContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()), [], new EmptyResult(), controller: new object());

        new NoResponseCompressionAttribute().OnResultExecuting(context);

        Assert.Equal(HttpsCompressionMode.DoNotCompress, feature.Mode);
    }
}
