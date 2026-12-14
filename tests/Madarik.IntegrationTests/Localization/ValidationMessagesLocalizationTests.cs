using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Areas.Admin.Models;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models.Account;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Form validation messages follow the page language (WP12): every data annotation message is a SharedResource key, the
/// running site (Program.cs wiring) turns it into Arabic on an Arabic page, and the forms ask for the same password length
/// as Identity.
/// </summary>
public sealed class ValidationMessagesLocalizationTests(ValidationMessagesLocalizationTests.Site site)
    : IClassFixture<ValidationMessagesLocalizationTests.Site>
{
    public sealed class Site : TestSite;

    private static Dictionary<string, string> Resx(string file) =>
        RepoPaths.LoadResx(file).GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

    private static IEnumerable<(Type Type, PropertyInfo Property, ValidationAttribute Attribute)> ViewModelAttributes() =>
        typeof(LoginViewModel).Assembly.GetTypes()
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .SelectMany(p => p.GetCustomAttributes<ValidationAttribute>(inherit: true).Select(a => (t, p, a))));

    [Fact]
    public void EveryViewModelValidationMessage_IsAResourceKeyInBothLanguages()
    {
        var en = Resx("SharedResource.en.resx");
        var ar = Resx("SharedResource.ar.resx");
        var all = ViewModelAttributes().ToList();
        Assert.NotEmpty(all);

        // Written messages must be keys; attributes without one get the generic key, which must exist too.
        var missing = all
            .Select(x => (x.Type, x.Property, Key: LocalizedValidationMetadataProvider.MessageKeyFor(x.Attribute)))
            .Where(x => x.Key is not null && (!en.ContainsKey(x.Key) || !ar.ContainsKey(x.Key)))
            .Select(x => $"{x.Type.Name}.{x.Property.Name}: {x.Key}")
            .Distinct()
            .ToList();
        Assert.Empty(missing);

        // A property named in a message ({0}) has its Field_ key in both languages on the account and profile forms.
        Type[] userForms = [typeof(LoginViewModel), typeof(RegisterViewModel), typeof(ForgotPasswordViewModel), typeof(ResetPasswordViewModel),
            typeof(ChangePasswordViewModel)];
        var unnamed = all.Where(x => userForms.Contains(x.Type))
            .Select(x => "Field_" + x.Property.Name)
            .Where(k => k != "Field_Token" && (!en.ContainsKey(k) || !ar.ContainsKey(k)))
            .Distinct()
            .ToList();
        Assert.Empty(unnamed);

        // Every message on the account and profile forms is written out (no generic fallback, no English default).
        Assert.All(all.Where(x => userForms.Contains(x.Type) && x.Attribute.GetType() != typeof(DataTypeAttribute)),
            x => Assert.False(string.IsNullOrEmpty(x.Attribute.ErrorMessage), $"{x.Type.Name}.{x.Property.Name}"));
    }

    [Fact]
    public void PasswordMinimumLength_IsTheSameInFormsAndIdentity()
    {
        var identity = site.Services.GetRequiredService<IOptions<IdentityOptions>>().Value;

        var register = typeof(RegisterViewModel).GetProperty(nameof(RegisterViewModel.Password))!.GetCustomAttribute<MinLengthAttribute>()!;
        var reset = typeof(ResetPasswordViewModel).GetProperty(nameof(ResetPasswordViewModel.NewPassword))!.GetCustomAttribute<MinLengthAttribute>()!;
        var change = typeof(ChangePasswordViewModel).GetProperty(nameof(ChangePasswordViewModel.NewPassword))!.GetCustomAttribute<StringLengthAttribute>()!;

        Assert.Equal(PasswordRules.MinLength, identity.Password.RequiredLength);
        Assert.Equal(identity.Password.RequiredLength, register.Length);
        Assert.Equal(identity.Password.RequiredLength, reset.Length);
        Assert.Equal(identity.Password.RequiredLength, change.MinimumLength);
    }

    private Dictionary<string, string[]> ValidateIn(string culture, object model)
    {
        var previous = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            using var scope = site.Services.CreateScope();
            var actionContext = new ActionContext(new DefaultHttpContext { RequestServices = scope.ServiceProvider }, new RouteData(), new ActionDescriptor());
            scope.ServiceProvider.GetRequiredService<IObjectModelValidator>().Validate(actionContext, null, string.Empty, model);
            return actionContext.ModelState.Where(e => e.Value!.Errors.Count > 0)
                .ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x => x.ErrorMessage).ToArray());
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = previous;
        }
    }

    [Fact]
    public void LoginErrors_AreArabicInArabicUi()
    {
        var ar = Resx("SharedResource.ar.resx");

        var errors = ValidateIn("ar", new LoginViewModel { Email = "not-an-email" });

        Assert.Equal([ar["Val_Email"]], errors["Email"]);
        Assert.Equal([ar["Val_PasswordRequired"]], errors["Password"]);
    }

    [Fact]
    public void RegisterErrors_NameTheFieldAndTheNumberInTheUiLanguage()
    {
        var ar = Resx("SharedResource.ar.resx");
        var en = Resx("SharedResource.en.resx");
        var model = new RegisterViewModel { FullName = new string('a', 101), Email = "a@b.test", Password = "short", ConfirmPassword = "other" };

        var arabic = ValidateIn("ar", model);
        var english = ValidateIn("en", model);

        Assert.Equal([ar["Val_FullNameRequired"]], arabic["FullName"]);
        Assert.Equal([string.Format(CultureInfo.InvariantCulture, ar["Val_PasswordMinLength"], ar["Field_Password"], PasswordRules.MinLength)], arabic["Password"]);
        Assert.Equal([ar["Val_PasswordsMatch"]], arabic["ConfirmPassword"]);
        Assert.Equal([string.Format(CultureInfo.InvariantCulture, en["Val_PasswordMinLength"], en["Field_Password"], PasswordRules.MinLength)], english["Password"]);
    }

    [Fact]
    public void AnAttributeWithoutAMessage_GetsTheGenericKeyAndTheFieldName()
    {
        var ar = Resx("SharedResource.ar.resx");

        var errors = ValidateIn("ar", new AdminCreateInstructorViewModel { FullNameEn = "", FullNameAr = "أ", TitleEn = "T", TitleAr = "ت", BioSummaryEn = "b", BioSummaryAr = "ن" });

        Assert.Equal([string.Format(CultureInfo.InvariantCulture, ar["Val_Required"], ar["Field_FullNameEn"])], errors["FullNameEn"]);
    }

    public static TheoryData<ValidationAttribute, string> GenericKeys => new()
    {
        { new UrlAttribute(), "Val_Url" },
        { new RangeAttribute(1, 5), "Val_Range" },
        { new RegularExpressionAttribute("^a$"), "Val_Regex" },
        { new CompareAttribute("Other"), "Val_Compare" },
        { new CompareAttribute("Other") { ErrorMessage = "Val_PasswordsMatch" }, "Val_PasswordsMatch" },
    };

    [Theory]
    [MemberData(nameof(GenericKeys))]
    public void UrlRangeRegexAndCompare_WithoutAMessage_UseTheirGenericKey(ValidationAttribute attribute, string key)
    {
        Assert.Equal(key, LocalizedValidationMetadataProvider.MessageKeyFor(attribute));
        Assert.True(Resx("SharedResource.en.resx").ContainsKey(key));
        Assert.True(Resx("SharedResource.ar.resx").ContainsKey(key));
    }

    public sealed class GenericRulesForm
    {
        [Url]
        public string? Website { get; set; }

        [Range(1, 5)]
        public int Rating { get; set; }

        [RegularExpression("^[a-z]+$")]
        public string? Handle { get; set; }

        public string? Code { get; set; }

        [Compare(nameof(Code))]
        public string? CodeAgain { get; set; }
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void UrlRangeRegexAndCompare_ShowTheLocalizedMessageWithTheirNumbersAndFields(string culture)
    {
        var text = Resx($"SharedResource.{culture}.resx");
        string Format(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, text[key], args);
        // A property is named by its Field_ key when one exists, otherwise by the property name.
        string Field(string property) => text.TryGetValue("Field_" + property, out var name) ? name : property;

        var errors = ValidateIn(culture, new GenericRulesForm { Website = "not a link", Rating = 9, Handle = "A1", Code = "x", CodeAgain = "y" });

        Assert.Equal([Format("Val_Url", Field("Website"))], errors["Website"]);
        Assert.Equal([Format("Val_Range", Field("Rating"), 1, 5)], errors["Rating"]);
        Assert.Equal([Format("Val_Regex", Field("Handle"))], errors["Handle"]);
        Assert.Equal([Format("Val_Compare", Field("CodeAgain"), Field("Code"))], errors["CodeAgain"]);
    }
}
