using System.Globalization;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Messages built as English literals bypassed the localized Identity describer: the site's own password rules, a stale
/// reset or email-change link ("Invalid token.") and a taken address ("Email already in use."). Adding a quiz question
/// to another instructor's section returned "Course section was not found." straight into the toast.
/// </summary>
public sealed class ServerMessagesFollowThePageLanguageTests(TestSite site) : IClassFixture<TestSite>
{
    private static async Task<T> InArabicAsync<T>(Func<Task<T>> work)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try { return await work(); }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Theory]
    [InlineData("Password@123", "كلمة المرور هذه ظهرت في تسريبات معروفة. اختر كلمة أقل شيوعاً.")]
    [InlineData("Learner!2026xyz", "لا يجوز أن تحتوي كلمة المرور على جزء من بريدك الإلكتروني.")]
    [InlineData("Xaaaa!2026yzQ", "لا يجوز تكرار الحرف نفسه 4 مرات متتالية أو أكثر.")]
    public async Task TheSitesPasswordRules_SpeakArabic(string password, string expected)
    {
        using var scope = site.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { Email = "learner@example.com", UserName = "learner@example.com" };

        var result = await InArabicAsync(() => new PasswordStrengthValidator().ValidateAsync(manager, user, password));

        Assert.Contains(result.Errors, e => e.Description == expected);
    }

    [Fact]
    public async Task AStaleResetLink_SpeaksArabic()
    {
        using var scope = site.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>();

        var result = await InArabicAsync(() => service.ResetPasswordAsync("no-such-user", "code", "Strong-Pass-2026!"));

        Assert.Equal(["الرابط غير صالح أو انتهت صلاحيته."], result.Errors);
    }

    [Fact]
    public async Task AQuizQuestionOnAnotherInstructorsSection_IsNotFound()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Quiz_{Guid.NewGuid():N}").Options);
        var owner = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", null, "owner");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.", 10m, "/t.jpg", "https://player.vimeo.com/video/67957799", Guid.NewGuid(), owner.Id);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        db.AddRange(owner, course, section);
        await db.SaveChangesAsync();

        var handler = new AddQuizQuestionToSectionCommandHandler(db, TestUser.Instructor("someone-else"));
        await Assert.ThrowsAsync<NotFoundException>(async () => await handler.Handle(
            new AddQuizQuestionToSectionCommand(section.Id, "Quiz", "اختبار", "Q?", "س؟", "A", "B", "C", "D", 0), default));
        Assert.Empty(await db.CourseQuizzes.ToListAsync());
    }
}
