using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Seeding;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI;
using Madarik.WebUI.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The admin activity and audit tables showed «Login.Success», «ApplicationUser (#ff2d46a2-1533-…)», the whole
/// user-agent header and the email where the person's name belongs; the Arabic enrollment list read «Demo Student»; and
/// a 404 on a ?culture=ar address came back in English with a trace id nobody needs.
/// </summary>
public sealed class AdminLogsNameThePersonAndTheActionTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string ChromeOnWindows =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/159.0.8154.6 Safari/537.36";

    private T InArabic<T>(Func<IStringLocalizer, T> read)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("ar");
        try { return read(site.Services.GetRequiredService<IStringLocalizer<SharedResource>>()); }
        finally { CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = previous; }
    }

    [Theory]
    [InlineData(ChromeOnWindows, "Chrome · Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge · Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari · iOS")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14.5; rv:133.0) Gecko/20100101 Firefox/133.0", "Firefox · macOS")]
    [InlineData("", "—")]
    [InlineData(null, "—")]
    [InlineData("   ", "—")]
    [InlineData("Googlebot/2.1", "—")]
    [InlineData("PostmanRuntime/7.0", "—")]
    public void UserAgent_ReadsAsBrowserAndSystem(string? userAgent, string expected) =>
        Assert.Equal(expected, UserAgentSummary.Describe(userAgent));

    [Theory]
    [InlineData("Login.Failed", "badge badge--bad")]
    [InlineData("Course.Deleted", "badge badge--bad")]
    [InlineData("Account.Registered", "badge badge--ok")]
    [InlineData("Course.Created", "badge badge--ok")]
    [InlineData("Course.Updated", "badge badge--wait")]
    [InlineData("CourseStatusChanged", "badge badge--wait")]
    [InlineData("Account.RegisteredByAdmin", "badge badge--muted")]
    [InlineData("Report.UnknownFormat", "badge badge--muted")]
    public void Tone_ComesFromKnownNamesAndSuffixes_NeverFromAPartOfTheName(string action, string expected) =>
        Assert.Equal(expected, AuditDisplay.Tone(action));

    [Fact]
    public void Codes_ReadAsArabicWords()
    {
        var (action, twoFactor, entity, unknown) = InArabic(l => (
            AuditDisplay.Action("Login.Success", l),
            AuditDisplay.Action("TwoFactor.Enabled", l),
            AuditDisplay.Entity("ApplicationUser", l),
            AuditDisplay.Entity("SomethingNew", l)));

        Assert.Equal("دخول ناجح", action);
        Assert.Equal("تفعيل التحقق بخطوتين", twoFactor);
        Assert.Equal("حساب", entity);
        Assert.Equal("SomethingNew", unknown);
    }

    /// <summary>The name clean-up's rows (SEC-04) read as words, and its row count takes the Arabic counted form.</summary>
    [Fact]
    public void NameCleanupRows_ReadAsWords_AndTheRowCountIsCounted()
    {
        var arabic = InArabic(l => (
            Marker: AuditDisplay.Action(PersonNameBidiCleanup.MarkerAction, l),
            Certificate: AuditDisplay.Action(PersonNameBidiCleanup.CertificateNameAction, l),
            Entity: AuditDisplay.Entity(PersonNameBidiCleanup.MarkerTarget, l),
            One: AuditDisplay.Details("1 rows changed", l),
            Two: AuditDisplay.Details("2 rows changed", l),
            Five: AuditDisplay.Details("5 rows changed", l),
            Eleven: AuditDisplay.Details("11 rows changed", l),
            Hundred: AuditDisplay.Details("100 rows changed", l)));

        Assert.Equal("تنظيف الأسماء من محارف الاتجاه الخفية", arabic.Marker);
        Assert.Equal("تنظيف اسم الشهادة من محارف الاتجاه الخفية", arabic.Certificate);
        Assert.Equal("النظام", arabic.Entity);
        Assert.Equal("تغيّر سجل واحد", arabic.One);
        Assert.Equal("تغيّر سجلان", arabic.Two);
        Assert.Equal("تغيّرت 5 سجلات", arabic.Five);
        Assert.Equal("تغيّر 11 سجلاً", arabic.Eleven);
        Assert.Equal("تغيّر 100 سجل", arabic.Hundred);

        var l = site.Services.GetRequiredService<IStringLocalizer<SharedResource>>();
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("en");
        try
        {
            Assert.Equal("Hidden direction characters removed from names", AuditDisplay.Action(PersonNameBidiCleanup.MarkerAction, l));
            Assert.Equal("1 record changed", AuditDisplay.Details("1 rows changed", l));
            Assert.Equal("7 records changed", AuditDisplay.Details("7 rows changed", l));
        }
        finally { CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void SignInRow_ShowsTheDevice_NotTheHeader_AndOwnAccountIsNotRepeated()
    {
        Assert.Equal("Chrome · Windows", AuditDisplay.SignIn($"Signed in (Admin, Student) · {ChromeOnWindows}"));
        Assert.Null(AuditDisplay.SignIn("Title: a → b"));
        Assert.True(AuditDisplay.IsOwnAccount("ApplicationUser", "u-1", "u-1"));
        Assert.False(AuditDisplay.IsOwnAccount("ApplicationUser", "u-2", "u-1"));
        Assert.False(AuditDisplay.IsOwnAccount("Course", "u-1", "u-1"));
    }

    [Fact]
    public void Name_PrefersThePageLanguage_ThenTheOther()
    {
        Assert.Equal("سارة", PersonName.Pick("Sara", "سارة", preferArabic: true));
        Assert.Equal("Sara", PersonName.Pick("Sara", "", preferArabic: true));
        Assert.Equal("Sara", PersonName.Pick(" Sara ", null, preferArabic: false));
        Assert.Null(PersonName.Pick(null, " ", preferArabic: false));
    }

    [Fact]
    public void SignInDetails_StayWholeInTheAuditSummary_OtherDetailsAreCut()
    {
        var signIn = $"Signed in (Admin, Instructor, Student) · {ChromeOnWindows}{new string('x', 120)}";
        Assert.True(signIn.Length > GetAdminAuditLogsQueryHandler.DetailsSummaryLength);
        Assert.Equal(signIn, GetAdminAuditLogsQueryHandler.Summarise(signIn));
        Assert.Equal("Chrome · Windows", AuditDisplay.SignIn(GetAdminAuditLogsQueryHandler.Summarise(signIn)));

        var other = new string('a', 300);
        Assert.Equal(new string('a', GetAdminAuditLogsQueryHandler.DetailsSummaryLength) + "…", GetAdminAuditLogsQueryHandler.Summarise(other));
    }

    /// <summary>An admin named in both languages, and one row they wrote about a course.</summary>
    private async Task<(HttpClient Admin, string AdminEmail, Guid CourseId)> AdminWithALogRowAsync()
    {
        var adminId = await site.CreateUserAsync("Sara Nasser", "سارة ناصر");
        var email = await site.EmailOfAsync(adminId);
        var courseId = Guid.NewGuid();
        var now = site.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        await site.WithDbAsync(db =>
        {
            db.AdminAuditLogs.Add(new AdminAuditLog(adminId, email, "Course.Updated", "Course", courseId.ToString(),
                "Title: أساسيات البيانات → البيانات للمبتدئين", "203.0.113.9", now.AddSeconds(-1)));
            db.AdminAuditLogs.Add(new AdminAuditLog(adminId, email, "Login.Success", "ApplicationUser", adminId,
                "Signed in (Admin) · Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36",
                "203.0.113.9", now.AddSeconds(-2)));
            return db.SaveChangesAsync();
        });
        return (site.BrowserWithAccountClaims(adminId, AppRoles.Admin), email, courseId);
    }

    [Fact]
    public async Task AuditPage_InArabic_PrintsTheNameAndTheLabels_NotTheCodes()
    {
        var (admin, email, courseId) = await AdminWithALogRowAsync();
        using (admin)
        {
            var html = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/auditandfinance?culture=ar"));

            Assert.Contains("سارة ناصر", html, StringComparison.Ordinal);
            Assert.Contains("دخول ناجح", html, StringComparison.Ordinal);
            Assert.DoesNotContain(">Login.Success<", html, StringComparison.Ordinal);
            Assert.DoesNotContain($"Course (#{courseId}", html, StringComparison.Ordinal);
            Assert.Contains($"title=\"{courseId}\">{InArabic(l => AuditDisplay.Entity("Course", l))}</span>", html, StringComparison.Ordinal);
            // Details can hold Arabic titles: the direction follows the text, not a forced LTR.
            Assert.Contains("<bdi dir=\"auto\"><bdi dir=\"ltr\" class=\"latin\">Title</bdi>: أساسيات البيانات → البيانات للمبتدئين</bdi>", html, StringComparison.Ordinal);
            Assert.Contains(">Chrome · Windows</td>", html, StringComparison.Ordinal);
            // The sessions table (the admin's own session) names the person and keeps the email underneath.
            Assert.Matches($"<span class=\"dot dot--(ok|wait)\" aria-hidden=\"true\"></span><b class=\"session-name\">سارة ناصر</b>\\s*<p class=\"sub sub--email\"><bdi dir=\"ltr\">{Regex.Escape(email)}</bdi></p>", html);
        }
    }

    [Fact]
    public async Task ActivityPage_InArabic_PrintsTheName_AndItsFiltersReadAsWords()
    {
        var (admin, email, _) = await AdminWithALogRowAsync();
        using (admin)
        {
            var html = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/activity?culture=ar"));

            Assert.Matches($">سارة ناصر</a>\\s*<p class=\"sub sub--email\"><bdi dir=\"ltr\">{Regex.Escape(email)}</bdi></p>", html);
            Assert.Contains("<bdi dir=\"auto\"><bdi dir=\"ltr\" class=\"latin\">Title</bdi>: أساسيات البيانات → البيانات للمبتدئين</bdi>", html, StringComparison.Ordinal);
            Assert.Matches("<option value=\"Login.Success\"[^>]*>دخول ناجح</option>", html);
            Assert.Matches("<option value=\"ApplicationUser\"[^>]*>حساب</option>", html);
            Assert.DoesNotContain(">Login.Success<", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DemoEnrollment_CarriesTheArabicName()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Seed_{Guid.NewGuid():N}").Options);
        var student = new DemoAccount("student-1", "student@madarik.test", "Demo Student", "طالب تجريبي");
        await DatabaseSeeder.SeedDemoContentAsync(db, new DemoAccounts(null, student, []), TestClock.NowUtc);

        var enrollments = await db.Enrollments.Where(e => e.StudentUserId == "student-1").ToListAsync();
        Assert.NotEmpty(enrollments);
        Assert.All(enrollments, e => Assert.Equal("طالب تجريبي", e.StudentDisplayNameAr));
        Assert.All(enrollments, e => Assert.Equal("Demo Student", e.StudentDisplayNameEn));
    }

    /// <summary>
    /// The structured-data block reaches the browser as a real script element: the tag helpers once wrote its type as
    /// «ld&#x2B;json», and a Razor «!» opt-out must never leak into the HTML as «&lt;!script».
    /// </summary>
    [Fact]
    public async Task HomePage_WritesTheStructuredDataBlockAsTyped()
    {
        var response = await site.CreateClient().GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<script type=\"application/ld+json\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<!script", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ld&#x2B;json", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingPage_OnAnArabicAddress_AnswersInArabic_WithoutATraceBox()
    {
        var response = await site.CreateClient().GetAsync("/no-such-page-here?culture=ar");
        var html = System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("lang=\"ar\"", html);
        Assert.Contains("الصفحة غير موجودة", html);
        Assert.DoesNotContain("errorTraceIdValue", html);
        Assert.DoesNotContain("HTTP 404", html);
    }

    [Fact]
    public async Task SecurityPage_StaysInTheDashboard_AndTheStatusChipSaysAWordInThePageLanguage()
    {
        var adminId = await site.CreateUserAsync("Sara Nasser", "سارة ناصر");
        var email = await site.EmailOfAsync(adminId);
        using var admin = site.Browser(adminId, AppRoles.Admin);

        var html = System.Net.WebUtility.HtmlDecode(await admin.GetStringAsync("/account/security?culture=ar"));

        // The dashboard shell (sidebar and its sign-out) around the page, not the public layout.
        Assert.Contains("id=\"sidebar\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"{email}</p>", html, StringComparison.Ordinal);
        // The admin status chip reads its words from the page (shell.js shows one of them); the figures stay in the tooltip.
        var chip = Regex.Match(html, "<a[^>]*data-telemetry[^>]*>");
        Assert.True(chip.Success, "no status chip on the admin's dashboard");
        foreach (var (attribute, key) in new[] { ("data-ok-label", "Dash_TelemetryOk"), ("data-slow-label", "Dash_TelemetrySlow"), ("data-offline-label", "Dash_TelemetryOffline") })
            Assert.Contains($"{attribute}=\"{InArabic(l => l[key].Value)}\"", chip.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every script that fills the status chip takes its words from the chip's data-*-label attributes, never a technical
    /// prefix such as «SQL: 12 ms» (an invariant over all of Scripts, whichever file holds the chip).
    /// </summary>
    [Fact]
    public void StatusChipScripts_ShowTheLabelsFromThePage()
    {
        var chipScripts = Directory.EnumerateFiles(RepoPaths.WebUi("Scripts"), "*.js", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Where(js => js.Contains("[data-telemetry]", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(chipScripts);
        Assert.All(chipScripts, js =>
        {
            Assert.Contains("dataset.okLabel", js, StringComparison.Ordinal);
            Assert.DoesNotContain("`SQL: ", js, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// Chrome draws a placeholder's final «ي» without its dots in the site font («ابحث فى الدورات») while the same text
    /// typed in the field is right, so Arabic placeholders avoid words that end in «ي».
    /// </summary>
    [Fact]
    public void ArabicPlaceholders_HaveNoWordEndingInYa()
    {
        var web = Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI");
        var keys = Directory.EnumerateFiles(web, "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.Combine("bin", ""), StringComparison.Ordinal) && !f.Contains(Path.Combine("obj", ""), StringComparison.Ordinal))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"placeholder=""@L\[""(\w+)""\]""").Select(m => m.Groups[1].Value))
            .ToHashSet();
        var arabic = System.Xml.Linq.XDocument.Load(Path.Combine(web, "Resources", "SharedResource.ar.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

        Assert.NotEmpty(keys);
        var bad = keys.Where(k => arabic.TryGetValue(k, out var v) && System.Text.RegularExpressions.Regex.IsMatch(v, @"ي(\s|…|$)")).ToList();
        Assert.Empty(bad);
    }

    [Fact]
    public void SessionsTable_ShowsThePage_NotTheBackgroundEndpoint()
    {
        var beat = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        beat.Request.Method = "POST";
        beat.Request.Scheme = "https";
        beat.Request.Host = new Microsoft.AspNetCore.Http.HostString("madarik.test");
        beat.Request.Path = "/student/classroom/heartbeat";
        beat.Request.Headers.Referer = "https://madarik.test/student/classroom/web-application-security-owasp";
        Assert.Equal("/student/classroom/web-application-security-owasp", Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(beat));

        var page = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        page.Request.Method = "GET";
        page.Request.Path = "/student/notes";
        page.Request.Headers.Accept = "text/html";
        page.Request.Headers.Referer = "https://elsewhere.test/x";
        Assert.Equal("/student/notes", Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(page));
    }

    [Fact]
    public void SessionsTable_RefusesARefererOnAnotherScheme()
    {
        var beat = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        beat.Request.Method = "POST";
        beat.Request.Scheme = "https";
        beat.Request.Host = new Microsoft.AspNetCore.Http.HostString("madarik.test");
        beat.Request.Path = "/student/classroom/heartbeat";
        beat.Request.Headers.Referer = "http://madarik.test/student/notes";
        Assert.Equal("/student/classroom/heartbeat", Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(beat));

        beat.Request.Headers.Referer = "https://madarik.test:8443/student/notes";
        Assert.Equal("/student/classroom/heartbeat", Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(beat));
    }

    [Fact]
    public void SessionsTable_CapsAnOverLongPath()
    {
        const int max = Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.MaxPageShownLength;
        var longPath = "/" + new string('a', 5000);

        var beat = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        beat.Request.Method = "POST";
        beat.Request.Scheme = "https";
        beat.Request.Host = new Microsoft.AspNetCore.Http.HostString("madarik.test");
        beat.Request.Path = "/student/classroom/heartbeat";
        beat.Request.Headers.Referer = "https://madarik.test" + longPath;
        var fromReferer = Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(beat);
        Assert.Equal(max, fromReferer.Length);
        Assert.EndsWith("…", fromReferer, StringComparison.Ordinal);

        var page = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        page.Request.Method = "GET";
        page.Request.Path = longPath;
        page.Request.Headers.Accept = "text/html";
        var fromPath = Madarik.WebUI.Services.ActiveSessionTrackingMiddleware.PageShown(page);
        Assert.Equal(max, fromPath.Length);
        Assert.StartsWith("/aaa", fromPath, StringComparison.Ordinal);
        Assert.EndsWith("…", fromPath, StringComparison.Ordinal);
    }
}
