using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class ProjectSubmission : AuditableEntity, IErasablePersonalData, ICreationTimed
{
    public Guid EnrollmentId { get; private set; }
    public Enrollment? Enrollment { get; private set; }

    public string StudentUserId { get; private set; } = string.Empty;
    public string StudentName { get; private set; } = string.Empty;
    public string GitHubRepositoryUrl { get; private set; } = string.Empty;
    public string? StudentNotes { get; private set; }
    public string? InstructorFeedback { get; private set; }
    public SubmissionStatus Status { get; private set; } = SubmissionStatus.PendingReview;
    public DateTime SubmittedAtUtc { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }

    private ProjectSubmission() { }

    public ProjectSubmission(Guid enrollmentId, string studentUserId, string studentName, string gitHubRepositoryUrl, string? studentNotes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitHubRepositoryUrl);

        EnrollmentId = enrollmentId;
        StudentUserId = studentUserId.Trim();
        StudentName = studentName.Trim();
        GitHubRepositoryUrl = gitHubRepositoryUrl.Trim();
        StudentNotes = studentNotes?.Trim();
        Status = SubmissionStatus.PendingReview;
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (SubmittedAtUtc == default)
            SubmittedAtUtc = nowUtc;
    }

    public void Review(SubmissionStatus newStatus, string feedback, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedback);
        // A review is a decision: accept or ask for changes, not a return to "pending review".
        if (newStatus is not (SubmissionStatus.Approved or SubmissionStatus.ChangesRequested))
            throw new BusinessRuleException("A review approves the project or asks for changes.", "المراجعة إما قبول المشروع أو طلب تعديله.");
        // A decided submission keeps its decision: a second click (or a second instructor) cannot overwrite it; the student
        // resubmits, which makes a new pending submission.
        if (Status != SubmissionStatus.PendingReview)
            throw new BusinessRuleException(
                "This project was already reviewed.",
                "تمت مراجعة هذا المشروع من قبل.");
        Status = newStatus;
        InstructorFeedback = feedback.Trim();
        ReviewedAtUtc = nowUtc;
    }

    public void ErasePersonalData(string tombstoneUserId)
    {
        StudentUserId = tombstoneUserId;
        StudentName = ErasedPerson.Name;
        GitHubRepositoryUrl = string.Empty;
        StudentNotes = null;
        InstructorFeedback = null;
        MarkDeleted();
    }
}
