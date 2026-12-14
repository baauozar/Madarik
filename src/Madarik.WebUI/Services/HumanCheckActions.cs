namespace Madarik.WebUI.Services;

/// <summary>
/// The action each checked form renders its widget with and expects back from the verifier: a token solved on one form
/// does not open another. Letters and dashes only (Cloudflare allows up to 32 of letters, digits, dash and underscore).
/// </summary>
public static class HumanCheckActions
{
    public const string Register = "register";
    public const string ResendConfirmation = "resend-confirmation";
    public const string AccountRecovery = "forgot-password";
    public const string Contact = "contact";
    public const string SignIn = "sign-in";
}
