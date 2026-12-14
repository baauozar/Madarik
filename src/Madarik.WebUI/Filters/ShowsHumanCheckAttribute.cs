namespace Madarik.WebUI.Filters;

/// <summary>
/// Marks a GET page that renders a human-check widget (the register, sign-in with its resend form, forgot-password and
/// contact pages), so its response allows Cloudflare's challenge in the CSP. Checks nothing itself.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ShowsHumanCheckAttribute : Attribute, IHumanCheckEndpoint;
