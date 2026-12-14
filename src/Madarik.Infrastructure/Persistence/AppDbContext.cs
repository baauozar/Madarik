using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence.Encryption;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace Madarik.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser>(options), IAppDbContext, IDataProtectionKeyContext
{
    /// <summary>Data Protection keys (sign-in cookies, antiforgery, two-factor) in the database instead of the container disk.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Read by AuditAndOutboxInterceptor: saving an account erasure with no activity log entry and with a witness id instead of the email.</summary>
    public string? ErasureAuditActor { get; private set; }

    public void UseAuditActorForErasure(string tombstoneUserId) => ErasureAuditActor = tombstoneUserId;

    public void ResetTracking() => ChangeTracker.Clear();

    public async Task<IDbContextTransaction?> BeginTransactionIfSupportedAsync(CancellationToken ct = default)
        => Database.IsRelational() ? await Database.BeginTransactionAsync(ct) : null;

    public void ExpectRowVersion(BaseEntity entity, byte[]? rowVersion)
    {
        if (entity is IEditVersioned versioned)
        {
            ExpectEditVersion(versioned, rowVersion);
            return;
        }

        if (rowVersion is not { Length: > 0 })
        {
            // A model without a version is not trusted: in SQL Server every row always has a version, so its absence means an incomplete model or a forged request,
            // and saving it would silently overwrite a newer edit. (InMemory generates no versions, so a row with no version passes there.)
            if (entity.RowVersion is { Length: > 0 })
                throw new DbUpdateConcurrencyException("The edit form did not send the version it was opened with.");
            return;
        }

        // Early check: the version read now is newer than the model's version (this also works in InMemory for tests).
        if (!rowVersion.AsSpan().SequenceEqual(entity.RowVersion))
            throw new DbUpdateConcurrencyException("The item changed after the edit form was opened.");

        // And in SQL Server: the UPDATE itself requires the version, so an edit that lands between the read and the save is detected too.
        Entry(entity).Property(e => e.RowVersion).OriginalValue = rowVersion;
    }

    /// <summary>The same rules on the content version: the model carries it in the same RowVersion field (16 bytes).</summary>
    private void ExpectEditVersion(IEditVersioned entity, byte[]? posted)
    {
        if (posted is not { Length: 16 })
        {
            if (entity.EditVersion != Guid.Empty)
                throw new DbUpdateConcurrencyException("The edit form did not send the version it was opened with.");
            return;
        }

        var opened = new Guid(posted);
        if (opened != entity.EditVersion)
            throw new DbUpdateConcurrencyException("The item changed after the edit form was opened.");

        Entry(entity).Property(e => e.EditVersion).OriginalValue = opened;
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<InstructorProfile> InstructorProfiles => Set<InstructorProfile>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseSection> CourseSections => Set<CourseSection>();
    public DbSet<CourseLecture> CourseLectures => Set<CourseLecture>();
    public DbSet<CourseReview> CourseReviews => Set<CourseReview>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<LectureCompletion> LectureCompletions => Set<LectureCompletion>();
    public DbSet<LectureWatchProgress> LectureWatchProgress => Set<LectureWatchProgress>();
    public DbSet<ProjectSubmission> ProjectSubmissions => Set<ProjectSubmission>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<CouponCode> Coupons => Set<CouponCode>();
    public DbSet<LectureAttachment> LectureAttachments => Set<LectureAttachment>();
    public DbSet<StudentLectureNote> StudentLectureNotes => Set<StudentLectureNote>();
    public DbSet<LectureQuestion> LectureQuestions => Set<LectureQuestion>();
    public DbSet<LectureAnswer> LectureAnswers => Set<LectureAnswer>();
    public DbSet<CourseQuiz> CourseQuizzes => Set<CourseQuiz>();
    public DbSet<QuizQuestion> QuizQuestions => Set<QuizQuestion>();
    public DbSet<QuizAttempt> QuizAttempts => Set<QuizAttempt>();
    public DbSet<CourseAnnouncement> CourseAnnouncements => Set<CourseAnnouncement>();
    public DbSet<CourseChatRoomMessage> CourseChatMessages => Set<CourseChatRoomMessage>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<BlogPost> BlogPosts => Set<BlogPost>();
    public DbSet<BlogComment> BlogComments => Set<BlogComment>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();
    public DbSet<OfficialEmail> OfficialEmails => Set<OfficialEmail>();
    public DbSet<InstructorApplication> InstructorApplications => Set<InstructorApplication>();
    public DbSet<InstructorProfileChangeRequest> InstructorProfileChangeRequests => Set<InstructorProfileChangeRequest>();
    public DbSet<SavedCourse> SavedCourses => Set<SavedCourse>();
    public DbSet<StudyGoal> StudyGoals => Set<StudyGoal>();
    public DbSet<ContentReport> ContentReports => Set<ContentReport>();
    public DbSet<UserNotice> UserNotices => Set<UserNotice>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // 1. Load every IEntityTypeConfiguration from this project automatically
        builder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        // 2. Personal data that is not searched is stored encrypted (ProtectedPersonalData). The length fits the encrypted text;
        //    the real input limits are in the validators (30 for the phone, 4000 for the message).
        var columns = ProtectedPersonalData.Converter(ResolvePersonalDataProtector());
        builder.Entity<ContactMessage>().Property(x => x.Phone).HasConversion(columns).HasMaxLength(512);
        builder.Entity<ContactMessage>().Property(x => x.Message).HasConversion(columns).HasMaxLength(-1);
        // An official email's body is personal text like a contact message's (limit 5000 in the validator).
        builder.Entity<OfficialEmail>().Property(x => x.Body).HasConversion(columns).HasMaxLength(-1);
        // A pending mail's body holds activation, password-reset and email-change links that work until it is sent: a
        // copy of the database (a backup, a replica) must not be enough to take an account over with them.
        builder.Entity<OutboxMessage>().Property(x => x.ContentJson).HasConversion(columns);

        // 3. A global safety net: apply the global query filter (!IsDeleted) to every entity that inherits from BaseEntity
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                var parameter = Expression.Parameter(entityType.ClrType, "e");
                var isDeletedProperty = Expression.Property(parameter, nameof(BaseEntity.IsDeleted));
                var notDeletedExpression = Expression.Not(isDeletedProperty);
                var lambda = Expression.Lambda(notDeletedExpression, parameter);

                builder.Entity(entityType.ClrType).HasQueryFilter(lambda);
            }
        }
    }

    /// <summary>
    /// The model is built once for the whole application, so the protector comes from the registered Data Protection provider (the database keys).
    /// Without it: tests (InMemory/SQLite) get temporary keys, and SQL Server refuses to start instead of writing data that could not be read after a restart.
    /// </summary>
    private IDataProtector ResolvePersonalDataProtector()
    {
        var provider = FindDataProtectionProvider(this);
        if (provider is null)
        {
            if (Database.ProviderName?.Contains("SqlServer", StringComparison.Ordinal) == true)
                throw new InvalidOperationException("Data Protection must be registered before AppDbContext is used with SQL Server.");
            provider = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        }

        return provider.CreateProtector(ProtectedPersonalData.Purpose);
    }

    /// <summary>The application's Data Protection provider, or null when the context was built without DI.</summary>
    internal static IDataProtectionProvider? FindDataProtectionProvider(DbContext context)
    {
        try
        {
            return context.GetService<IDataProtectionProvider>();
        }
        catch (InvalidOperationException)
        {
            return null;   // not registered (a test context built without DI)
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.ReplaceService<IModelSource, PersonalDataModelSource>();
}

/// <summary>
/// The model's encrypted-column converters hold the protector of the Data Protection provider that built it, so each
/// provider gets its own model: a context never encrypts with another host's keys (several hosts in one process, the
/// tests, once shared the first host's protector and failed after it was disposed). One provider (the site) still means
/// one model.
/// The models live next to their provider, not in EF's shared model cache: that cache holds a limited number of
/// models, and once more providers than that had built one, two contexts of the same host could get two different
/// model instances, which the InMemory store rejects ("property 'UserId' belongs to the type IdentityUserToken, but is
/// being used with an instance of type IdentityUserToken"). Here a model stays as long as its provider and goes with it.
/// </summary>
internal sealed class PersonalDataModelSource(ModelSourceDependencies dependencies) : ModelSource(dependencies)
{
    private readonly ConditionalWeakTable<IDataProtectionProvider, ModelSource> _byProvider = new();
    private readonly ModelSource _withoutProvider = new(Unbounded(dependencies));

    public override IModel GetModel(DbContext context, ModelCreationDependencies modelCreationDependencies, bool designTime)
    {
        var provider = AppDbContext.FindDataProtectionProvider(context);
        var source = provider is null
            ? _withoutProvider
            : _byProvider.GetValue(provider, _ => new ModelSource(Unbounded(Dependencies)));
        return source.GetModel(context, modelCreationDependencies, designTime);
    }

    /// <summary>A cache of its own, with no size limit: it only ever holds one provider's models (runtime and design-time).</summary>
    private static ModelSourceDependencies Unbounded(ModelSourceDependencies dependencies)
        => dependencies with { MemoryCache = new MemoryCache(new MemoryCacheOptions()) };
}
