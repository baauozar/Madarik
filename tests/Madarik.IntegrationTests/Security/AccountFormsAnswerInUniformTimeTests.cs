using System.Diagnostics;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A registered address made a few more database round trips than an unknown one on sign-in and password reset, a
/// timing signal. The anonymous account forms answer no sooner than a fixed floor, which hides those milliseconds.
/// </summary>
public sealed class AccountFormsAnswerInUniformTimeTests
{
    private static ActionExecutingContext Context(int? milliseconds)
    {
        var settings = new Dictionary<string, string?>();
        if (milliseconds is { } ms)
            settings[UniformResponseTimeAttribute.SettingKey] = ms.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();
        var action = new ActionContext(new DefaultHttpContext { RequestServices = services }, new RouteData(), new ActionDescriptor());
        return new ActionExecutingContext(action, [], new Dictionary<string, object?>(), controller: new object());
    }

    [Fact]
    public async Task AFastAnswer_WaitsForTheFloor()
    {
        var context = Context(milliseconds: 150);
        var watch = Stopwatch.StartNew();

        await new UniformResponseTimeAttribute().OnActionExecutionAsync(context,
            () => Task.FromResult(new ActionExecutedContext(context, [], context.Controller)));

        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(140), $"Answered after {watch.Elapsed}.");
    }

    [Theory]
    [InlineData(null, 400)]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(99_999, 5000)]
    public void TheFloor_DefaultsTo400ms_AndStaysWithinBounds(int? configured, int expected)
    {
        var context = Context(configured);
        Assert.Equal(TimeSpan.FromMilliseconds(expected),
            UniformResponseTimeAttribute.FloorFrom(context.HttpContext.RequestServices.GetService<IConfiguration>()));
    }

    /// <summary>Every anonymous form that answers alike for registered and unknown addresses carries the floor.</summary>
    [Theory]
    [InlineData(typeof(AccountController), nameof(AccountController.Login))]
    [InlineData(typeof(RegistrationController), nameof(RegistrationController.Register))]
    [InlineData(typeof(PasswordResetController), nameof(PasswordResetController.ForgotPassword))]
    [InlineData(typeof(PasswordResetController), nameof(PasswordResetController.ResetPassword))]
    [InlineData(typeof(RegistrationController), nameof(RegistrationController.ResendConfirmation))]       // F13
    [InlineData(typeof(AccountSecurityController), nameof(AccountSecurityController.RequestEmailChange))]  // F18
    public void TheAccountForms_CarryTheFloor(Type controller, string action)
        => Assert.Contains(controller.GetMethods().Where(m => m.Name == action && m.GetCustomAttributes(typeof(HttpPostAttribute), true).Length > 0),
            m => m.GetCustomAttributes(typeof(UniformResponseTimeAttribute), true).Length > 0);
}
