using System.ComponentModel.DataAnnotations;

namespace Madarik.Application.Common.Options;

public sealed class ClassroomOptions
{
    public const string SectionName = "Classroom";

    [Required]
    public string[] AllowedRepositoryHosts { get; init; } = ["github.com", "gitlab.com"];

    /// <summary>
    /// Hosts lecture attachments may point to (plus this site's own host). A host matches exactly or as a subdomain, so list
    /// specific services, never a broad parent such as google.com (sites.google.com pages are user-controlled).
    /// </summary>
    [Required]
    public string[] AllowedAttachmentHosts { get; init; } =
        ["drive.google.com", "docs.google.com", "github.com", "gitlab.com", "onedrive.live.com"];

    /// <summary>Number of attempts within <see cref="QuizAttemptWindowHours"/>: after that the oldest attempt becomes available again, so a student is never stuck without a certificate.</summary>
    [Range(1, 20)]
    public int MaxQuizAttempts { get; init; } = 5;

    [Range(1, 720)]
    public int QuizAttemptWindowHours { get; init; } = 24;

    [Range(0, 86400)]
    public int QuizCooldownSeconds { get; init; } = 0;
}
