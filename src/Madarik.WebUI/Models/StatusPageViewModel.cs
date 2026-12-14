namespace Madarik.WebUI.Models;

public enum StatusTone
{
    Success,
    Info,
    Warning,
    Danger
}

/// <summary>
/// A public status page: thanks for contacting us, check your email, account confirmed, password changed...
/// </summary>
public sealed record StatusPageViewModel(
    string Title,
    string Message,
    string PrimaryText,
    string PrimaryUrl,
    StatusTone Tone = StatusTone.Success,
    string? SecondaryText = null,
    string? SecondaryUrl = null,
    string? Hint = null);
