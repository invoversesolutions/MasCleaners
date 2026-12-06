using System.ComponentModel.DataAnnotations;

namespace MasCleaners.ViewModels.Account
{
    public class ResendConfirmationEmailVM
    {
        [Required(ErrorMessage = "Please enter your email address.")]
        [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
        [Display(Name = "Email Address")]
        public string Email { get; set; } = string.Empty;
    }
}