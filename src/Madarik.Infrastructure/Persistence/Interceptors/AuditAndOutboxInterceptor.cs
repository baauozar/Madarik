using System.Security.Claims;
using System.Text.Json;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Madarik.Infrastructure.Persistence.Interceptors;

public sealed class AuditAndOutboxInterceptor(IHttpContextAccessor httpContextAccessor, TimeProvider clock) : SaveChangesInterceptor
{
    /// <summary>
    /// The entities for which who added / edited / deleted is recorded automatically (the activity log in the admin dashboard).
    /// Heavily updated entities such as LectureCompletion and video beats are excluded on purpose.
    /// </summary>
    private static readonly HashSet<Type> TrackedTypes =
    [
        typeof(Course), typeof(CourseSection), typeof(CourseLecture), typeof(LectureAttachment),
        typeof(CourseQuiz), typeof(QuizQuestion), typeof(CourseAnnouncement),
        typeof(Category), typeof(InstructorProfile), typeof(InstructorApplication), typeof(InstructorProfileChangeRequest),
        typeof(BlogPost), typeof(BlogComment), typeof(Testimonial),
        typeof(CouponCode), typeof(Order), typeof(Enrollment), typeof(CourseReview),
        typeof(ContactMessage), typeof(ProjectSubmission)
    ];

    private static readonly HashSet<string> IgnoredProperties = new(StringComparer.Ordinal)
    {
        nameof(AuditableEntity.CreatedAtUtc), nameof(AuditableEntity.CreatedBy),
        nameof(AuditableEntity.LastModifiedAtUtc), nameof(AuditableEntity.LastModifiedBy),
        nameof(BaseEntity.DeletedAtUtc), nameof(BaseEntity.DeletedBy), nameof(BaseEntity.RowVersion),
        nameof(Enrollment.LastWatchedSecond), nameof(Enrollment.LastWatchedLectureId)
    };

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        ApplyAuditAndCollectDomainEvents(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyAuditAndCollectDomainEvents(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void ApplyAuditAndCollectDomainEvents(DbContext? context)
    {
        if (context is null)
            return;

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var user = httpContextAccessor.HttpContext?.User;
        var erasureActor = (context as AppDbContext)?.ErasureAuditActor;
        var actor = erasureActor
            ?? user?.FindFirstValue(ClaimTypes.Email)
            ?? user?.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? "system";

        // A soft delete safety net: any Remove() on an entity that inherits BaseEntity becomes IsDeleted = true
        // (OutboxMessage is excluded because housekeeping deletes it permanently with ExecuteDelete; IHardDeletable rows,
        // private list entries such as a saved course or an inbox notice, are deleted for real)
        foreach (var entry in context.ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Deleted && entry.Entity is not OutboxMessage and not IHardDeletable)
            {
                entry.State = EntityState.Modified;
                entry.Entity.IsDeleted = true;
            }

            if (entry.State == EntityState.Modified &&
                entry.Entity.IsDeleted &&
                entry.Entity.DeletedAtUtc is null)
            {
                entry.Entity.DeletedAtUtc = utcNow;
                entry.Entity.DeletedBy = actor;
            }
        }

        // Account erasure (DeleteMyAccount): the activity log would have kept the old values (email, name) that we are erasing now.
        if (erasureActor is null)
            CollectActivityLog(context, utcNow);

        // The "event" time that equals the moment of creation (enrolment, lesson completion, submission, publishing...) from the same injected clock.
        foreach (var entry in context.ChangeTracker.Entries<ICreationTimed>().Where(e => e.State == EntityState.Added))
            entry.Entity.StampCreated(utcNow);

        // The edit version renews with the content only, not with the counters (IEditVersioned).
        foreach (var entry in context.ChangeTracker.Entries<IEditVersioned>())
        {
            var isNew = entry.State == EntityState.Added && entry.Entity.EditVersion == Guid.Empty;
            if (isNew || (entry.State == EntityState.Modified && ContentChanged(entry)))
                entry.Entity.EditVersion = Guid.CreateVersion7();
        }

        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = utcNow;
                entry.Entity.CreatedBy = actor;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.LastModifiedAtUtc = utcNow;
                entry.Entity.LastModifiedBy = actor;
            }
        }

        var entitiesWithEvents = context.ChangeTracker
            .Entries<BaseEntity>()
            .Where(e => e.Entity.DomainEvents.Count > 0)
            .Select(e => e.Entity)
            .ToList();

