using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <summary>
/// An account that loses the Instructor role or is locked must not leave a proposal an admin could still approve
///: its Pending request is withdrawn with Remove() (a soft delete, stamped by the interceptor),
/// exactly as the instructor's own save of the live text withdraws it.
/// </summary>
public static class PendingProfileChangeWithdrawal
{
    /// <summary>Called once the role removal or lock is saved. Saves only when there is something to withdraw.</summary>
    /// <returns>True when a pending request was withdrawn.</returns>
    public static async Task<bool> WithdrawPendingProfileChangeAsync(this IAppDbContext dbContext, string userId, CancellationToken ct)
    {
        var pending = await dbContext.InstructorProfileChangeRequests
            .Where(r => r.Status == ProfileChangeStatus.Pending
                        && r.InstructorProfile != null && r.InstructorProfile.ApplicationUserId == userId)
            .ToListAsync(ct);
        if (pending.Count == 0)
            return false;

        dbContext.InstructorProfileChangeRequests.RemoveRange(pending);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
