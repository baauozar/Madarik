using System.ComponentModel.DataAnnotations;
using Madarik.Domain.Constants;

namespace Madarik.WebUI.Models.Account;

/// <summary>The change-password form on the account security page (/account/security/password).</summary>
public sealed class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Val_CurrentPasswordRequired")]
    [DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Val_NewPasswordRequired")]
    [StringLength(PasswordRules.MaxLength, MinimumLength = PasswordRules.MinLength, ErrorMessage = "Val_PasswordLength")]
    [DataType(DataType.Password)]
    public string NewPassword { get; set; } = string.Empty;

    /// <summary>A mistyped new password used to be saved as is: there was one field only.</summary>
    [Required(ErrorMessage = "Val_ConfirmPasswordRequired")]
    [Compare(nameof(NewPassword), ErrorMessage = "Val_PasswordsMatch")]
    [DataType(DataType.Password)]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}