        var domainEvents = entitiesWithEvents
            .SelectMany(e => e.DomainEvents)
            .ToList();

        foreach (var entity in entitiesWithEvents)
        {
            entity.ClearDomainEvents();
        }

        foreach (var domainEvent in domainEvents)
        {
            var outbox = new OutboxMessage(
                domainEvent.GetType().Name,
                JsonSerializer.Serialize(domainEvent, domainEvent.GetType()));

            context.Set<OutboxMessage>().Add(outbox);
        }

        // One hour: new messages are scheduled with the same TimeProvider that the outbox processor compares against.
        foreach (var entry in context.ChangeTracker.Entries<OutboxMessage>().Where(e => e.State == EntityState.Added))
            entry.Entity.StampScheduled(utcNow);
    }

    /// <summary>
    /// Adds a row to AdminAuditLogs for every insert/update/delete on the important entities, with the user name and the IP.
    /// It works only inside an HTTP request of a signed-in user (background operations are not logged here).
    /// </summary>
    private void CollectActivityLog(DbContext context, DateTime utcNow)
    {
        var http = httpContextAccessor.HttpContext;
        var user = http?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return;

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
        var email = user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name ?? userId;
        var ip = http!.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var logs = new List<AdminAuditLog>();

        foreach (var entry in context.ChangeTracker.Entries<BaseEntity>().ToList())
        {
            if (!TrackedTypes.Contains(entry.Entity.GetType()))
                continue;

            string? action = null;
            string details;

            switch (entry.State)
            {
                case EntityState.Added:
                    action = "Created";
                    details = DescribeEntity(entry);
                    break;

                case EntityState.Modified:
                    {
                        var deletedNow = entry.Property(nameof(BaseEntity.IsDeleted)).IsModified &&
                                         entry.Entity.IsDeleted &&
                                         !(entry.Property(nameof(BaseEntity.IsDeleted)).OriginalValue as bool? ?? false);
                        if (deletedNow)
                        {
                            action = "Deleted";
                            details = DescribeEntity(entry);
                            break;
                        }

                        var changes = entry.Properties
                            .Where(p => p.IsModified &&
                                        !IgnoredProperties.Contains(p.Metadata.Name) &&
                                        !Equals(p.OriginalValue, p.CurrentValue))
                            .Select(p => $"{p.Metadata.Name}: {Short(p.OriginalValue)} → {Short(p.CurrentValue)}")
                            .ToList();

                        if (changes.Count == 0)
                            continue;

                        action = "Updated";
                        details = $"{DescribeEntity(entry)} | {string.Join("; ", changes)}";
                        break;
                    }

                default:
                    continue;
            }

            logs.Add(new AdminAuditLog(
                userId,
                email,
                $"{entry.Entity.GetType().Name}.{action}",
                entry.Entity.GetType().Name,
                entry.Entity.Id.ToString(),
                details.Length > 1990 ? details[..1990] : details,
                ip,
                utcNow));
        }

        if (logs.Count > 0)
            context.Set<AdminAuditLog>().AddRange(logs);
    }

    private static string DescribeEntity(EntityEntry<BaseEntity> entry)
    {
        // The first "name" property found on the entity is used as a readable description
        foreach (var name in new[] { "TitleEn", "NameEn", "Code", "FullNameEn", "Email", "Subject", "PaymentReference", "StudentDisplayNameEn", "ReviewerName" })
        {
            var prop = entry.Metadata.FindProperty(name);
            if (prop is not null && entry.Property(name).CurrentValue is string value && !string.IsNullOrWhiteSpace(value))
                return $"{name}={Short(value)}";
        }

        return $"Id={entry.Entity.Id}";
    }

    private static string Short(object? value)
    {
        var text = value switch
        {
            null => "∅",
            DateTime dt => dt.ToString("yyyy-MM-dd HH:mm"),
            _ => value.ToString() ?? "∅"
        };
        return text.Length > 80 ? text[..80] + "…" : text;
    }

    /// <summary>A property that is not a counter ([DenormalizedCounter]) changed: a content edit renews the model version.</summary>
    private static bool ContentChanged(EntityEntry entry)
        => entry.Properties.Any(p => p.IsModified &&
            p.Metadata.PropertyInfo?.IsDefined(typeof(DenormalizedCounterAttribute), inherit: false) != true);
}
