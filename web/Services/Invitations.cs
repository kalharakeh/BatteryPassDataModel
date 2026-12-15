// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

/// <summary>What happened to an invitation: whether its e-mail went out, and until when its one-time password works.</summary>
public sealed record InvitationOutcome(bool Invited, bool Sent, DateTimeOffset ValidUntil)
{
    // Designed and written by Kassem Al-Harakeh.
    public static readonly InvitationOutcome NotInvited = new(false, false, default);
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
/// Inviting a person by e-mail (decisions 51 and 77, finding U15): "Add user" makes the account without a password, and
/// the app e-mails a one-time password through the same flow as "Forgot password"; at the first sign-in the person chooses
/// their own password. The invitation lasts <see cref="Days"/> days. An account carries its open invitation in the fields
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

    public const string Added = "User added. They get an e-mail with a one-time password that works for 7 days.";
    public const string SentAgain = "A new invitation was sent. The one-time password in the earlier e-mail no longer works.";
    public const string CouldNotSend = "The invitation e-mail could not be sent. Use 'Send a new invitation' later.";
    public const string NoOpenInvitation = "This person has already chosen a password, so there is no invitation to send.";

    public const string ExpiredWords = "Invitation expired";
    public const string NotSentWords = "Invitation not sent";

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
