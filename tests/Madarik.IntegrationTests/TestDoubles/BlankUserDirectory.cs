using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>An empty user directory: no email, no names and no saved language.</summary>
public sealed class BlankUserDirectory : IUserDirectory
{
    public static readonly BlankUserDirectory Instance = new();

    public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
        => Task.FromResult<(string?, string?)>((null, null));
}
