// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Models.ViewModels;

public sealed class LoginViewModel
{
    // Original work of Kassem Al-Harakeh.
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string ReturnUrl { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;

    /// <summary>Where "Forgot password?" addresses its ready e-mail (decision 144); empty: ask an administrator.</summary>
    public string PasswordHelpEmail { get; set; } = string.Empty;
}
