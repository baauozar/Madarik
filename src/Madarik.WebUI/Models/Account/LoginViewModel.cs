using System.ComponentModel.DataAnnotations;

namespace Madarik.WebUI.Models.Account
{
    // ErrorMessage values are SharedResource keys (AddDataAnnotationsLocalization in Program.cs).
    public sealed class LoginViewModel
    {
        [Required(ErrorMessage = "Val_EmailRequired")]
        [EmailAddress(ErrorMessage = "Val_Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Val_PasswordRequired")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; }
        public string? ReturnUrl { get; set; }
        public string? WebsiteHoneypot { get; set; }
    }
}
