using System.Text;
using System.Text.Json;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The lounge over long polling (a proxy that blocks WebSockets), with the SignalR JSON protocol spoken by hand. The
/// hub's invocations then do not run inside the request that carried the user, so the access check, the admin flag and
/// the sender's name must come from the connection's own principal: before the fix a message could be stored as "Guest"
/// and an admin who was not enrolled was refused.
/// </summary>
public sealed class CourseChatHubLongPollingTests(HubNegotiateAccessTests.Site site) : IClassFixture<HubNegotiateAccessTests.Site>
{
    private const char RecordSeparator = '\u001e';

    private sealed class LongPolling(HttpClient client, string userId, string role, bool mfa) : IDisposable
    {
        private string _token = "";

        private HttpRequestMessage Request(HttpMethod method, string url, string? body = null)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Add("X-Test-User", userId);
            request.Headers.Add("X-Test-Role", role);
            if (mfa)
                request.Headers.Add("X-Test-Mfa", "1");
            if (body is not null)
                request.Content = new StringContent(body, Encoding.UTF8, "text/plain");
            return request;
        }

        public async Task ConnectAsync()
        {
            using var negotiate = await client.SendAsync(Request(HttpMethod.Post, "/hubs/coursechat/negotiate?negotiateVersion=1"));
            negotiate.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await negotiate.Content.ReadAsStringAsync());
            _token = json.RootElement.GetProperty("connectionToken").GetString()!;
            await PollAsync();   // the first poll answers at once and starts the connection, as the browser client does
            await SendAsync("{\"protocol\":\"json\",\"version\":1}");
            Assert.Contains("{}", await PollAsync(), StringComparison.Ordinal);   // handshake answer
        }

        public async Task SendAsync(string message)
        {
            using var response = await client.SendAsync(Request(HttpMethod.Post, $"/hubs/coursechat?id={_token}", message + RecordSeparator));
            response.EnsureSuccessStatusCode();
        }

        public async Task<string> PollAsync()
        {
            using var response = await client.SendAsync(Request(HttpMethod.Get, $"/hubs/coursechat?id={_token}"));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }

        /// <summary>Invokes a hub method and returns the completion message for it (polling until it arrives).</summary>
        public async Task<JsonElement> InvokeAsync(string invocationId, string target, params object[] arguments)
        {
            await SendAsync(JsonSerializer.Serialize(new { type = 1, invocationId, target, arguments }));
            var deadline = DateTime.UtcNow.AddSeconds(10);   // a test wait, not app time
            while (DateTime.UtcNow < deadline)
            {
                foreach (var frame in (await PollAsync()).Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    var message = JsonDocument.Parse(frame).RootElement.Clone();
                    if (message.GetProperty("type").GetInt32() == 3 && message.GetProperty("invocationId").GetString() == invocationId)
                        return message;
                }
            }
            throw new TimeoutException($"no completion for {target}");
        }

        public void Dispose() => client.Dispose();
    }

    private async Task<(string StudentId, string AdminId, Guid CourseId)> SeedAsync()
    {
        var studentId = await site.CreateUserAsync(twoFactor: false);
        var adminId = await site.CreateUserAsync(twoFactor: true);
        var ownerId = await site.CreateUserAsync(twoFactor: true);

        using var scope = site.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var student = (await users.FindByIdAsync(studentId))!;
        student.FullNameEn = "Sara Ali";
        student.FullNameAr = "سارة علي";
        Assert.True((await users.UpdateAsync(student)).Succeeded);

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = new Category("Engineering", "الهندسة", $"engineering-{Guid.NewGuid():N}");
        var owner = new InstructorProfile("Owner", "المالك", "T", "ل", "B", "ن", "B", "ن", null, ownerId);
        var course = new Course("Course", "دورة", $"course-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, owner.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, owner, course, new Enrollment(studentId, course.Id, "Sara Ali", "سارة علي"));
        await db.SaveChangesAsync();
        return (studentId, adminId, course.Id);
    }

    private static string? Error(JsonElement completion)
        => completion.TryGetProperty("error", out var error) ? error.GetString() : null;

    [Fact]
    public async Task AStudentsMessage_OverLongPolling_IsStoredUnderTheirOwnName()
    {
        var (studentId, _, courseId) = await SeedAsync();
        using var lounge = new LongPolling(site.Visitor().InEnglish(), studentId, AppRoles.Student, mfa: false);
        await lounge.ConnectAsync();

        Assert.Null(Error(await lounge.InvokeAsync("1", "SendMessageToCourse", courseId.ToString(), "hello over long polling")));

        using var scope = site.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().CourseChatMessages
            .AsNoTracking().SingleAsync(m => m.CourseId == courseId);
        Assert.Equal((studentId, "Sara Ali"), (stored.SenderUserId, stored.SenderName));
    }

    [Fact]
    public async Task AnAdminWhoIsNotEnrolled_JoinsAndPosts_OverLongPolling()
    {
        var (_, adminId, courseId) = await SeedAsync();
        using var lounge = new LongPolling(site.Visitor(), adminId, AppRoles.Admin, mfa: true);
        await lounge.ConnectAsync();

        Assert.Null(Error(await lounge.InvokeAsync("1", "JoinCourseGroup", courseId.ToString())));
        Assert.Null(Error(await lounge.InvokeAsync("2", "SendMessageToCourse", courseId.ToString(), "notice")));

        using var scope = site.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().CourseChatMessages
            .AsNoTracking().SingleAsync(m => m.CourseId == courseId);
        Assert.True(stored.IsInstructorMessage);
    }

    [Fact]
    public async Task SomeoneNotEnrolled_GetsTheNotEnrolledCode()
    {
        var (_, _, courseId) = await SeedAsync();
        var strangerId = await site.CreateUserAsync(twoFactor: false);
        using var lounge = new LongPolling(site.Visitor(), strangerId, AppRoles.Student, mfa: false);
        await lounge.ConnectAsync();

        Assert.Contains("not-enrolled", Error(await lounge.InvokeAsync("1", "JoinCourseGroup", courseId.ToString())), StringComparison.Ordinal);
    }
}
