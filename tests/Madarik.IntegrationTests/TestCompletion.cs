using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Classroom;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests;

/// <summary>CourseCompletionService for tests: the directory returns "{userId}@test.local" and the link is https://x.test.</summary>
internal static class TestCompletion
{
    public static CourseCompletionService For(IAppDbContext db) =>
        new(db, new Directory(), Options.Create(new AppOptions { PublicBaseUrl = "https://x.test" }), TestClock.New());

    private sealed class Directory : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>($"{userId}@test.local");
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
    }
}
