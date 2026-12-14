using System.Diagnostics;
using System.Text.Encodings.Web;
using Madarik.Application.Common.Exceptions;
using Madarik.WebUI.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A refused command behind a dialog form (Create on a list page) was re-rendered into the list's Index view with the
/// small form model: the view threw, and a validation message became a 500. The filter now renders a view only when its
/// @model takes the posted model, and otherwise goes back with the message.
/// </summary>
public sealed class ValidationFilterRendersOnlyMatchingViewsTests
{
    public sealed class ListPage : RazorPage<IReadOnlyList<string>>
    {
        public override Task ExecuteAsync() => Task.CompletedTask;
    }

    public sealed class FormPage : RazorPage<DialogForm>
    {
        public override Task ExecuteAsync() => Task.CompletedTask;
    }

    public sealed class DialogForm
    {
        public string Name { get; set; } = "";
    }

    private sealed class OneView(IRazorPage page) : ICompositeViewEngine
    {
        public IReadOnlyList<IViewEngine> ViewEngines => [];

        public ViewEngineResult FindView(ActionContext context, string viewName, bool isMainPage)
            => ViewEngineResult.Found(viewName, new RazorView(new NoRazorEngine(), new NoActivator(), [], page, HtmlEncoder.Default, new DiagnosticListener("test")));

        public ViewEngineResult GetView(string? executingFilePath, string viewPath, bool isMainPage) => ViewEngineResult.NotFound(viewPath, []);
    }

    private sealed class NoRazorEngine : IRazorViewEngine
    {
        public RazorPageResult FindPage(ActionContext context, string pageName) => throw new NotSupportedException();
        public RazorPageResult GetPage(string executingFilePath, string pagePath) => throw new NotSupportedException();
        public string? GetAbsolutePath(string? executingFilePath, string? pagePath) => pagePath;
        public ViewEngineResult FindView(ActionContext context, string viewName, bool isMainPage) => throw new NotSupportedException();
        public ViewEngineResult GetView(string? executingFilePath, string viewPath, bool isMainPage) => throw new NotSupportedException();
    }

    private sealed class NoActivator : IRazorPageActivator
    {
        public void Activate(IRazorPage page, ViewContext context) { }
    }

    private sealed class NoTempData : ITempDataDictionaryFactory
    {
        public ITempDataDictionary GetTempData(HttpContext context) => new TempDataDictionary(context, new NoTempDataProvider());
    }

    private sealed class NoTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed class Production : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static IActionResult? RefusedCreate(IRazorPage indexView)
    {
        var filter = new ValidationExceptionFilter(new EmptyModelMetadataProvider(), new NoTempData(), new OneView(indexView),
            new Production(), NullLogger<ValidationExceptionFilter>.Instance);
        var http = new DefaultHttpContext();
        http.Request.Method = HttpMethods.Post;
        var route = new RouteData();
        route.Values["action"] = "Create";
        var action = new ActionContext(http, route, new ActionDescriptor());

        var executing = new ActionExecutingContext(action, [], new Dictionary<string, object?> { ["model"] = new DialogForm() }, controller: null!);
        filter.OnActionExecuting(executing);

        var executed = new ActionExecutedContext(action, [], controller: null!)
        {
            Exception = new ValidationException([new FluentValidation.Results.ValidationFailure("Name", "Name is too short.")]),
        };
        filter.OnActionExecuted(executed);
        Assert.True(executed.ExceptionHandled);
        return executed.Result;
    }

    [Fact]
    public void AViewWhoseModelIsTheList_IsNotRenderedWithTheFormModel()
        => Assert.IsNotType<ViewResult>(RefusedCreate(new ListPage()));

    [Fact]
    public void AViewWhoseModelIsTheForm_IsRenderedWithTheErrors()
        => Assert.IsType<ViewResult>(RefusedCreate(new FormPage()));
}
