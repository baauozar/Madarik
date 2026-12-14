namespace Madarik.WebUI.Filters;

/// <summary>
/// Puts an action outside the Admin and Instructor areas behind the staff 2FA rule too (<see cref="RequireStaffTwoFactorFilter"/>):
/// an admin-only endpoint with a top-level route, such as /healthz, must not be reachable by staff who have not turned
/// 2FA on.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class RequiresStaffTwoFactorAttribute : Attribute;
