using System.Reflection;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Coupon codes are guessable by trying: every action that takes one counts against the caller's coupon budget through
/// [CouponAttemptLimit], which reads the bound argument named couponCode. An action taking the code under that name
/// without the attribute, or inside a model the filter cannot see, would be a way around the limit.
/// </summary>
public sealed class CouponCodeActionsAreLimitedTests
{
    private static IEnumerable<(Type Controller, MethodInfo Action)> Actions() => typeof(MadarikControllerBase).Assembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
        .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(m => m.GetCustomAttribute<NonActionAttribute>() is null && !m.IsSpecialName && m.DeclaringType != typeof(object)
                        && typeof(ControllerBase).IsAssignableFrom(m.DeclaringType) && m.DeclaringType!.Assembly == t.Assembly)
            .Select(m => (t, m)));

    private static bool IsCouponCode(string? name)
        => string.Equals(name, CouponAttemptLimitAttribute.ArgumentName, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void EveryActionWithACouponCodeParameter_CarriesCouponAttemptLimit()
    {
        var actions = Actions().Where(a => a.Action.GetParameters().Any(p => IsCouponCode(p.Name))).ToList();
        Assert.NotEmpty(actions);   // the checkout preview and payment

        Assert.Empty(actions
            .Where(a => a.Action.GetCustomAttribute<CouponAttemptLimitAttribute>() is null)
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}"));
        // The filter reads the argument by its exact name.
        Assert.Empty(actions
            .SelectMany(a => a.Action.GetParameters().Where(p => IsCouponCode(p.Name) && p.Name != CouponAttemptLimitAttribute.ArgumentName)
                .Select(p => $"{a.Controller.Name}.{a.Action.Name}({p.Name})")));
    }

    [Fact]
    public void NoAction_BindsACouponCodeInsideAModel()
    {
        var hidden = Actions()
            .SelectMany(a => a.Action.GetParameters()
                .Where(p => p.ParameterType.IsClass && p.ParameterType != typeof(string)
                            && p.ParameterType.GetProperties().Any(prop => IsCouponCode(prop.Name)))
                .Select(p => $"{a.Controller.Name}.{a.Action.Name}({p.ParameterType.Name})"))
            .ToList();

        Assert.Empty(hidden);
    }
}
