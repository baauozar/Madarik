using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Account;
using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Madarik.WebUI.Models.Account
{
    public sealed class ResetPasswordViewModel
    {
        [Required(ErrorMessage = "Val_EmailRequired")]
        [EmailAddress(ErrorMessage = "Val_Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Identity_InvalidToken")]
        public string Token { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_NewPasswordRequired")]
        [MinLength(PasswordRules.MinLength, ErrorMessage = "Val_PasswordMinLength")]
        [DataType(DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_ConfirmPasswordRequired")]
        [Compare(nameof(NewPassword), ErrorMessage = "Val_PasswordsMatch")]
        [DataType(DataType.Password)]
        public string ConfirmNewPassword { get; set; } = string.Empty;
        public string? WebsiteHoneypot { get; set; }

        /// <summary>
        /// The link is live and activates an account that was never activated: the form also asks for <see cref="FullName"/>
        /// and <see cref="AcceptTerms"/>. Set by the controller from the link on every request, never from the post.
        /// </summary>
        [BindNever]
        public bool NeedsOwnerDetails { get; set; }

        /// <summary>
        /// Shown and required only when <see cref="NeedsOwnerDetails"/>; the same bounds as sign-up
        /// (<see cref="RegisterNameRules"/>, checked again by ResetPasswordCommandValidator).
        /// </summary>
        [StringLength(RegisterNameRules.MaxLength, MinimumLength = RegisterNameRules.MinLength, ErrorMessage = "Val_FullNameRequired")]
        public string? FullName { get; set; }

        /// <summary>"I am 18 or older and accept the Terms and Privacy": shown and required only when <see cref="NeedsOwnerDetails"/>.</summary>
        public bool AcceptTerms { get; set; }
    }
}
