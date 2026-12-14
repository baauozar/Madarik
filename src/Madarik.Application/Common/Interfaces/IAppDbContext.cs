using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Madarik.Application.Common.Interfaces;

public interface IAppDbContext
{
    DbSet<Category> Categories { get; }
    DbSet<InstructorProfile> InstructorProfiles { get; }
    DbSet<Course> Courses { get; }
    DbSet<CourseSection> CourseSections { get; }
    DbSet<CourseLecture> CourseLectures { get; }
    DbSet<CourseReview> CourseReviews { get; }
    DbSet<Enrollment> Enrollments { get; }
    DbSet<LectureCompletion> LectureCompletions { get; }
    DbSet<LectureWatchProgress> LectureWatchProgress { get; }
    DbSet<ProjectSubmission> ProjectSubmissions { get; }
    DbSet<Order> Orders { get; }
    DbSet<CouponCode> Coupons { get; }
    DbSet<LectureAttachment> LectureAttachments { get; }
    DbSet<StudentLectureNote> StudentLectureNotes { get; }
    DbSet<LectureQuestion> LectureQuestions { get; }
    DbSet<LectureAnswer> LectureAnswers { get; }
    DbSet<CourseQuiz> CourseQuizzes { get; }
    DbSet<QuizQuestion> QuizQuestions { get; }
    DbSet<QuizAttempt> QuizAttempts { get; }
    DbSet<CourseAnnouncement> CourseAnnouncements { get; }
    DbSet<CourseChatRoomMessage> CourseChatMessages { get; }
    DbSet<AdminAuditLog> AdminAuditLogs { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<BlogPost> BlogPosts { get; }
    DbSet<BlogComment> BlogComments { get; }
    DbSet<Testimonial> Testimonials { get; }
    DbSet<ContactMessage> ContactMessages { get; }
    DbSet<OfficialEmail> OfficialEmails { get; }
    DbSet<InstructorApplication> InstructorApplications { get; }
    DbSet<InstructorProfileChangeRequest> InstructorProfileChangeRequests { get; }
    DbSet<SavedCourse> SavedCourses { get; }
    DbSet<StudyGoal> StudyGoals { get; }
    DbSet<ContentReport> ContentReports { get; }
    DbSet<UserNotice> UserNotices { get; }

    /// <summary>For transactions and the ExecutionStrategy (required with EnableRetryOnFailure).</summary>
    DatabaseFacade Database { get; }

    /// <summary>
    /// Account deletion: the next save writes no activity log entry (it would move the old email into AdminAuditLogs) and puts this id
    /// in CreatedBy / LastModifiedBy / DeletedBy instead of the user's email.
    /// </summary>
    void UseAuditActorForErasure(string tombstoneUserId);

    /// <summary>
    /// Called at the start of every attempt inside an ExecutionStrategy: a failed attempt leaves modified entities in memory
    /// (an order that became "cancelled" before it was saved), so the next attempt reads the old values from the database, not from memory.
    /// </summary>
    void ResetTracking();

    /// <summary>
    /// Starts a transaction if the provider supports it (SQL Server and SQLite), otherwise null (EF InMemory in tests).
    /// The caller commits on success; leaving without a commit rolls it back.
    /// </summary>
    Task<IDbContextTransaction?> BeginTransactionIfSupportedAsync(CancellationToken ct = default);

    /// <summary>
    /// An edit form carries the RowVersion it read: if the item changed after the form was opened, DbUpdateConcurrencyException is thrown
    /// (ValidationExceptionFilter shows an "edited by someone else" message and reloads the page) instead of the save overwriting the other person's edit.
    /// null or empty is also rejected whenever the row has a version (always in SQL Server): the shared form must send it.
    /// </summary>
    void ExpectRowVersion(BaseEntity entity, byte[]? rowVersion);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
