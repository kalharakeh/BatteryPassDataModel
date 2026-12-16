// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Net.Mail;

namespace BatteryPassWeb.Services;

/// <summary>
/// "Forgot password?" without e-mail from the app (decision 144): the log-in page shows a <c>mailto:</c> link that opens the
/// person's own mail program with a ready request to the password helper (PASSWORD_HELP_EMAIL, or BatteryPass:
/// PasswordHelpEmail in appsettings.json). An admin then sets a temporary password. With no helper address, the page says to
/// ask a Battery Pass administrator.
/// </summary>
public static class PasswordHelp
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    public const string Setting = "PASSWORD_HELP_EMAIL";

    public const string Subject = "Battery Pass: please reset my password";
    public const string BodyStart = "Please reset the Battery Pass password for: ";
    public const string Line = "Forgot your password? E-mail us and we'll set a temporary one for you.";
    public const string LinkText = "E-mail a password request";
    public const string NoHelper = "Ask your Battery Pass administrator to set a temporary password for you.";

    /// <summary>The helper's address when the setting is one plain e-mail address; otherwise empty (the page then says to ask an administrator).</summary>
    public static string Address(string? setting)
    {
        var value = (setting ?? string.Empty).Trim();
        if (value.Length == 0 || value.Length > 254 || value.Any(character => char.IsControl(character) || char.IsWhiteSpace(character))
            || value.IndexOfAny(['?', '&', '#', '<', '>', '"', '\'', ',', ';', '%', '/', '\\']) >= 0)
        {
            return string.Empty;
        }

        try
        {
            var address = new MailAddress(value);
            return string.Equals(address.Address, value, StringComparison.Ordinal) && string.IsNullOrEmpty(address.DisplayName) ? value : string.Empty;
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// The ready e-mail as a <c>mailto:</c> link: the subject, and the body with what the person typed in the e-mail box (left
    /// for them to fill in when they typed nothing). Null when there is no helper address. Every part is URL-encoded.
    /// </summary>
    public static string? MailTo(string? helperAddress, string? typedEmail)
    {
        var address = Address(helperAddress);
        if (address.Length == 0)
        {
            return null;
        }

        var typed = (typedEmail ?? string.Empty).Trim();
        if (typed.Length > 254 || typed.Any(char.IsControl))
        {
            typed = string.Empty;
        }

        return $"mailto:{address}?subject={Uri.EscapeDataString(Subject)}&body={Uri.EscapeDataString(BodyStart + typed)}";
    }
}
