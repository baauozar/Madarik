using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class Enrollment : AuditableEntity, IErasablePersonalData, ICreationTimed
{
    private const string DefaultNameEn = "Student";
    private const string DefaultNameAr = "طالب";

    public string StudentUserId { get; private set; } = string.Empty;

    // The real columns in the database
    public string StudentDisplayNameEn { get; private set; } = DefaultNameEn;
    public string StudentDisplayNameAr { get; private set; } = DefaultNameAr;

    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }

    public int ProgressPercentage { get; private set; }
    public bool IsCompleted { get; private set; }
    public DateTime EnrolledAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public string? CertificateVerificationCode { get; private set; }

    public Guid? LastWatchedLectureId { get; private set; }
    public int LastWatchedSecond { get; private set; }

    public ICollection<LectureCompletion> CompletedLectures { get; private set; } = new List<LectureCompletion>();
    public ICollection<ProjectSubmission> ProjectSubmissions { get; private set; } = new List<ProjectSubmission>();

    private Enrollment() { } // EF Core

    public Enrollment(
        string studentUserId,
        Guid courseId,
        string studentDisplayNameEn = DefaultNameEn,
        string studentDisplayNameAr = DefaultNameAr)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);

        StudentUserId = studentUserId.Trim();
        CourseId = courseId;
        StudentDisplayNameEn = string.IsNullOrWhiteSpace(studentDisplayNameEn) ? DefaultNameEn : studentDisplayNameEn.Trim();
        StudentDisplayNameAr = string.IsNullOrWhiteSpace(studentDisplayNameAr) ? StudentDisplayNameEn : studentDisplayNameAr.Trim();
        ProgressPercentage = 0;
        IsCompleted = false;
    }

    /// <summary>The signature used in Checkout and EnrollStudent: (userId, fullName, courseId)</summary>
    public Enrollment(string studentUserId, string studentFullName, Guid courseId)
        : this(studentUserId, courseId, studentFullName, studentFullName)
    {
    }

    /// <summary>The learner's name as it appears on the certificate; it does not change after issuing.</summary>
    public void RenameStudent(string displayNameEn, string displayNameAr)
    {
        if (IsCompleted)
            return;
        StudentDisplayNameEn = string.IsNullOrWhiteSpace(displayNameEn) ? DefaultNameEn : displayNameEn.Trim();
        StudentDisplayNameAr = string.IsNullOrWhiteSpace(displayNameAr) ? StudentDisplayNameEn : displayNameAr.Trim();
    }

    public void UpdateWatchPosition(Guid lectureId, int second)
    {
        LastWatchedLectureId = lectureId;
        LastWatchedSecond = Math.Max(0, second);
    }

    /// <summary>
    /// Updates the progress percentage and returns true only if the course is completed for the first time (so the certificate is sent once).
    /// assessmentsPassed=false: the student finished the lessons but has not yet passed all the section quizzes; progress stops at 99% with no certificate.
    /// </summary>
    public bool UpdateProgress(int percentage, DateTime nowUtc, bool assessmentsPassed = true)
    {
        var wasCompleted = IsCompleted;
        ProgressPercentage = Math.Clamp(percentage, 0, 100);
        if (ProgressPercentage >= 100 && !assessmentsPassed && !IsCompleted)
            ProgressPercentage = 99;

        if (ProgressPercentage >= 100 && !IsCompleted)
        {
            MarkCompleted(nowUtc);
        }

        return !wasCompleted && IsCompleted;
    }

    /// <summary>
    /// The single formula for the progress percentage. Floor: 199 of 200 = 99%, not 100% (rounding up used to issue a certificate that was not earned).
    /// Returns true if the course is completed now for the first time.
    /// </summary>
    public bool RecalculateProgress(int totalCourseLectures, int completedLecturesCount, DateTime nowUtc, bool assessmentsPassed = true)
    {
        if (IsCompleted)
            return false;

        if (totalCourseLectures <= 0)
        {
            ProgressPercentage = 0;
            return false;
        }

        var completed = Math.Clamp(completedLecturesCount, 0, totalCourseLectures);
        var pct = (int)Math.Floor((double)completed * 100.0 / totalCourseLectures);
        return UpdateProgress(pct, nowUtc, assessmentsPassed);
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (EnrolledAtUtc == default)
            EnrolledAtUtc = nowUtc;
    }

    public void MarkCompleted(DateTime nowUtc, string? customVerificationCode = null)
    {
        ProgressPercentage = 100;
        IsCompleted = true;
        CompletedAtUtc ??= nowUtc;

        if (string.IsNullOrWhiteSpace(CertificateVerificationCode))
        {
            CertificateVerificationCode = !string.IsNullOrWhiteSpace(customVerificationCode)
                ? customVerificationCode
                : CertificateCodeGenerator.GenerateCode();
        }
    }

    /// <summary>Account deletion: the name becomes "طالب سابق" (former student) and the certificate is cancelled (verification answers "not found").</summary>
    public void ErasePersonalData(string tombstoneUserId)
    {
        StudentUserId = tombstoneUserId;
        StudentDisplayNameEn = ErasedPerson.NameEn;
        StudentDisplayNameAr = ErasedPerson.NameAr;
        CertificateVerificationCode = null;
    }
}
