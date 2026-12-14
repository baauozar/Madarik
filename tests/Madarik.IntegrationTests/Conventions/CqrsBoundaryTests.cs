// Architecture guards: no IAppDbContext in controllers, a validator for every command.
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

public sealed class CqrsBoundaryTests
{
    /// <summary>
    /// Architecture guard: controllers talk to Application through ISender only.
    /// Exception: the Identity and infrastructure boundaries (account, sitemap, health check).
    /// </summary>
    [Fact]
    public void Controllers_DoNotInjectAppDbContext_ExceptInfrastructureBoundary()
    {
        // Reflection over constructor and action parameters (including [FromServices]), whatever the parameter is called.
        // The previous version matched the literal text "IAppDbContext dbContext", so "IAppDbContext db" slipped through.
        string[] allowed = ["SeoSitemapController", "SystemSeoAndHealthController"];
        var dbTypes = new[] { typeof(Madarik.Application.Common.Interfaces.IAppDbContext), typeof(Madarik.Infrastructure.Persistence.AppDbContext) };

        var offenders = typeof(Madarik.WebUI.Controllers.MadarikControllerBase).Assembly.GetTypes()
            .Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t) && !t.IsAbstract && !allowed.Contains(t.Name))
            .Where(t => t.GetConstructors().SelectMany(c => c.GetParameters())
                .Concat(t.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly)
                    .SelectMany(m => m.GetParameters()))
                .Any(p => dbTypes.Contains(p.ParameterType)))
            .Select(t => t.Name)
            .ToList();

        Assert.Equal(string.Empty, string.Join(", ", offenders));
    }
}

public sealed class ValidationCoverageTests
{
    /// <summary>Every Command in the Application layer has at least one FluentValidation validator.</summary>
    [Fact]
    public void EveryCommand_HasAValidator()
    {
        var assembly = typeof(Madarik.Application.Common.Interfaces.IAppDbContext).Assembly;
        var validated = assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b &&
                        b.GetGenericTypeDefinition() == typeof(FluentValidation.AbstractValidator<>))
            .Select(t => t.BaseType!.GetGenericArguments()[0])
            .ToHashSet();

        var missing = assembly.GetTypes()
            .Where(t => !t.IsAbstract && t.Name.EndsWith("Command", StringComparison.Ordinal) &&
                        t.GetInterfaces().Any(i => i.Name.StartsWith("ICommand", StringComparison.Ordinal)))
            .Where(t => !validated.Contains(t))
            // a command with no inputs needs no validator
            .Where(t => t.GetProperties().Length > 0)
            .Select(t => t.Name)
            .OrderBy(n => n)
            .ToList();

        Assert.Equal(string.Empty, string.Join(", ", missing));
    }
}
