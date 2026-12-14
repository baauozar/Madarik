// Shared set-up for the instructor profile review tests: two instructor accounts, one with a
// profile, and the handlers built the way the site builds them. SQLite, so the interceptor, the filtered unique index,
// row versions and ExecuteDelete are real.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Instructors.Profile;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests.Handlers;

internal static class InstructorProfileChangeScenario
{
    internal const string OwnerId = "inst-a";
    internal const string OtherId = "inst-b";
    internal const string Photo = "/uploads/lina.webp";

    internal static readonly InstructorProfileText Proposed = new(
        "Lina Haddad", "لينا حداد", "Backend engineer", "مهندسة خوادم",
        "Builds web services in C#.", "تبني خدمات الويب بلغة سي شارب.",
        "Ten years building web services in C# and teaching them.", "عشر سنوات في بناء خدمات الويب وتدريسها.");

    internal static async Task<(SqliteTestDatabase Database, Guid ProfileId)> SeedAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        await using var db = database.NewContext();
        db.Users.AddRange(
            new ApplicationUser { Id = OwnerId, UserName = "a@academy.test", Email = "a@academy.test" },
            new ApplicationUser { Id = OtherId, UserName = "b@academy.test", Email = "b@academy.test" });
        var profile = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Short summary here.", "ملخص قصير هنا.",
            "Full biography here.", "نبذة كاملة هنا.", Photo, OwnerId, averageRating: 4.5m);
        db.InstructorProfiles.Add(profile);
        await db.SaveChangesAsync();
        return (database, profile.Id);
    }

    internal static SaveMyInstructorProfileCommand Save(InstructorProfileText t, MyInstructorProfileDto? form) => new(
        t.FullNameEn, t.FullNameAr, t.TitleEn, t.TitleAr, t.BioSummaryEn, t.BioSummaryAr, t.BioFullEn, t.BioFullAr,
        form?.RowVersion, form?.Pending?.RowVersion);

    internal static async Task<MyInstructorProfileDto?> OpenFormAsync(SqliteTestDatabase database, string userId)
    {
        await using var db = database.NewContext();
        return await new GetMyInstructorProfileQueryHandler(db, TestUser.Instructor(userId)).Handle(new GetMyInstructorProfileQuery(), default);
    }

    internal static async Task<SaveMyInstructorProfileResult> SaveAsync(SqliteTestDatabase database, string userId, InstructorProfileText text)
    {
        var form = await OpenFormAsync(database, userId);
        await using var db = database.NewContext();
        return await new SaveMyInstructorProfileCommandHandler(db, TestUser.Instructor(userId), database.Clock).Handle(Save(text, form), default);
    }

    internal static async Task<ProfileChangeForReviewDto> OpenReviewAsync(SqliteTestDatabase database, Guid requestId)
    {
        await using var db = database.NewContext();
        return await new GetProfileChangeForReviewQueryHandler(db, TestUser.Admin()).Handle(new GetProfileChangeForReviewQuery(requestId), default);
    }

    private sealed class Directory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@academy.test");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>((null, null));
    }

    internal static readonly IOptions<AppOptions> App = Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.test" });

    internal static ApproveInstructorProfileChangeCommandHandler Approver(AppDbContext db, TimeProvider clock, ICurrentUser? user = null,
        RecordingAudit? audit = null, CountingNotifications? live = null, IIdentityAccountAdminService? owner = null)
        => new(db, user ?? TestUser.Admin(), audit ?? new RecordingAudit(), live ?? new CountingNotifications(), new Directory(),
            owner ?? new FakeAccounts(), App, clock);

    internal static RejectInstructorProfileChangeCommandHandler Rejecter(AppDbContext db, TimeProvider clock, ICurrentUser? user = null,
        RecordingAudit? audit = null)
        => new(db, user ?? TestUser.Admin(), audit ?? new RecordingAudit(), new CountingNotifications(), new Directory(), App, clock);

    internal static async Task<InstructorProfileChangeRequest> TheOnlyRequestAsync(SqliteTestDatabase database)
    {
        await using var db = database.NewContext();
        return await db.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking().SingleAsync();
    }

    internal static async Task<InstructorProfile> LiveAsync(SqliteTestDatabase database, Guid profileId)
    {
        await using var db = database.NewContext();
        return await db.InstructorProfiles.AsNoTracking().SingleAsync(p => p.Id == profileId);
    }

    internal static async Task<InstructorProfileChangeRequest> PendingOfAsync(SqliteTestDatabase database, string userId)
    {
        await using var db = database.NewContext();
        return await db.InstructorProfileChangeRequests.AsNoTracking()
            .SingleAsync(r => r.Status == ProfileChangeStatus.Pending && r.InstructorProfile!.ApplicationUserId == userId);
    }
}
