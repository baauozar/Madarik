using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The sign-up page put "Confirm password" about 20px lower than "Password": the password field had a hint under it and
/// the row aligned its fields to the end. Every field now comes from &lt;form-field&gt; in one order (label row, control,
/// then hint and message below), and a row of fields is a subgrid, so a hint never moves its neighbour.
/// </summary>
public sealed class FormFieldsRenderInOneOrderTests(TestSite site) : IClassFixture<TestSite>
{
    private async Task<IDocument> PageAsync(string path)
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync(path);
        return new HtmlParser().ParseDocument(html);
    }

    private static string[] Parts(IElement field)
        => field.Children.Select(c => c.ClassList.FirstOrDefault(n => n.StartsWith("field__", StringComparison.Ordinal)) ?? c.LocalName).ToArray();

    [Fact]
    public async Task SignUp_PasswordAndConfirm_ShareARow_AndBothFieldsHaveTheSameParts()
    {
        var page = await PageAsync("/account/register");
        var password = page.GetElementById("field-Password")!.Closest("[data-field]")!;
        var confirm = page.GetElementById("field-ConfirmPassword")!.Closest("[data-field]")!;

        Assert.Same(password.ParentElement, confirm.ParentElement);
        Assert.Contains("form__row", password.ParentElement!.ClassList);
        Assert.Equal(["field__label", "field__control", "field__below"], Parts(password));
        Assert.Equal(Parts(password), Parts(confirm));

        // The hint sits below the control, before the message; the confirm field has no hint and the same structure.
        var below = password.QuerySelector(".field__below")!;
        Assert.Equal(["field__hint", "field__error"], below.Children.Select(c => c.ClassName!).ToArray());
        Assert.Equal("hint-Password err-Password", page.GetElementById("field-Password")!.GetAttribute("aria-describedby"));
    }

    [Fact]
    public async Task RequiredFields_CarryTheAsteriskInTheLabel_AndPasswordsTheirShowButton()
    {
        var page = await PageAsync("/account/register");

        foreach (var id in new[] { "field-FullName", "field-Email", "field-Password", "field-ConfirmPassword" })
        {
            var label = page.QuerySelector($"label[for='{id}']")!;
            Assert.Equal("field__label", label.ParentElement!.ClassName);
            Assert.NotNull(label.QuerySelector(".field__req"));
        }

        foreach (var id in new[] { "field-Password", "field-ConfirmPassword" })
        {
            var toggle = page.QuerySelector($"[data-reveal-toggle][aria-controls='{id}']");
            Assert.NotNull(toggle);
            Assert.Contains("input-wrap", toggle!.ParentElement!.ClassList);
        }
    }

    [Theory]
    [InlineData("/account/register")]
    [InlineData("/account/register?culture=en")]
    public async Task TheEnglishAndArabicCopiesOfAField_RunInTheirOwnLanguage_OnEitherPage(string path)
    {
        var page = await PageAsync(path);

        Assert.Equal("ltr", page.GetElementById("field-InstructorTitleEn")!.GetAttribute("dir"));
        Assert.Equal("rtl", page.GetElementById("field-InstructorTitleAr")!.GetAttribute("dir"));
        Assert.Equal("ltr", page.GetElementById("textarea-InstructorBioEn")!.GetAttribute("dir"));
        Assert.Equal("rtl", page.GetElementById("textarea-InstructorBioAr")!.GetAttribute("dir"));
        Assert.Equal("500", page.GetElementById("textarea-InstructorBioEn")!.GetAttribute("maxlength"));
    }

    [Fact]
    public async Task SignIn_KeepsTheForgotLinkOnTheLabelRow_AndTheRememberBoxIsAField()
    {
        var page = await PageAsync("/account/login");
        var labelRow = page.QuerySelector("label[for='field-Password']")!.ParentElement!;

        Assert.NotNull(labelRow.QuerySelector("a.text-link"));
        var remember = page.QuerySelector("input[type='checkbox'][name='RememberMe']")!;
        Assert.NotNull(remember.Closest(".field.field--check"));
    }
}
