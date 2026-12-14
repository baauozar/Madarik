// Account deletion by the student themselves (the right to erasure). Decision of the project owner 2026-11-28: students only, and issued certificates are revoked.
// The password and the two-factor code are checked by the controller before sending (UserManager in the WebUI layer).
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Student;

public enum DeleteMyAccountOutcome
{
    Done,
    NotFound,
    /// <summary>Admin or instructor: their account is closed by the administration (courses, earnings and roles).</summary>
    NotAllowed,
    Failed
}

/// <summary>The public cache is cleared only if the account was actually deleted.</summary>
public sealed record DeleteMyAccountResult(DeleteMyAccountOutcome Outcome) : ICommandOutcome
{
    public bool Changed => Outcome == DeleteMyAccountOutcome.Done;

    public static implicit operator DeleteMyAccountResult(DeleteMyAccountOutcome outcome) => new(outcome);
}

// It carries the marker because the student's name appears on cached public pages (course reviews, blog comments).
public sealed record DeleteMyAccountCommand : ICommand<DeleteMyAccountResult>, IInvalidatesPublicCache;

public sealed class DeleteMyAccountCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IIdentityAccountAdminService accounts,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    ICertificatePdfGenerator certificates,
    TimeProvider clock)
    : ICommandHandler<DeleteMyAccountCommand, DeleteMyAccountResult>
{
    public async ValueTask<DeleteMyAccountResult> Handle(DeleteMyAccountCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            return DeleteMyAccountOutcome.NotFound;

        var user = await accounts.FindAsync(userId, ct);
        if (user is null)
            return DeleteMyAccountOutcome.NotFound;

        if (await accounts.IsInRoleAsync(userId, AppRoles.Admin, ct) ||
            await accounts.IsInRoleAsync(userId, AppRoles.Instructor, ct) ||
            await dbContext.InstructorProfiles.IgnoreQueryFilters().AnyAsync(p => p.ApplicationUserId == userId, ct))
            return DeleteMyAccountOutcome.NotAllowed;

        // The certificate codes the erasure will revoke, to delete the stored PDF files after the commit (the codes are wiped from the rows themselves).
        var revokedCertificateCodes = await dbContext.Enrollments.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.StudentUserId == userId && e.CertificateVerificationCode != null)
            .Select(e => e.CertificateVerificationCode!)
            .ToListAsync(ct);

        var strategy = dbContext.Database.CreateExecutionStrategy();
        var deleted = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            // SQL Server combines the erasure and the Identity emptying in one transaction (InMemory in tests has no transaction).
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);

            // The id stays on the rows (Enrollment is tied to the Identity row by a foreign key), and the Identity row is emptied below,
            // so the id becomes a number that identifies no one. It replaces the email in the audit fields.
            await EraseAsync(userId, user.Email, userId, ct);
            dbContext.UseAuditActorForErasure(userId);
            await dbContext.SaveChangesAsync(ct);

            if (!await accounts.AnonymizeAsync(userId, ct))
                return false;   // the transaction is rolled back by leaving without a commit

            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return true;
        });

        if (!deleted)
            return DeleteMyAccountOutcome.Failed;

        foreach (var code in revokedCertificateCodes)
            certificates.RemoveCachedPdf(code);

        sessions.EndSessionsStartedBefore(userId, clock.GetUtcNow(), SessionEndReason.Deleted);   // immediate sign-out from any other device
        await liveSessions.EndLiveSessionsAsync(userId, CancellationToken.None);   // committed: not cancelled with the request
        return DeleteMyAccountOutcome.Done;
    }

    private async Task EraseAsync(string userId, string email, string tombstone, CancellationToken ct)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var rows = new List<BaseEntity>();

        // IgnoreQueryFilters: soft-deleted rows stay in the database and hold the same data.
        var enrollments = await dbContext.Enrollments.IgnoreQueryFilters().Where(e => e.StudentUserId == userId).ToListAsync(ct);
        var enrollmentIds = enrollments.Select(e => e.Id).ToList();
        enrollments.ForEach(e => e.ErasePersonalData(tombstone));
        rows.AddRange(enrollments);

        await EraseAllAsync(dbContext.Orders.IgnoreQueryFilters().Where(x => x.StudentUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.StudentLectureNotes.IgnoreQueryFilters().Where(x => x.StudentUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.QuizAttempts.IgnoreQueryFilters().Where(x => x.StudentUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.ProjectSubmissions.IgnoreQueryFilters().Where(x => x.StudentUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.LectureQuestions.IgnoreQueryFilters().Where(x => x.AuthorUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.LectureAnswers.IgnoreQueryFilters().Where(x => x.AuthorUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.CourseChatMessages.IgnoreQueryFilters().Where(x => x.SenderUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.CourseReviews.IgnoreQueryFilters().Where(x => x.ReviewerUserId == userId), tombstone, rows, ct);
        await EraseAllAsync(dbContext.InstructorApplications.IgnoreQueryFilters().Where(x => x.ApplicantUserId == userId), tombstone, rows, ct);
        // Reports they filed stay (moderators keep the count) without their note.
        await EraseAllAsync(dbContext.ContentReports.IgnoreQueryFilters().Where(x => x.ReporterUserId == userId), tombstone, rows, ct);

        // Private lists hold nothing worth keeping: deleted for real (IHardDeletable).
        dbContext.SavedCourses.RemoveRange(await dbContext.SavedCourses.Where(x => x.StudentUserId == userId).ToListAsync(ct));
        dbContext.StudyGoals.RemoveRange(await dbContext.StudyGoals.Where(x => x.StudentUserId == userId).ToListAsync(ct));
        dbContext.UserNotices.RemoveRange(await dbContext.UserNotices.Where(x => x.RecipientUserId == userId).ToListAsync(ct));

        // Without a user id: matched by email. Contact messages also by the account (a student's message keeps the
        // address it was sent from, which may be an older one), and the staff emails sent to the account's address.
        await EraseAllAsync(dbContext.BlogComments.IgnoreQueryFilters().Where(x => x.AuthorEmail.ToLower() == normalizedEmail), tombstone, rows, ct);
        var messageIds = await dbContext.ContactMessages.IgnoreQueryFilters()
            .Where(x => x.SenderUserId == userId || x.Email.ToLower() == normalizedEmail)
            .Select(x => x.Id)
            .ToListAsync(ct);
        await EraseAllAsync(dbContext.ContactMessages.IgnoreQueryFilters().Where(x => messageIds.Contains(x.Id)), tombstone, rows, ct);
        // The replies to those messages too: a reply went to the address the account had then, which may have changed since.
        var officialEmails = dbContext.OfficialEmails.IgnoreQueryFilters()
            .Where(x => x.ToEmail == normalizedEmail || (x.ContactMessageId != null && messageIds.Contains(x.ContactMessageId.Value)));
        // Their outbox rows hold the recipient and the rendered body; one sent to an older address is not found by the
        // recipient match below, so it is found through the record.
        var officialOutboxIds = await officialEmails
            .Where(x => x.OutboxMessageId != null)
            .Select(x => x.OutboxMessageId!.Value)
            .ToListAsync(ct);
        await EraseAllAsync(officialEmails, tombstone, rows, ct);

        // Rows they wrote that do not carry their name: their email stays in the audit fields.
        rows.AddRange(await dbContext.LectureCompletions.IgnoreQueryFilters().Where(x => enrollmentIds.Contains(x.EnrollmentId)).ToListAsync(ct));

        // Activity log: what they wrote (their email and IP address), what mentions their email, and what concerns one of their rows: the interceptor describes the row
        // by name ("StudentDisplayNameEn=...") when an admin or instructor edits it (hiding a review, a refund, a project review).
        // The text search only narrows the rows down: a row counts as mentioning the email only where the whole address
        // stands in the text (EmailMention), so "smith@corp.com" never erases "jsmith@corp.com" or "smith@corp.com.au".
        var rowIds = rows.Select(r => r.Id.ToString()).ToList();
        var logs = (await dbContext.AdminAuditLogs.IgnoreQueryFilters()
                .Where(l => l.AdminUserId == userId || l.TargetId == userId || rowIds.Contains(l.TargetId) ||
                            l.Details.ToLower().Contains(normalizedEmail))
                .ToListAsync(ct))
            .Where(l => l.AdminUserId == userId || l.TargetId == userId || rowIds.Contains(l.TargetId) ||
                        EmailMention.Contains(l.Details, normalizedEmail))
            .ToList();
        foreach (var log in logs)
            log.ErasePersonalData(tombstone, writtenByErasedUser: log.AdminUserId == userId, aboutErasedUser: log.TargetId == userId);

        foreach (var row in rows)
            AuditActorScrubber.Scrub(row, email, userId, tombstone);

        // Email messages in the Outbox addressed to this account (sent ones stay for 30 days with recipient and subject,
        // pending ones with their links): a real delete, by the exact address only, never another account's mail.
        var recipient = OutboxMessage.NormalizeRecipient(email);
        var mails = await dbContext.OutboxMessages
            .Where(m => m.Recipient == recipient || officialOutboxIds.Contains(m.Id))
            .ToListAsync(ct);
        dbContext.OutboxMessages.RemoveRange(mails);
    }

    private static async Task EraseAllAsync<T>(IQueryable<T> query, string tombstone, List<BaseEntity> rows, CancellationToken ct)
        where T : BaseEntity, IErasablePersonalData
    {
        var items = await query.ToListAsync(ct);
        foreach (var item in items)
            item.ErasePersonalData(tombstone);
        rows.AddRange(items);
    }
}
