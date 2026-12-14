using System.Globalization;
using System.Net;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// A posted value that cannot be read ("abc" for a price) is reported by model binding before any attribute runs. Its
/// messages come from the Val_Bind_* keys in the request's language (MvcOptions.ModelBindingMessageProvider), and so does
/// the data-val-number text the browser shows under a numeric field.
/// </summary>
public sealed class ModelBindingMessagesFollowThePageLanguageTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private static Dictionary<string, string> Resx(string file) =>
        RepoPaths.LoadResx(file).GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

    [Theory]
    [InlineData("ar", "SharedResource.ar.resx")]
    [InlineData("en", "SharedResource.en.resx")]
    public async Task NonNumberPostedToANumericField_IsReportedInThePageLanguage(string culture, string resx)
    {
        var text = Resx(resx);
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var form = await browser.GetStringAsync($"/instructor/courses/create?culture={culture}");

        var response = await browser.PostAsync($"/instructor/courses/create?culture={culture}", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["TitleEn"] = "Numbers course",
            ["TitleAr"] = "دورة الأرقام",
            ["Price"] = "abc",
            ["TotalDurationMinutes"] = "60"
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(string.Format(CultureInfo.InvariantCulture, text["Val_Bind_AttemptedValueIsInvalid"], "abc", text["Field_Price"]), html, StringComparison.Ordinal);
        Assert.DoesNotContain("The value 'abc' is not valid", html, StringComparison.Ordinal); // the framework's English text
    }

    public sealed class NumberForm
    {
        public decimal Price { get; set; }
    }

    [Theory]
    [InlineData("ar", "SharedResource.ar.resx")]
    [InlineData("en", "SharedResource.en.resx")]
    public void RenderedNumericInput_CarriesDataValNumber_InThePageLanguage(string culture, string resx)
    {
        var text = Resx(resx);
        using var scope = site.Services.CreateScope();
        var services = scope.ServiceProvider;
        var metadata = services.GetRequiredService<IModelMetadataProvider>();
        var http = new DefaultHttpContext { RequestServices = services };
        var viewContext = new ViewContext(
            new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new NoView(),
            new ViewDataDictionary<NumberForm>(metadata, new ModelStateDictionary()) { Model = new NumberForm() },
            services.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http),
            TextWriter.Null,
            new HtmlHelperOptions());
        var explorer = metadata.GetModelExplorerForType(typeof(NumberForm), new NumberForm()).GetExplorerForProperty(nameof(NumberForm.Price));

        var (ui, current) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var input = services.GetRequiredService<IHtmlGenerator>()
                .GenerateTextBox(viewContext, explorer, nameof(NumberForm.Price), 10m, format: null, htmlAttributes: null);

            Assert.Equal(string.Format(CultureInfo.InvariantCulture, text["Val_Bind_ValueMustBeANumber"], text["Field_Price"]), input.Attributes["data-val-number"]);
        }
        finally
        {
            (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, current);
        }
    }

    [Fact]
    public void EveryBindingMessage_ComesFromASharedResourceKey()
    {
        var ar = Resx("SharedResource.ar.resx");
        var messages = site.Services.GetRequiredService<IModelMetadataProvider>()
            .GetMetadataForType(typeof(NumberForm)).ModelBindingMessageProvider;

        var (ui, current) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("ar");
        try
        {
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_MissingBindRequiredValue"], "X"), messages.MissingBindRequiredValueAccessor("X"));
            Assert.Equal(ar["Val_Bind_MissingKeyOrValue"], messages.MissingKeyOrValueAccessor());
            Assert.Equal(ar["Val_Bind_MissingRequestBodyRequiredValue"], messages.MissingRequestBodyRequiredValueAccessor());
            Assert.Equal(ar["Val_Bind_ValueMustNotBeNull"], messages.ValueMustNotBeNullAccessor("null"));
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_AttemptedValueIsInvalid"], "v", "X"), messages.AttemptedValueIsInvalidAccessor("v", "X"));
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_NonPropertyAttemptedValueIsInvalid"], "v"), messages.NonPropertyAttemptedValueIsInvalidAccessor("v"));
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_UnknownValueIsInvalid"], "X"), messages.UnknownValueIsInvalidAccessor("X"));
            Assert.Equal(ar["Val_Bind_NonPropertyUnknownValueIsInvalid"], messages.NonPropertyUnknownValueIsInvalidAccessor());
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_ValueIsInvalid"], "v"), messages.ValueIsInvalidAccessor("v"));
            Assert.Equal(string.Format(CultureInfo.InvariantCulture, ar["Val_Bind_ValueMustBeANumber"], "X"), messages.ValueMustBeANumberAccessor("X"));
            Assert.Equal(ar["Val_Bind_NonPropertyValueMustBeANumber"], messages.NonPropertyValueMustBeANumberAccessor());
        }
        finally
        {
            (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, current);
        }
    }

    private sealed class NoView : IView
    {
        public string Path => "none";

        public Task RenderAsync(ViewContext context) => Task.CompletedTask;
    }
}
