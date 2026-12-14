using Madarik.Application.Common.Exceptions;
using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

/// <summary>An account change Identity refused (validation, concurrency) must never look like a done one.</summary>
internal static class IdentityResults
{
    public static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new IdentityChangeRefusedException(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
