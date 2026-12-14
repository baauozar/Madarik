using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Granting the Instructor role creates the account's public profile. Without a full name it used to take the account's
/// email, which the instructors page then published. The name now falls back to the other language's name, then to the
/// neutral default, and never contains an address.
/// </summary>
public sealed class RoleAssignmentNeverPublishesTheEmailTests
{
    private const string Email = "lina.haddad@example.com";

    private sealed class Roles(string fullNameEn, string fullNameAr) : IIdentityRoleService
    {
        public Task PromoteToInstructorAsync(string userId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<IdentityUserSummary?> AddToRoleAsync(string userId, string role, CancellationToken ct = default)
            => Task.FromResult<IdentityUserSummary?>(new(userId, Email, fullNameEn, fullNameAr));
        public Task<IdentityUserSummary?> RemoveFromRoleAsync(string userId, string role, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> CountUnlockedInRoleAsync(string role, string? exceptUserId = null, CancellationToken ct = default) => Task.FromResult(1);
    }

    [Theory]
    [InlineData("", "", InstructorProfileDefaults.NameEn, InstructorProfileDefaults.NameAr)]
    [InlineData("Lina", "", "Lina", "Lina")]
    [InlineData("", "لينا", "لينا", "لينا")]
    [InlineData("Lina", "لينا", "Lina", "لينا")]
    [InlineData(Email, "", InstructorProfileDefaults.NameEn, InstructorProfileDefaults.NameAr)]
    [InlineData("  ", Email, InstructorProfileDefaults.NameEn, InstructorProfileDefaults.NameAr)]
    public async Task AProfileCreatedByARoleAssignment_NeverUsesTheEmailAsThePublicName(
        string accountNameEn, string accountNameAr, string expectedEn, string expectedAr)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"RoleProfile_{Guid.NewGuid():N}").Options);

        await new AssignUserRoleCommandHandler(db, new Roles(accountNameEn, accountNameAr), new RecordingAudit())
            .Handle(new AssignUserRoleCommand("new-instructor", AppRoles.Instructor), default);

        var profile = await db.InstructorProfiles.AsNoTracking().SingleAsync();
        Assert.Equal((expectedEn, expectedAr), (profile.FullNameEn, profile.FullNameAr));
        Assert.All(new[] { profile.FullNameEn, profile.FullNameAr, profile.TitleEn, profile.TitleAr, profile.BioSummaryEn, profile.BioSummaryAr, profile.BioFullEn, profile.BioFullAr },
            text => Assert.DoesNotContain("@", text, StringComparison.Ordinal));
    }
}
