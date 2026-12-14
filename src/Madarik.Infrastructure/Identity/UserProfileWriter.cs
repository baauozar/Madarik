using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

public sealed class UserProfileWriter(AppDbContext dbContext) : IUserProfileWriter
{
    public async Task<bool> StageFullNameAsync(string userId, string fullNameEn, string fullNameAr, CancellationToken ct = default)
    {
        var user = await dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return false;

        user.FullNameEn = fullNameEn;
        user.FullNameAr = fullNameAr;
        user.ConcurrencyStamp = Guid.NewGuid().ToString(); // what UserManager.UpdateAsync does
        return true;
    }
}
