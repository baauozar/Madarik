using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Account;
using Madarik.Domain.Constants;

namespace Madarik.WebUI.Models.Account
{
    // ErrorMessage values are SharedResource keys; {0} is the Field_<Property> name (LocalizedValidationMetadataProvider).
    public sealed class RegisterViewModel
    {
        /// <summary>
        /// One name, in whatever language the person writes it; the other language is added later from the profile. The
        /// same bounds as RegisterAccountCommandValidator (<see cref="RegisterNameRules"/>).
        /// </summary>
        [Required(ErrorMessage = "Val_FullNameRequired")]
        [StringLength(RegisterNameRules.MaxLength, MinimumLength = RegisterNameRules.MinLength, ErrorMessage = "Val_FullNameRequired")]   // [Length] has no MVC adapter: its message would stay an untranslated key
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_EmailRequired")]
        [EmailAddress(ErrorMessage = "Val_Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_PasswordRequired")]
        [MinLength(PasswordRules.MinLength, ErrorMessage = "Val_PasswordMinLength")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_ConfirmPasswordRequired")]
        [Compare(nameof(Password), ErrorMessage = "Val_PasswordsMatch")]
        [DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = string.Empty;

        // Role Selection: "Student" or "Instructor" (Admin cannot be self-registered)
        [Required(ErrorMessage = "Val_RoleRequired")]
        public string SelectedRole { get; set; } = AppRoles.Student;

        // Optional fields if registering as an Instructor
        [MaxLength(120, ErrorMessage = "Val_MaxLength")]
        public string? InstructorTitleEn { get; set; }

        [MaxLength(120, ErrorMessage = "Val_MaxLength")]
        public string? InstructorTitleAr { get; set; }

        [MaxLength(500, ErrorMessage = "Val_MaxLength")]
        public string? InstructorBioEn { get; set; }

        [MaxLength(500, ErrorMessage = "Val_MaxLength")]
        public string? InstructorBioAr { get; set; }

        /// <summary>"I am 18 or older and accept the Terms and Privacy": required, checked in the controller and the command.</summary>
        public bool AcceptTerms { get; set; }

        public string? WebsiteHoneypot { get; set; }

        /// <summary>The return link after registration (checked with Url.IsLocalUrl in the controller).</summary>
        public string? ReturnUrl { get; set; }
    }
}
