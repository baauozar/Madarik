namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Edits a user's account data on the same IAppDbContext without saving, so the handler saves the account and what goes with it in a single SaveChanges.
/// </summary>
public interface IUserProfileWriter
{
    /// <returns>false if the user was not found.</returns>
    Task<bool> StageFullNameAsync(string userId, string fullNameEn, string fullNameAr, CancellationToken ct = default);
}
