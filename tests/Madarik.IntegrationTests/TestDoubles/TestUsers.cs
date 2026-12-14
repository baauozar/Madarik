using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The current user in handler tests: admin, instructor or student, with a fixed id. The one ICurrentUser fake: a test that
/// needs another email or display name sets <see cref="Email"/> or <see cref="DisplayName"/> (19 private copies were merged here).
/// </summary>
public sealed class TestUser(string userId, params string[] roles) : ICurrentUser
{
    public static TestUser Admin(string userId = "admin-id") => new(userId, AppRoles.Admin);
    public static TestUser Instructor(string userId) => new(userId, AppRoles.Instructor);
    public static TestUser Student(string userId) => new(userId, AppRoles.Student);

    public string? UserId => userId;
    public string? Email { get; init; } = $"{userId}@academy.test";

    /// <summary>The name in both languages; null keeps the bilingual default.</summary>
    public string? DisplayName { get; init; }
    public bool IsAuthenticated => true;
    public bool IsAdmin => IsInRole(AppRoles.Admin);
    public bool IsInstructor => IsInRole(AppRoles.Instructor);
    public bool IsInRole(string role) => roles.Contains(role);

    public Task<string> GetDisplayNameAsync(bool preferArabic, CancellationToken ct = default)
        => Task.FromResult(DisplayName ?? (preferArabic ? "مستخدم اختبار" : "Test User"));

    public Task<string> GetResolvedFullNameAsync(bool isArabic, CancellationToken ct = default)
        => GetDisplayNameAsync(isArabic, ct);
}
