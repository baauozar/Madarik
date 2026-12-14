namespace Madarik.Domain.Constants;

/// <summary>
/// Names of the authorization policies (defined in Program.cs). The UI uses [Authorize(Policy = ...)] instead of the text Roles = "...",
/// so the rule "who may enter this area" is written in one place. Admin satisfies every policy.
/// </summary>
public static class AppPolicies
{
    public const string AdminOnly = "AdminOnly";
    public const string InstructorOnly = "InstructorOnly";
    public const string StudentOnly = "StudentOnly";

    /// <summary>
    /// Opening a SignalR connection: a signed-in user, and a staff account must have 2FA while enforcement is on.
    /// Checked at negotiate, so a refused browser gets a 403 once instead of connecting and being cut off again.
    /// </summary>
    public const string HubAccess = "HubAccess";
}
