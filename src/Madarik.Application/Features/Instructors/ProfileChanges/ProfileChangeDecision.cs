using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <summary>What Approve and Reject share before deciding: only an admin, and only a request whose profile still exists.</summary>
public static class ProfileChangeDecision
{
    /// <exception cref="NotFoundException">The caller is not an admin, or the request or its profile does not exist.</exception>
    public static async Task<(string AdminUserId, InstructorProfileChangeRequest Change, InstructorProfile Profile)> LoadAsync(
        IAppDbContext dbContext, ICurrentUser currentUser, Guid requestId, CancellationToken ct)
    {
        var adminUserId = currentUser.UserId;
        if (!currentUser.IsAdmin || string.IsNullOrWhiteSpace(adminUserId))
            throw new NotFoundException(nameof(InstructorProfileChangeRequest), requestId);

        var change = await dbContext.InstructorProfileChangeRequests
            .Include(r => r.InstructorProfile)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (change?.InstructorProfile is not { } profile)
            throw new NotFoundException(nameof(InstructorProfileChangeRequest), requestId);

        return (adminUserId, change, profile);
    }
}
