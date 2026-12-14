using System.Reflection;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The "forms" limiter (20 a minute per student) is for what a person submits. A GET that a script calls on its own
/// (save state, bell, live search) under it used the whole quota in about 20 page views and then refused real posts.
/// </summary>
public sealed class FormsLimiterIsNeverOnAGetTests
{
    // The language link is a GET a person clicks (never a script), and it writes a cookie, so it keeps the limit.
    private static readonly string[] ClickedLinks = ["CultureController.SetCulture"];

    [Fact]
    public void NoGetAction_IsUnderTheFormsLimiter()
    {
        var offenders = new List<string>();
        foreach (var type in typeof(MadarikControllerBase).Assembly.GetTypes()
                     .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract))
        {
            var onClass = type.GetCustomAttributes<EnableRateLimitingAttribute>(inherit: true).Any(a => a.PolicyName == "forms");
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                var verbs = method.GetCustomAttributes().OfType<HttpMethodAttribute>().SelectMany(a => a.HttpMethods).ToList();
                if (verbs.Count == 0 && method.GetCustomAttribute<NonActionAttribute>() is not null) continue;
                if (verbs.Count == 0 && method.ReturnType == typeof(void)) continue;
                var limited = onClass || method.GetCustomAttributes<EnableRateLimitingAttribute>().Any(a => a.PolicyName == "forms");
                var answersGet = verbs.Count == 0 || verbs.Contains("GET", StringComparer.OrdinalIgnoreCase);
                if (limited && answersGet) offenders.Add($"{type.Name}.{method.Name}");
            }
        }

        Assert.Empty(offenders.Except(ClickedLinks));
    }
}
