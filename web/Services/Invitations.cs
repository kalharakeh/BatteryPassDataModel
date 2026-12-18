// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

/// <summary>What happened to an invitation: its one-time password, to show once, and until when it works.</summary>
public sealed record InvitationOutcome(bool Invited, OneTimePassword? Password, DateTimeOffset ValidUntil)
{
    // Designed and written by Kassem Al-Harakeh.
    public static readonly InvitationOutcome NotInvited = new(false, null, default);
}

/// <summary>
/// A one-time password just given (decision 144): an invitation's or a temporary one an admin set. The page shows it once
/// to the admin; it is stored only as a hash and never written to a log, an audit line or an address.
/// </summary>
public sealed record OneTimePassword(string Email, string Name, string Password, DateTimeOffset ValidUntil)
{
    // Kassem Al-Harakeh - Battery Pass.
    /// <summary>Never the password: a record would otherwise print it wherever it is written out.</summary>
    public override string ToString() => $"OneTimePassword {{ Email = {Email}, ValidUntil = {ValidUntil:O} }}";
}

/// <summary>The kinds of one-time password the app stores (passwordResetRequests.kind).</summary>
public static class OneTimePasswordKinds
{
    // Battery Pass, by Kassem Al-Harakeh.
    /// <summary>An invitation's first password (decision 51).</summary>
    public const string Invite = "invite";

    /// <summary>A temporary password an admin set (decision 144).</summary>
    public const string Temporary = "temporary";

    /// <summary>A "Forgot password" mail's, from before decision 144; old ones are only read.</summary>
    public const string Reset = "reset";
}

/// <summary>What using a one-time password did.</summary>
public enum OneTimePasswordUse
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    Refused,
    PasswordChanged,

    /// <summary>The one-time password ended an open invitation: the person chose their first password.</summary>
    FirstPasswordChosen,
}

/// <summary>
/// Inviting a person (decisions 51, 77 and 144, finding U15): "Add user" makes the account without a password and a one-time
/// password, which the admin's page shows once and the admin gives to the person (the app sends no e-mail); at the first
/// sign-in the person chooses their own password. The invitation lasts <see cref="Days"/> days. An account carries its open invitation in the fields
/// below until a password is set for it in any way; an account without them (every account made before) shows nothing.
/// </summary>
public static class Invitations
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>How long an invitation's one-time password works (the manager's assumption: one constant).</summary>
    public const int Days = 7;

    public const string InvitedAtField = "invitedAt";
    public const string InvitedUntilField = "invitedUntil";
    public const string SentField = "invitationSent";
    public const string ExpiredTriedOnField = "invitationExpiredTriedOn";

    public const string InvitedEvent = "security.invitation.sent";
    public const string ResentEvent = "security.invitation.resent";
    public const string ExpiredTriedEvent = "security.invitation.expiredUsed";
    public const string AcceptedEvent = "security.invitation.accepted";

    public const string Added = "User added.";
    public const string MadeAgain = "A new one-time password was made. The earlier one no longer works.";
    public const string NoOpenInvitation = "This person has already chosen a password, so there is no one-time password to make. Use 'Set a temporary password' instead.";

    public const string ExpiredWords = "Invitation expired";

    /// <summary>An invitation whose e-mail couldn't go out (before decision 144): the person never got its password.</summary>
    public const string NotSentWords = "One-time password not given yet";

    /// <summary>The line above a new account's one-time password, shown once to the admin (decision 144).</summary>
    public static string GiveLine(OneTimePassword password) =>
        $"Give this one-time password to {password.Name}. It works until {When(password.ValidUntil)} (UTC); at the first log-in they choose their own.";

    /// <summary>The line above a temporary password an admin set, shown once (decision 144).</summary>
    public static string GiveTemporaryLine(OneTimePassword password) =>
        $"Give this temporary password to {password.Name}. It works until {When(password.ValidUntil)} (UTC); at the next log-in they choose their own.";

    private static string When(DateTimeOffset value) =>
        value.UtcDateTime.ToString("d MMMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>Whether the account has an invitation it hasn't taken up yet (whether or not it has expired).</summary>
    public static bool IsOpen(BsonDocument? user) =>
        user is not null && user.Contains(InvitedAtField) && user.Contains(InvitedUntilField);

    /// <summary>When the account's open invitation stops working, or null.</summary>
    public static DateTimeOffset? Until(BsonDocument? user) =>
        IsOpen(user) && DateTimeOffset.TryParse(BsonHelpers.GetString(user!, InvitedUntilField), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var until)
            ? until
            : null;

    /// <summary>The account's state on the users lists: invited (until when), expired, not sent; or null once they signed in.</summary>
    public static string? StateWords(BsonDocument? user, DateTimeOffset now)
    {
        if (!IsOpen(user))
        {
            return null;
        }

        if (user!.GetValue(SentField, true) is { IsBoolean: true, AsBoolean: false })
        {
            return NotSentWords;
        }

        return Until(user) is { } until && until > now
            ? $"Invited, not logged in yet (until {TimeZoneInfo.ConvertTime(until, TimeZoneInfo.Local).ToString("d MMM yyyy", English)})"
            : ExpiredWords;
    }

    /// <summary>The fields that end an open invitation: written wherever a password is set for the account.</summary>
    public static UpdateDefinition<BsonDocument> Close() =>
        Builders<BsonDocument>.Update
            .Unset(InvitedAtField)
            .Unset(InvitedUntilField)
            .Unset(SentField)
            .Unset(ExpiredTriedOnField);
}
