namespace Madarik.Application.Common.Interfaces;

public interface ICurrentUser
{
    string? UserId { get; }
    string? Email { get; }
    bool IsAuthenticated { get; }
    bool IsAdmin { get; }
    bool IsInstructor { get; }
    bool IsInRole(string role);
    Task<string> GetDisplayNameAsync(bool preferArabic, CancellationToken ct = default);
    Task<string> GetResolvedFullNameAsync(bool isArabic, CancellationToken ct = default);
}
