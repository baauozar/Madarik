// Instructor profile review: an instructor's save is a proposal in
// InstructorProfileChangeRequests; the live profile changes only when an admin approves. SQLite, so the interceptor,
// the filtered unique index, row versions and ExecuteDelete are real.
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Instructors.Commands.UpdateInstructor;
using Madarik.Application.Features.Instructors.Profile;
using Madarik.Application.Features.Instructors.ProfileChanges;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Madarik.IntegrationTests.Handlers.InstructorProfileChangeScenario;

namespace Madarik.IntegrationTests.Handlers;

public sealed class InstructorProfileReviewTests
{
    [Fact]
    public async Task InstructorSave_LeavesTheLiveProfileAndItsEditVersion_AndStoresOnePendingRequest()
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        var before = await LiveAsync(database, profileId);

        var result = await SaveAsync(database, OwnerId, Proposed);

        Assert.Equal(SaveMyInstructorProfileOutcome.Submitted, result.Outcome);
        var after = await LiveAsync(database, profileId);
        Assert.Equal(before.CurrentText(), after.CurrentText());
        Assert.Equal(before.EditVersion, after.EditVersion);
        var request = await TheOnlyRequestAsync(database);
        Assert.Equal((ProfileChangeStatus.Pending, profileId, Proposed), (request.Status, request.InstructorProfileId, request.ProposedText()));
        Assert.Equal(TestClock.NowUtc, request.SubmittedAtUtc);
    }

    [Fact]
    public async Task ASecondSaveBeforeADecision_OverwritesThePendingRequest()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);

        var second = Proposed with { TitleEn = "Staff engineer", TitleAr = "مهندسة أولى" };
        Assert.Equal(SaveMyInstructorProfileOutcome.Submitted, (await SaveAsync(database, OwnerId, second)).Outcome);

        var request = await TheOnlyRequestAsync(database);
        Assert.Equal(second, request.ProposedText());
        Assert.False(request.IsDeleted);
    }

    [Fact]
    public async Task ASaveEqualToTheLiveText_WithdrawsThePendingRequest()
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var live = (await LiveAsync(database, profileId)).CurrentText();

        var result = await SaveAsync(database, OwnerId, live);

        Assert.Equal(SaveMyInstructorProfileOutcome.Withdrawn, result.Outcome);
        Assert.True((await TheOnlyRequestAsync(database)).IsDeleted);
        Assert.Null((await OpenFormAsync(database, OwnerId))!.Pending);
        Assert.Equal(SaveMyInstructorProfileOutcome.Unchanged, (await SaveAsync(database, OwnerId, live)).Outcome);
    }

    [Fact]
    public async Task AFirstSaveWithNoProfile_CreatesTheDefaultProfileAndAPendingRequest()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;

        Assert.Null(await OpenFormAsync(database, OtherId));
        Assert.Equal(SaveMyInstructorProfileOutcome.Submitted, (await SaveAsync(database, OtherId, Proposed)).Outcome);

        var form = (await OpenFormAsync(database, OtherId))!;
        Assert.Equal(InstructorProfileDefaults.Text, form.Live);
        Assert.Null(form.PhotoUrl);
        Assert.Equal(Proposed, form.Pending!.Proposed);
    }

    [Fact]
    public async Task AFirstSaveEqualToTheDefaults_CreatesTheProfile_AndReportsItAsAChange()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;

        var result = await SaveAsync(database, OtherId, InstructorProfileDefaults.Text);

        // The profile row is new (the public instructors list shows it), so the outcome is a change, not "nothing changed".
        Assert.Equal(SaveMyInstructorProfileOutcome.Created, result.Outcome);
        Assert.True(result.Changed);
        var form = (await OpenFormAsync(database, OtherId))!;
        Assert.Equal(InstructorProfileDefaults.Text, form.Live);
        Assert.Null(form.Pending);
        await using var check = database.NewContext();
        Assert.Empty(await check.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.InstructorProfile!.ApplicationUserId == OtherId).ToListAsync());

        // Saving the same text again changes nothing.
        var again = await SaveAsync(database, OtherId, InstructorProfileDefaults.Text);
        Assert.Equal(SaveMyInstructorProfileOutcome.Unchanged, again.Outcome);
        Assert.False(again.Changed);
    }

    /// <summary>
    /// The Instructor area lets an admin in, but the "My profile" save is the instructor's own: an admin without the
    /// Instructor role must not create a profile through it or send a proposal they could then approve themselves.
    /// </summary>
    [Theory]
    [InlineData(OwnerId)]   // has a profile
    [InlineData(OtherId)]   // has none
    public async Task SaveProfile_WithoutInstructorRole_IsRefused(string userId)
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        var form = await OpenFormAsync(database, userId);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(async () =>
                await new SaveMyInstructorProfileCommandHandler(db, TestUser.Admin(userId), database.Clock).Handle(Save(Proposed, form), default));

        await using var check = database.NewContext();
        Assert.Empty(await check.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking().ToListAsync());
        Assert.Single(await check.InstructorProfiles.AsNoTracking().ToListAsync());
    }

    /// <summary>
    /// SEC-13: a proposal outlives its author's Instructor role or a lock unless it is withdrawn; an admin approving it later
    /// would publish a former instructor's text. The admin's open review page then answers "not found".
    /// </summary>
    [Theory]
    [InlineData("role")]
    [InlineData("lock")]
    public async Task RoleRemoval_WithdrawsPendingProfileChange(string how)
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        await SaveAsync(database, OtherId, Proposed);   // another instructor's proposal stays
        var review = await OpenReviewAsync(database, (await PendingOfAsync(database, OwnerId)).Id);

        await using (var db = database.NewContext())
        {
            if (how == "role")
                Assert.NotNull(await new RemoveUserRoleCommandHandler(TestUser.Admin(), new FakeAccounts(), new FakeRoles(roleHolderFound: true, unlockedInRole: 2),
                    TestSessions.Tracker(database.Clock), new NoLiveSessions(), new RecordingAudit(), database.Clock, db)
                    .Handle(new RemoveUserRoleCommand(OwnerId, AppRoles.Instructor), default));
            else
                Assert.Equal(UserAccountOutcome.Done, (await new SetUserLockoutCommandHandler(new FakeAccounts(), TestUser.Admin(),
                    TestSessions.Tracker(database.Clock), new NoLiveSessions(), new RecordingAudit(), database.Clock,
                    SignInAttemptsFor.New(database.Clock), db).Handle(new SetUserLockoutCommand(OwnerId, Lock: true), default)).Outcome);
        }

        await using (var check = database.NewContext())
        {
            var owners = await check.InstructorProfileChangeRequests.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.InstructorProfile!.ApplicationUserId == OwnerId).ToListAsync();
            Assert.True(Assert.Single(owners).IsDeleted);
            Assert.Equal(ProfileChangeStatus.Pending, (await PendingOfAsync(database, OtherId)).Status);
        }

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(async () => await Approver(db, database.Clock).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default));
        Assert.Equal("Lina", (await LiveAsync(database, profileId)).FullNameEn);
    }

    [Fact]
    public async Task RemovingAnotherRole_KeepsThePendingProfileChange()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);

        await using (var db = database.NewContext())
            await new RemoveUserRoleCommandHandler(TestUser.Admin(), new FakeAccounts(), new FakeRoles(roleHolderFound: true, unlockedInRole: 2),
                TestSessions.Tracker(database.Clock), new NoLiveSessions(), new RecordingAudit(), database.Clock, db)
                .Handle(new RemoveUserRoleCommand(OwnerId, AppRoles.Student), default);

        Assert.False((await PendingOfAsync(database, OwnerId)).IsDeleted);
    }

    /// <summary>
    /// SEC-14: the withdrawal runs after the role removal's own save, so it can fail and leave the proposal Pending. Approve
    /// re-reads the owner's account: without the Instructor role it answers not found, publishes nothing and writes nothing.
    /// </summary>
    [Fact]
    public async Task Approve_AfterRoleRemovedButWithdrawalFailed_IsRefused()
        => await AssertApprovalRefusedAsync(new FakeAccounts(instructor: false));

    [Fact]
    public async Task Approve_ForALockedOwner_IsRefused()
        => await AssertApprovalRefusedAsync(new FakeAccounts(locked: true));

    private static async Task AssertApprovalRefusedAsync(IIdentityAccountAdminService owner)
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var live = new CountingNotifications();

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(async () => await Approver(db, database.Clock, live: live, owner: owner).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default));

        Assert.Equal("Lina", (await LiveAsync(database, profileId)).FullNameEn);
        var request = await TheOnlyRequestAsync(database);
        Assert.Equal((ProfileChangeStatus.Pending, false), (request.Status, request.IsDeleted));
        Assert.Equal(0, live.Sent);
        await using var check = database.NewContext();
        Assert.Empty(await check.OutboxMessages.AsNoTracking().ToListAsync());
        Assert.Empty(await check.UserNotices.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task Approve_CopiesTheEightFields_KeepsPhotoAndRating_AndTellsTheInstructor()
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var audit = new RecordingAudit();
        var live = new CountingNotifications();

        await using (var db = database.NewContext())
            Assert.True(await Approver(db, database.Clock, audit: audit, live: live).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default));

        var profile = await LiveAsync(database, profileId);
        Assert.Equal(Proposed, profile.CurrentText());
        Assert.Equal((Photo, 4.5m), (profile.PhotoUrl, profile.AverageRating));
        var request = await TheOnlyRequestAsync(database);
        Assert.Equal((ProfileChangeStatus.Approved, "admin-id", TestClock.NowUtc), (request.Status, request.ReviewedByUserId, request.ReviewedAtUtc!.Value));
        Assert.Contains(ApproveInstructorProfileChangeCommandHandler.Action, audit.Actions);
        Assert.Equal(1, live.Sent);
        await using var check = database.NewContext();
        Assert.Single(await check.OutboxMessages.AsNoTracking().ToListAsync());
        var notice = await check.UserNotices.AsNoTracking().SingleAsync();
        Assert.Equal((OwnerId, ProfileChangeDecisionNotice.Kind), (notice.RecipientUserId, notice.Kind));
    }

    private sealed class CountingInvalidator : IPublicCacheInvalidator
    {
        public int Calls { get; private set; }
        public Task InvalidatePublicAsync(CancellationToken ct = default) { Calls++; return Task.CompletedTask; }
    }

    [Fact]
    public async Task Approve_ClearsThePublicCache_RejectDoesNot()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var invalidator = new CountingInvalidator();

        await using (var db = database.NewContext())
            await new PublicCacheInvalidationBehavior<ApproveInstructorProfileChangeCommand, bool>(
                    invalidator, NullLogger<PublicCacheInvalidationBehavior<ApproveInstructorProfileChangeCommand, bool>>.Instance)
                .Handle(new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default,
                    (message, ct) => Approver(db, database.Clock).Handle(message, ct));

        Assert.Equal(1, invalidator.Calls);
        Assert.IsAssignableFrom<IInvalidatesPublicCache>(new ApproveInstructorProfileChangeCommand(Guid.NewGuid(), null, null));
        Assert.IsNotAssignableFrom<IInvalidatesPublicCache>(new RejectInstructorProfileChangeCommand(Guid.NewGuid(), "reason", null));
        Assert.IsNotAssignableFrom<IInvalidatesPublicCache>(Save(Proposed, null));
    }

    [Fact]
    public async Task Reject_ChangesNothingLive_AndTheInstructorSeesTheReason()
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var before = await LiveAsync(database, profileId);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var audit = new RecordingAudit();

        await using (var db = database.NewContext())
            Assert.True(await Rejecter(db, database.Clock, audit: audit).Handle(
                new RejectInstructorProfileChangeCommand(review.RequestId, "  The title names a company.  ", review.RequestRowVersion), default));

        var after = await LiveAsync(database, profileId);
        Assert.Equal((before.CurrentText(), before.EditVersion), (after.CurrentText(), after.EditVersion));
        var request = await TheOnlyRequestAsync(database);
        Assert.Equal((ProfileChangeStatus.Rejected, "The title names a company."), (request.Status, request.RejectionReason));
        Assert.Contains(RejectInstructorProfileChangeCommandHandler.Action, audit.Actions);
        var form = (await OpenFormAsync(database, OwnerId))!;
        Assert.Null(form.Pending);
        Assert.Equal("The title names a company.", form.LastRejection!.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("No.")]
    [InlineData(" abcd ")]
    public void RejectReason_ShorterThanFiveCharacters_IsRefused(string reason)
    {
        var result = new RejectInstructorProfileChangeCommandValidator().Validate(new RejectInstructorProfileChangeCommand(Guid.NewGuid(), reason, null));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RejectInstructorProfileChangeCommand.Reason) && e.ErrorCode == "Val_RejectionReason");
        Assert.True(new RejectInstructorProfileChangeCommandValidator().Validate(new RejectInstructorProfileChangeCommand(Guid.NewGuid(), "Too vague", null)).IsValid);
    }

    /// <summary>SEC-16: the instructor reads the reason in an email and on their page; a direction override could reorder it.</summary>
    [Theory]
    [InlineData("The title \u202Eynapmoc a seman\u202C here.")]   // right-to-left override
    [InlineData("The title \u2067names a company\u2069 here.")]   // right-to-left isolate
    public void RejectionReasonWithBidiOverride_IsRefused(string reason)
    {
        var result = new RejectInstructorProfileChangeCommandValidator().Validate(new RejectInstructorProfileChangeCommand(Guid.NewGuid(), reason, null));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RejectInstructorProfileChangeCommand.Reason) && e.ErrorCode == "Val_TextBidiControls");
    }

    /// <summary>SEC-17: the invisible direction marks move the punctuation and the words around them in the same way.</summary>
    [Theory]
    [InlineData("The title names a company\u200F. Please remove it.")]   // right-to-left mark
    [InlineData("The title names a company\u200E. Please remove it.")]   // left-to-right mark
    [InlineData("\u061CThe title names a company. Please remove it.")]   // Arabic letter mark
    public void RejectionReasonWithRtlMark_IsRefused(string reason)
    {
        var result = new RejectInstructorProfileChangeCommandValidator().Validate(new RejectInstructorProfileChangeCommand(Guid.NewGuid(), reason, null));

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RejectInstructorProfileChangeCommand.Reason) && e.ErrorCode == "Val_TextBidiControls");
    }

    [Fact]
    public void RejectionReason_InArabicWithAJoiner_IsAccepted()
        => Assert.True(new RejectInstructorProfileChangeCommandValidator().Validate(
            new RejectInstructorProfileChangeCommand(Guid.NewGuid(), "\u0627\u0644\u0644\u0642\u0628 \u064A\u0630\u0643\u0631\u200C \u0634\u0631\u0643\u0629.", null)).IsValid);

    [Fact]
    public async Task RejectionReasonLimit_IsTheSameInTheFormAndTheColumn()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await using var db = database.NewContext();

        var column = db.Model.FindEntityType(typeof(InstructorProfileChangeRequest))!
            .FindProperty(nameof(InstructorProfileChangeRequest.RejectionReason))!.GetMaxLength();

        Assert.Equal(InstructorProfileLimits.RejectionReasonMax, column);
        Assert.Equal(InstructorProfileLimits.RejectionReasonMax, RejectInstructorProfileChangeCommandValidator.MaxReasonLength);
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("missing")]
    public async Task Approve_WithAStaleOrMissingRequestToken_IsRefused_AndNothingIsApplied(string token)
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var posted = token == "stale" ? [9, 9, 9, 9, 9, 9, 9, 9] : (byte[]?)null;

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await Approver(db, database.Clock).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, posted, review.ProfileRowVersion), default));

        Assert.Equal("Lina", (await LiveAsync(database, profileId)).FullNameEn);
        Assert.Equal(ProfileChangeStatus.Pending, (await TheOnlyRequestAsync(database)).Status);
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("missing")]
    public async Task Approve_AfterTheAdminEditedTheLiveProfile_OrWithoutItsToken_IsRefused(string token)
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        if (token == "edited")
        {
            // Another admin edits the live profile directly after the review page loaded: the comparison is out of date.
            await using var db = database.NewContext();
            await new UpdateInstructorCommandHandler(db).Handle(new UpdateInstructorCommand(profileId,
                "Lina H.", "لينا ح.", "Engineer", "مهندسة", "Short summary here.", "ملخص قصير هنا.",
                "Full biography here.", "نبذة كاملة هنا.", null, review.ProfileRowVersion), default);
        }

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await Approver(db, database.Clock).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, token == "edited" ? review.ProfileRowVersion : null), default));

        Assert.NotEqual(Proposed.FullNameEn, (await LiveAsync(database, profileId)).FullNameEn);
        Assert.Equal(ProfileChangeStatus.Pending, (await TheOnlyRequestAsync(database)).Status);
    }

    [Fact]
    public async Task Reject_WithAStaleRequestToken_IsRefused()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var requestId = (await TheOnlyRequestAsync(database)).Id;

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await Rejecter(db, database.Clock).Handle(
                new RejectInstructorProfileChangeCommand(requestId, "The title names a company.", [9, 9, 9, 9, 9, 9, 9, 9]), default));

        Assert.Equal(ProfileChangeStatus.Pending, (await TheOnlyRequestAsync(database)).Status);
    }

    [Fact]
    public async Task AnInstructorSaveOnAProposalDecidedSinceTheFormOpened_IsRefused()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var form = await OpenFormAsync(database, OwnerId);
        Assert.NotNull(form!.Pending);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        await using (var db = database.NewContext())
            await Rejecter(db, database.Clock).Handle(new RejectInstructorProfileChangeCommand(review.RequestId, "The title names a company.", review.RequestRowVersion), default);

        await using (var db = database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await new SaveMyInstructorProfileCommandHandler(
                db, TestUser.Instructor(OwnerId), database.Clock).Handle(Save(Proposed with { TitleEn = "Other" }, form), default));

        Assert.Equal(ProfileChangeStatus.Rejected, (await TheOnlyRequestAsync(database)).Status);
    }

    [Theory]
    [InlineData("instructor")]
    [InlineData("student")]
    public async Task SomeoneWhoIsNotAnAdmin_CannotReadTheQueueOrDecide(string role)
    {
        var (database, profileId) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        ICurrentUser user = role == "instructor" ? TestUser.Instructor(OwnerId) : TestUser.Student("student-id");

        await using (var db = database.NewContext())
        {
            await Assert.ThrowsAsync<NotFoundException>(async () =>
                await new GetPendingProfileChangesQueryHandler(db, user).Handle(new GetPendingProfileChangesQuery(), default));
            await Assert.ThrowsAsync<NotFoundException>(async () =>
                await new GetProfileChangeForReviewQueryHandler(db, user).Handle(new GetProfileChangeForReviewQuery(review.RequestId), default));
            await Assert.ThrowsAsync<NotFoundException>(async () => await Approver(db, database.Clock, user).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default));
            await Assert.ThrowsAsync<NotFoundException>(async () => await Rejecter(db, database.Clock, user).Handle(
                new RejectInstructorProfileChangeCommand(review.RequestId, "Not allowed here.", review.RequestRowVersion), default));
            Assert.Equal(0, await new GetPendingProfileChangeCountQueryHandler(db, user).Handle(new GetPendingProfileChangeCountQuery(), default));
        }

        Assert.Equal("Lina", (await LiveAsync(database, profileId)).FullNameEn);
        Assert.Equal(ProfileChangeStatus.Pending, (await TheOnlyRequestAsync(database)).Status);
        await using var admin = database.NewContext();
        Assert.Equal(1, await new GetPendingProfileChangeCountQueryHandler(admin, TestUser.Admin()).Handle(new GetPendingProfileChangeCountQuery(), default));
    }

    [Fact]
    public async Task AnInstructor_NeverReadsOrChangesAnotherInstructorsRequest()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        await using (var db = database.NewContext())
        {
            db.InstructorProfiles.Add(new InstructorProfile("Omar", "عمر", "Designer", "مصمم", "Short summary here.", "ملخص قصير هنا.",
                "Full biography here.", "نبذة كاملة هنا.", null, OtherId));
            await db.SaveChangesAsync();
        }

        var otherForm = (await OpenFormAsync(database, OtherId))!;
        Assert.Null(otherForm.Pending);
        Assert.Equal("Omar", otherForm.Live.FullNameEn);

        await SaveAsync(database, OtherId, Proposed with { FullNameEn = "Omar Saleh", FullNameAr = "عمر صالح" });

        await using var check = database.NewContext();
        var requests = await check.InstructorProfileChangeRequests.AsNoTracking().Include(r => r.InstructorProfile).ToListAsync();
        Assert.Equal(2, requests.Count);
        Assert.Equal("Lina Haddad", requests.Single(r => r.InstructorProfile!.ApplicationUserId == OwnerId).FullNameEn);
        Assert.Equal("Omar Saleh", requests.Single(r => r.InstructorProfile!.ApplicationUserId == OtherId).FullNameEn);
    }

    [Fact]
    public async Task AnAdminApprovingTheirOwnProfile_GetsNoNoticeOrEmail()
    {
        var (database, _) = await SeedAsync();
        await using var _ = database;
        await SaveAsync(database, OwnerId, Proposed);
        var review = await OpenReviewAsync(database, (await TheOnlyRequestAsync(database)).Id);
        var live = new CountingNotifications();

        await using (var db = database.NewContext())
            await Approver(db, database.Clock, TestUser.Admin(OwnerId), live: live).Handle(
                new ApproveInstructorProfileChangeCommand(review.RequestId, review.RequestRowVersion, review.ProfileRowVersion), default);

        await using var check = database.NewContext();
        Assert.Equal(0, live.Sent);
        Assert.Empty(await check.OutboxMessages.AsNoTracking().ToListAsync());
        Assert.Empty(await check.UserNotices.AsNoTracking().ToListAsync());
    }
}
