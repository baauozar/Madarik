using System.Reflection;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// The human check sits on exactly the forms listed in the security notes: register, resend confirmation, forgot password
/// and contact always, the sign-in post through its own gate, and never on blog comments, the reset-password post or
/// the second-factor posts. On account posts it runs inside [UniformResponseTime]. Changing the list means changing
/// that table and this test together. (The view side, a widget on each of those forms, is checked with the views.)
/// </summary>
public sealed class HumanCheckCoversExactlyTheApprovedFormsTests
{
    private static readonly string[] AlwaysChecked =
    [
        "RegistrationController.Register",
        "RegistrationController.ResendConfirmation",
        "PasswordResetController.ForgotPassword",
        "ContactController.SendMessage",
    ];

    private const string SignInPost = "AccountController.Login";

    private static readonly string[] FormPages =
    [
        "AccountController.Login",
        "RegistrationController.Register",
        "PasswordResetController.ForgotPassword",
        "ContactController.Index",
    ];

    private static readonly string[] NeverChecked =
    [
        "BlogController.PostComment",
        "PasswordResetController.ResetPassword",
        "AccountController.LoginWith2fa",
        "AccountController.LoginWithRecoveryCode",
    ];

    private static IEnumerable<(string Name, MethodInfo Method)> Actions()
        => typeof(MadarikControllerBase).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Select(m => ($"{t.Name}.{m.Name}", m)));

    private static bool IsPost(MethodInfo method) => method.GetCustomAttributes<HttpPostAttribute>().Any();

    [Fact]
    public void TheAlwaysCheckedPosts_CarryRequireHumanCheck()
    {
        var checkedPosts = Actions()
            .Where(a => a.Method.GetCustomAttribute<RequireHumanCheckAttribute>() is { Optional: false })
            .Select(a => a.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(AlwaysChecked.Order(StringComparer.Ordinal), checkedPosts);
        Assert.All(Actions().Where(a => a.Method.GetCustomAttribute<RequireHumanCheckAttribute>() is not null),
            a => Assert.True(IsPost(a.Method), $"{a.Name} checks a GET"));
    }

    [Fact]
    public void TheSignInPost_CarriesTheGate()
    {
        var gated = Actions()
            .Where(a => a.Method.GetCustomAttribute<RequireHumanCheckAttribute>() is { Optional: true })
            .Select(a => a.Name)
            .ToList();

        Assert.Equal([SignInPost], gated);
    }

    [Fact]
    public void OnAccountPosts_TheCheckRunsInsideTheUniformResponseTime()
    {
        var accountPosts = Actions()
            .Where(a => a.Method.GetCustomAttribute<RequireHumanCheckAttribute>() is not null
                        && a.Method.GetCustomAttribute<UniformResponseTimeAttribute>() is not null)
            .ToList();

        Assert.Equal(4, accountPosts.Count);   // register, resend, forgot password, sign-in (contact has no floor)
        Assert.False(typeof(IOrderedFilter).IsAssignableFrom(typeof(UniformResponseTimeAttribute)));   // order 0
        Assert.All(accountPosts, a => Assert.True(a.Method.GetCustomAttribute<RequireHumanCheckAttribute>()!.Order > 0, a.Name));
    }

    /// <summary>
    /// A refusal re-renders the form with the first bound argument that is not a string or a token
    /// (<c>RequireHumanCheckAttribute.FormModel</c>); with two such arguments the page could come back with the wrong one.
    /// </summary>
    [Fact]
    public void CheckedPosts_BindAtMostOneFormObject()
    {
        Assert.All(Actions().Where(a => a.Method.GetCustomAttribute<RequireHumanCheckAttribute>() is not null), a =>
        {
            var objects = a.Method.GetParameters()
                .Where(p => p.ParameterType != typeof(CancellationToken) && p.ParameterType != typeof(string))
                .Select(p => p.Name)
                .ToList();
            Assert.True(objects.Count <= 1, $"{a.Name} binds {string.Join(", ", objects)}: the refusal would pick only the first");
        });
    }

    [Fact]
    public void TheExcludedPosts_DoNotCarryIt()
    {
        var actions = Actions().ToList();
        foreach (var matches in NeverChecked.Select(name => actions.Where(a => a.Name == name).ToList()))
        {
            Assert.NotEmpty(matches);
            Assert.All(matches, a => Assert.Null(a.Method.GetCustomAttribute<RequireHumanCheckAttribute>()));
        }
    }

    // The view side: each checked form holds a <human-check> with the action its post expects, and no other view has one.
    [Theory]
    [InlineData("Views/Account/Register.cshtml", "HumanCheckActions.Register")]
    [InlineData("Views/Account/Login.cshtml", "HumanCheckActions.SignIn")]
    [InlineData("Views/Account/Login.cshtml", "HumanCheckActions.ResendConfirmation")]
    [InlineData("Views/Account/ForgotPassword.cshtml", "HumanCheckActions.AccountRecovery")]
    [InlineData("Views/Contact/Index.cshtml", "HumanCheckActions.Contact")]
    public void EachCheckedForm_RendersItsWidgetWithItsAction(string view, string action)
    {
        var text = File.ReadAllText(Path.Join(RepoPaths.Root, "src", "Madarik.WebUI", view));
        Assert.Contains($"<human-check action=\"@{action}\" />", text);
    }

    [Fact]
    public void NoOtherViewRendersTheWidget_AndTheSignInWidgetIsShownOnlyAfterFailedAttempts()
    {
        var views = Path.Join(RepoPaths.Root, "src", "Madarik.WebUI", "Views");
        var allowed = new[] { "Account/Register.cshtml", "Account/Login.cshtml", "Account/ForgotPassword.cshtml", "Contact/Index.cshtml" };
        var using_ = Directory.EnumerateFiles(views, "*.cshtml", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("<human-check action="))
            .Select(f => Path.GetRelativePath(views, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
        Assert.Equal(allowed.Order(StringComparer.Ordinal), using_);

        var login = File.ReadAllText(Path.Join(views, "Account", "Login.cshtml"));
        var signIn = login.IndexOf("HumanCheckActions.SignIn", StringComparison.Ordinal);
        var guard = login.LastIndexOf("ViewData[AccountController.ShowHumanCheckKey] is true", signIn, StringComparison.Ordinal);
        Assert.True(guard >= 0, "the sign-in widget must sit under the ShowHumanCheckKey flag");
    }

    [Fact]
    public void TheFormPages_AreMarkedForTheWidget_AndNoOtherPage()
    {
        var marked = Actions()
            .Where(a => a.Method.GetCustomAttribute<ShowsHumanCheckAttribute>() is not null)
            .Select(a => a.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(FormPages.Order(StringComparer.Ordinal), marked);
        Assert.All(Actions().Where(a => a.Method.GetCustomAttribute<ShowsHumanCheckAttribute>() is not null),
            a => Assert.NotEmpty(a.Method.GetCustomAttributes<HttpGetAttribute>()));
    }
}
