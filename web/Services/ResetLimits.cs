// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Services;

/// <summary>What one "Forgot password" request did; the page's answer is the same for every one.</summary>
public enum PasswordResetOutcome
{
    // Author: Kassem Al-Harakeh.
    /// <summary>No account has the address, or it isn't one: nothing is stored, mailed or logged.</summary>
    NoAccount,

    /// <summary>A one-time password was made for the account (its mail may still have failed).</summary>
    Issued,

    /// <summary>Over the account's limit: nothing was made or mailed.</summary>
    Limited,

    /// <summary>Over the limit, and the first time this hour: the audit log noted it (nothing else was written).</summary>
    LimitedNoted,
}

/// <summary>
/// Weak spot W19: "Forgot password" mails an account at most <see cref="PerHour"/> times an hour and <see cref="PerDay"/>
/// times in 24 hours, whoever asks. Invitations don't count. The per-network limit on the sign-in pages stays as well.
/// </summary>
public static class ResetLimits
{
    // Designed and written by Kassem Al-Harakeh.
    public const int PerHour = 3;
    public const int PerDay = 10;
    public const string LimitedEvent = "security.passwordReset.limited";

    /// <summary>The time (the app's clock) in the "limited" audit line's details; one line per account and hour at most.</summary>
    public const string NotedAtField = "notedAt";
}
