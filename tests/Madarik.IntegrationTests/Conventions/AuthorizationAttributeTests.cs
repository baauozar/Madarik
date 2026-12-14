using System.Reflection;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The app denies by default (fallback policy). [AllowAnonymous] on a controller class silently overrides [Authorize] on
/// its actions, so a public controller must never contain an action that is meant to require sign-in.
/// </summary>
public sealed class AuthorizationAttributeTests
{
    [Fact]
    public void NoController_CombinesClassAllowAnonymous_WithAnAuthorizedAction()
    {
        var offenders = typeof(MadarikControllerBase).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .Where(t => t.GetCustomAttribute<AllowAnonymousAttribute>(inherit: true) is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttribute<AuthorizeAttribute>() is not null)
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToList();

        Assert.Empty(offenders);
    }

    private static IEnumerable<Type> AreaControllers(string area) => typeof(MadarikControllerBase).Assembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract &&
                    t.Namespace == $"Madarik.WebUI.Areas.{area}.Controllers");

    /// <summary>
    /// Every controller in a workspace area inherits the area base that carries the role check, and nothing inside an
    /// area opts out with [AllowAnonymous] (on the class or on an action).
    /// </summary>
    [Theory]
    [InlineData("Admin", typeof(Madarik.WebUI.Areas.Admin.Controllers.AdminBaseController), "AdminOnly")]
    [InlineData("Instructor", typeof(Madarik.WebUI.Areas.Instructor.Controllers.InstructorBaseController), "InstructorOnly")]
    [InlineData("Student", typeof(Madarik.WebUI.Areas.Student.Controllers.StudentBaseController), "StudentOnly")]
    public void AreaControllers_RequireTheAreaPolicy_AndNeverAllowAnonymous(string area, Type baseType, string policy)
    {
        var attribute = baseType.GetCustomAttribute<AuthorizeAttribute>();
        Assert.Equal(policy, attribute?.Policy);
        Assert.Null(attribute?.Roles);

        var controllers = AreaControllers(area).ToList();
        Assert.NotEmpty(controllers);

        Assert.Empty(controllers.Where(t => !baseType.IsAssignableFrom(t)).Select(t => $"{t.Name} does not inherit {baseType.Name}"));
        Assert.Empty(controllers
            .Where(t => t.GetCustomAttribute<AllowAnonymousAttribute>(inherit: true) is not null ||
                        t.GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null))
            .Select(t => t.Name));
    }

    /// <summary>Access rules are named policies (AppPolicies), never role lists typed into [Authorize(Roles = ...)].</summary>
    [Fact]
    public void NoEndpoint_UsesRawRoleLists()
    {
        var assemblies = new[] { typeof(MadarikControllerBase).Assembly, typeof(Madarik.Infrastructure.Realtime.MadarikNotificationHub).Assembly };
        var withRoles = assemblies.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Concat<MemberInfo>([t])
                .Where(m => m.GetCustomAttributes<AuthorizeAttribute>(inherit: false).Any(a => a.Roles is not null))
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToList();

        Assert.Empty(withRoles);
    }
}
