using System.ComponentModel.DataAnnotations;

namespace Madarik.WebUI.Models.Account
{
    public sealed class ForgotPasswordViewModel
    {
        [Required(ErrorMessage = "Val_ForgotEmailRequired")]
        [EmailAddress(ErrorMessage = "Val_Email")]
        public string Email { get; set; } = string.Empty;
        public string? WebsiteHoneypot { get; set; }
    }
}
