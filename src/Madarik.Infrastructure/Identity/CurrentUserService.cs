using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

public sealed class CurrentUserService(
    IHttpContextAccessor httpContextAccessor,
    AppDbContext dbContext) : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor = httpContextAccessor;

    public string? UserId =>
        _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

    public string? Email =>
        _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.Email) ??
        _httpContextAccessor.HttpContext?.User?.Identity?.Name;

    public bool IsAuthenticated =>
        _httpContextAccessor.HttpContext?.User?.Identity?.IsAuthenticated == true;

    public bool IsAdmin => IsInRole(AppRoles.Admin);

    public bool IsInstructor => IsInRole(AppRoles.Instructor);

    public bool IsInRole(string role) =>
        !string.IsNullOrWhiteSpace(role) &&
        _httpContextAccessor.HttpContext?.User?.IsInRole(role) == true;

    public Task<string> GetDisplayNameAsync(bool preferArabic, CancellationToken ct = default)
        => GetResolvedFullNameAsync(preferArabic, ct);

    public async Task<string> GetResolvedFullNameAsync(bool isArabic, CancellationToken ct = default)
    {
        var uid = UserId;
        if (string.IsNullOrWhiteSpace(uid))
            return isArabic ? "زائر" : "Guest";

        var userNames = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == uid)
            .Select(u => new { u.FullNameEn, u.FullNameAr, u.Email })
            .FirstOrDefaultAsync(ct);

        if (userNames is null)
            return Email ?? "Student";

        var chosen = isArabic ? userNames.FullNameAr : userNames.FullNameEn;
        if (!string.IsNullOrWhiteSpace(chosen))
            return chosen;

        return !string.IsNullOrWhiteSpace(userNames.FullNameEn)
            ? userNames.FullNameEn
            : (userNames.Email ?? "Student");
    }
}
