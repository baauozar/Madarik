using System.Net;
using System.Net.Http.Headers;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Cross-user access is reported as NotFoundException and answered 404 in every environment. Development used to show
/// the developer exception page (500) for another instructor's course id, because only the non-Development pipeline
/// had UseExceptionHandler.
/// </summary>
public sealed class NotFoundInDevelopmentTests(NotFoundInDevelopmentTests.Site site) : IClassFixture<NotFoundInDevelopmentTests.Site>
{
    private const string UnknownCourseEdit = "/instructor/courses/edit/00000000-0000-7000-8000-000000000000";

    public sealed class Site : SignedInSite
    {
        protected override string EnvironmentName => "Development";

        // The developer's user-secrets load in Development: no seeded accounts or demo catalogue in the test database.
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("Seed:DemoData", "false");
            builder.UseSetting("Seed:AdminEmail", "");
            builder.UseSetting("Seed:AdminPassword", "");
        }
    }

    [Fact]
    public async Task CourseIdTheInstructorDoesNotOwn_IsNotFound_InDevelopment()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);

        var response = await browser.GetAsync(UnknownCourseEdit);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/error/404", response.Headers.Location?.OriginalString);
        var errorPage = await browser.GetAsync("/error/404");
        Assert.Equal(HttpStatusCode.NotFound, errorPage.StatusCode);
    }

    [Fact]
    public async Task CourseIdTheInstructorDoesNotOwn_IsNotFoundProblemDetails_ForJsonInDevelopment()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        using var request = new HttpRequestMessage(HttpMethod.Get, UnknownCourseEdit);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var response = await browser.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("\"status\":404", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealFailure_IsRethrown_SoTheDeveloperPageStillShowsIt()
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance, new NoTempData());
        var middleware = new ExpectedExceptionsInDevelopmentMiddleware(_ => throw new InvalidOperationException("boom"), handler);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(new DefaultHttpContext()));

        Assert.Equal("boom", thrown.Message);
    }

    private sealed class NoTempData : ITempDataDictionaryFactory
    {
        public ITempDataDictionary GetTempData(HttpContext context) => throw new NotSupportedException();
    }
}
