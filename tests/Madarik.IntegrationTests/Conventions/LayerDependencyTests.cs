// Breaks the build if an inner layer references an outer layer (Domain <- Application <- Infrastructure <- WebUI).
using System.Reflection;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Madarik.Infrastructure.Persistence;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

public sealed class LayerDependencyTests
{
    private static string[] References(Assembly assembly)
        => assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();

    [Fact]
    public void Domain_DependsOnNoOtherLayer()
    {
        var refs = References(typeof(BaseEntity).Assembly);
        Assert.False(refs.Any(r => r.StartsWith("Madarik.", StringComparison.Ordinal)), string.Join(", ", refs));
    }

    [Fact]
    public void Application_DependsOnDomainOnly_AndNotOnAspNetMvcOrIdentity()
    {
        var refs = References(typeof(IAppDbContext).Assembly);
        Assert.False(refs.Contains("Madarik.Infrastructure"), "Application → Infrastructure");
        Assert.False(refs.Contains("Madarik.WebUI"), "Application → WebUI");
        Assert.False(refs.Any(r => r.StartsWith("Microsoft.AspNetCore.Mvc", StringComparison.Ordinal)), "Application → MVC");
        Assert.False(refs.Contains("Microsoft.AspNetCore.Identity.EntityFrameworkCore"), "Application → Identity EF");
    }

    [Fact]
    public void Infrastructure_DoesNotDependOnWebUI()
    {
        var refs = References(typeof(AppDbContext).Assembly);
        Assert.False(refs.Contains("Madarik.WebUI"), "Infrastructure → WebUI");
    }
}
