// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

public enum FirstTeamAccountOutcome
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    /// <summary>The setting is empty: nothing to do.</summary>
    NotSet,

    /// <summary>The setting holds something the app would not take as one e-mail address for an account.</summary>
    NotAnAddress,

    /// <summary>The database has a team account already: the setting does nothing.</summary>
    TeamAccountExists,

    /// <summary>An account with that address exists but is not on the team: it is left as it is.</summary>
    AddressInUse,

    /// <summary>This start made the account.</summary>
    Created,

    /// <summary>The app has no database connection.</summary>
    NoDatabase,

    /// <summary>
    /// The account this setting made earlier is still there but no longer on the team, and no team account is left: it is
    /// left as it is (a setting never gives team access back), and the log says what to do.
    /// </summary>
    FirstAccountNoLongerOnTheTeam,

    /// <summary>Recovery: the account named by the setting is a team account; see the password outcome.</summary>
    Recovery,

    /// <summary>Recovery: no account has that address.</summary>
    RecoveryNoSuchAccount,

    /// <summary>Recovery: the account with that address is not a team account, so the setting never touches it.</summary>
    RecoveryNotATeamAccount,
}

/// <summary>What the start did with FIRST_TEAM_ACCOUNT_PASSWORD (decision 144).</summary>
public enum FirstTeamPasswordOutcome
{
    /// <summary>No password setting, or nothing it applies to.</summary>
    None,

    /// <summary>The temporary password was set from the setting.</summary>
    Set,

    /// <summary>The setting is shorter than a password may be: nothing was set.</summary>
    TooShort,

    /// <summary>Recovery: this same value was set at an earlier start, so it is not set again.</summary>
    AlreadySet,

    /// <summary>Recovery is on but there is no password setting.</summary>
    Missing,
}

public sealed record FirstTeamAccountResult(FirstTeamAccountOutcome Outcome, string Email)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public FirstTeamPasswordOutcome Password { get; init; } = FirstTeamPasswordOutcome.None;

    /// <summary>When the temporary password set at this start stops working.</summary>
    public DateTimeOffset? PasswordValidUntil { get; init; }

    /// <summary>TEAM_ACCOUNT_RECOVERY is on: the log warns at every start until the recovery settings are removed.</summary>
    public bool RecoveryOn { get; init; }

    /// <summary>A password setting was given without an address: it does nothing.</summary>
    public bool PasswordWithoutAddress { get; init; }

    /// <summary>
    /// The one line the start-up log says about the step, or null when there is nothing to say. Only the address, never a
    /// password, a token or a link; for a refused setting not even the setting, which may hold anything.
    /// </summary>
    public string? LogLine => Outcome switch
    {
        FirstTeamAccountOutcome.Created when Password == FirstTeamPasswordOutcome.Set =>
            $"The first team account was created for {Email}, with the temporary password from {FirstTeamAccount.PasswordSetting} (it works until {Until}; at the first log-in they choose their own). Remove {FirstTeamAccount.PasswordSetting} now.",
        FirstTeamAccountOutcome.Created when Password == FirstTeamPasswordOutcome.TooShort =>
            $"The first team account was created for {Email}, with no password: {FirstTeamAccount.PasswordSetting} is shorter than {AuthService.MinimumPasswordLength} characters. Set {FirstTeamAccount.PasswordSetting} and {FirstTeamAccount.RecoverySetting}=true, then start the app again.",
        FirstTeamAccountOutcome.Created =>
            $"The first team account was created for {Email}, with no password: set {FirstTeamAccount.PasswordSetting} and {FirstTeamAccount.RecoverySetting}=true, then start the app again (the app sends no e-mail).",
        FirstTeamAccountOutcome.TeamAccountExists => $"{FirstTeamAccount.Setting} is ignored: a team account exists.",
        FirstTeamAccountOutcome.NotAnAddress =>
            $"{FirstTeamAccount.Setting} is ignored: it is not one e-mail address that the app takes for an account. {EmailAddressRule.Words}",
        FirstTeamAccountOutcome.AddressInUse =>
            $"{FirstTeamAccount.Setting} is ignored: an account with {Email} exists that is not on the team, and a setting never changes an account's role. Use another address, or have that account deleted first.",
        FirstTeamAccountOutcome.FirstAccountNoLongerOnTheTeam =>
            $"{FirstTeamAccount.Setting} is ignored: the account it made earlier, {Email}, is no longer on the team and no team account is left. "
            + $"A setting never gives team access back. Delete that account in the database (collection users, _id \"{FirstTeamAccount.AccountId}\") and start the app again: the account is then made anew, with no password, for the address in the setting.",
        FirstTeamAccountOutcome.Recovery => Password switch
        {
            FirstTeamPasswordOutcome.Set => $"Recovery: a temporary password from {FirstTeamAccount.PasswordSetting} was set for the team account {Email} (it works until {Until}; at the next log-in they choose their own). Its old password no longer works.",
            FirstTeamPasswordOutcome.AlreadySet => $"Recovery: {FirstTeamAccount.PasswordSetting} was already set for {Email} at an earlier start; it is not set again.",
            FirstTeamPasswordOutcome.TooShort => $"Recovery did nothing: {FirstTeamAccount.PasswordSetting} is shorter than {AuthService.MinimumPasswordLength} characters.",
            _ => $"Recovery did nothing: {FirstTeamAccount.PasswordSetting} is not set.",
        },
        FirstTeamAccountOutcome.RecoveryNoSuchAccount => $"Recovery did nothing: there is no account with {Email}.",
        FirstTeamAccountOutcome.RecoveryNotATeamAccount => $"Recovery did nothing: {Email} is not a team account, and recovery only sets a password for a team account.",
        FirstTeamAccountOutcome.NotSet when PasswordWithoutAddress => $"{FirstTeamAccount.PasswordSetting} is ignored without {FirstTeamAccount.Setting}.",
        _ => null,
    };

    /// <summary>The warning the start-up log repeats at every start while recovery is on.</summary>
    public string? Warning => RecoveryOn
        ? $"{FirstTeamAccount.RecoverySetting} is set: remove the recovery settings ({FirstTeamAccount.RecoverySetting} and {FirstTeamAccount.PasswordSetting}) from the environment properties now."
        : null;

    private string Until => PasswordValidUntil?.UtcDateTime.ToString("d MMMM yyyy, HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>
/// The first team account on a database that has none (the manager's decision 78). In Production the fallback admin can't
/// be on, so a new live database has nobody who could sign in. With FIRST_TEAM_ACCOUNT_EMAIL set and no team account in
/// the database, the app makes one for that address; with FIRST_TEAM_ACCOUNT_PASSWORD too (decision 144: the app sends no
/// e-mail) that password becomes its temporary password, for 7 days, changed at the first log-in. A team account that
/// exists makes the setting do nothing.
/// <para>
/// A lone team admin who forgot their password: with TEAM_ACCOUNT_RECOVERY=true as well, the start sets the password
/// setting as a temporary password on the existing team account with that address, once for each value (a hash of the
/// value is kept, so a restart doesn't set it again), and the log warns at every start until the settings are removed.
/// The password is never logged and never stored as it is.
/// </para>
/// </summary>
public sealed class FirstTeamAccount(MongoContext mongoContext, ApplicationAuditService audit, AuthService? auth = null)
{
    // (Battery Pass; K. Al-Harakeh)
    public const string Setting = "FIRST_TEAM_ACCOUNT_EMAIL";

    /// <summary>The first team account's temporary password, or the recovery's (decision 144).</summary>
    public const string PasswordSetting = "FIRST_TEAM_ACCOUNT_PASSWORD";

    /// <summary>"true": set the password setting on the existing team account named by <see cref="Setting"/>.</summary>
    public const string RecoverySetting = "TEAM_ACCOUNT_RECOVERY";

    /// <summary>The hash of the last value recovery set on the account: the same value is not set again.</summary>
    public const string RecoveryMarkerField = "teamRecoveryPasswordHash";

    public const string CreatedEvent = "account.firstTeamAccountCreated";

    public const string PasswordSetEvent = "security.password.temporarySetAtStart";

    /// <summary>
    /// The account's fixed id: the database allows one document with it, so instances that start at the same moment can't
    /// make two accounts, whatever they each saw a moment before.
    /// </summary>
    public const string AccountId = "first-team-account";

    private readonly AuthService _auth = auth ?? new AuthService(mongoContext, Options.Create(new BatteryPassOptions()), audit: audit);

    /// <summary>
    /// A team account exactly as the app treats one (PL round two, point 3): not a demo account, and "admin" in its list of
    /// roles, written just so. Sign-in gives such an account the team's rights and no other (see the team pages' own count of
    /// team accounts); a role in other capitals, a demo account or roles that are not a list never act as the team.
    /// </summary>
    public static bool IsTeamAccount(BsonDocument user) =>
        !ClusterRepository.IsDemo(user)
        && AccessControlService.RolesOf(user).Contains(AccessControlService.RoleAdmin, StringComparer.Ordinal);

    public Task<FirstTeamAccountResult> RunAsync(string? setting, CancellationToken cancellationToken = default) =>
        RunAsync(setting, null, false, cancellationToken);

    public async Task<FirstTeamAccountResult> RunAsync(string? setting, string? password, bool recovery, CancellationToken cancellationToken = default)
    {
        var result = await RunStepAsync(setting, password, recovery, cancellationToken);
        return result with
        {
            RecoveryOn = recovery,
            PasswordWithoutAddress = string.IsNullOrWhiteSpace(setting) && !string.IsNullOrWhiteSpace(password),
        };
    }

    private async Task<FirstTeamAccountResult> RunStepAsync(string? setting, string? password, bool recovery, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return new(FirstTeamAccountOutcome.NotSet, string.Empty);
        }

        // The same rule as for any account: an address it would refuse makes an account nobody could use.
        if (EmailAddressRule.Problem(setting) is not null)
        {
            return new(FirstTeamAccountOutcome.NotAnAddress, string.Empty);
        }

        var email = ClusterRepository.NormalizeEmail(setting);
        if (mongoContext.Database is not { } database)
        {
            return new(FirstTeamAccountOutcome.NoDatabase, email);
        }

        if (recovery)
        {
            return await RecoverAsync(database, email, password, cancellationToken);
        }

        var users = database.GetCollection<BsonDocument>("users");
        var candidates = await users
            .Find(Builders<BsonDocument>.Filter.AnyEq("roles", AccessControlService.RoleAdmin))
            .ToListAsync(cancellationToken);
        if (candidates.Any(IsTeamAccount))
        {
            return new(FirstTeamAccountOutcome.TeamAccountExists, email);
        }

        if (await FirstAccountAsync(users, cancellationToken) is { } earlier)
        {
            return earlier;
        }

        if (await ClusterRepository.FindUserAsync(database, email, cancellationToken) is { } existing)
        {
            // An instance that started a moment earlier may have made the team account since the look above.
            return new(IsTeamAccount(existing) ? FirstTeamAccountOutcome.TeamAccountExists : FirstTeamAccountOutcome.AddressInUse, email);
        }

        var now = DateTime.UtcNow.ToString("O");
        try
        {
            var made = await users.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", AccountId),
                Builders<BsonDocument>.Update
                    .SetOnInsert("email", email)
                    .SetOnInsert("name", email)
                    .SetOnInsert("roles", new BsonArray { AccessControlService.RoleAdmin })
                    .SetOnInsert("createdAt", now)
                    .SetOnInsert("updatedAt", now),
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
            if (made.UpsertedId is null)
            {
                return await FirstAccountAsync(users, cancellationToken) ?? new(FirstTeamAccountOutcome.TeamAccountExists, email);
            }
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return await FirstAccountAsync(users, cancellationToken) ?? new(FirstTeamAccountOutcome.TeamAccountExists, email);
        }

        await audit.AppendApplicationAuditEventAsync(
            CreatedEvent,
            "start-up",
            "system",
            "start-up",
            $"The first team account was created for {email}. It has no password.",
            new BsonDocument { ["email"] = email, ["setting"] = Setting },
            "account",
            email,
            cancellationToken: cancellationToken);

        var created = new FirstTeamAccountResult(FirstTeamAccountOutcome.Created, email);
        if (string.IsNullOrWhiteSpace(password))
        {
            return created;
        }

        if (AuthService.NewPasswordProblem(password.Trim()) is not null)
        {
            return created with { Password = FirstTeamPasswordOutcome.TooShort };
        }

        var given = await SetTemporaryPasswordAsync(database, email, password, "Temporary password set at start (first team account).", cancellationToken);
        return given is null ? created : created with { Password = FirstTeamPasswordOutcome.Set, PasswordValidUntil = given.ValidUntil };
    }

    /// <summary>
    /// TEAM_ACCOUNT_RECOVERY: the password setting becomes the temporary password of the existing team account with this
    /// address, once for each value. Any other account is never touched.
    /// </summary>
    private async Task<FirstTeamAccountResult> RecoverAsync(IMongoDatabase database, string email, string? password, CancellationToken cancellationToken)
    {
        // Battery Pass - Kassem Al-Harakeh
        if (await ClusterRepository.FindUserAsync(database, email, cancellationToken) is not { } user)
        {
            return new(FirstTeamAccountOutcome.RecoveryNoSuchAccount, email);
        }

        if (!IsTeamAccount(user))
        {
            return new(FirstTeamAccountOutcome.RecoveryNotATeamAccount, email);
        }

        var recovery = new FirstTeamAccountResult(FirstTeamAccountOutcome.Recovery, email);
        if (string.IsNullOrWhiteSpace(password))
        {
            return recovery with { Password = FirstTeamPasswordOutcome.Missing };
        }

        var value = password.Trim();
        if (AuthService.NewPasswordProblem(value) is not null)
        {
            return recovery with { Password = FirstTeamPasswordOutcome.TooShort };
        }

        if (user.GetValue(RecoveryMarkerField, BsonNull.Value) is { IsString: true } marker && BCrypt.Net.BCrypt.Verify(value, marker.AsString))
        {
            return recovery with { Password = FirstTeamPasswordOutcome.AlreadySet };
        }

        // Its own password goes first (the person forgot it; whoever knows it may not use it), as with "Set a temporary password".
        await new ClusterRepository(mongoContext).RemovePasswordAsync(email, cancellationToken);
        var given = await SetTemporaryPasswordAsync(database, email, value, "Temporary password set at start (recovery).", cancellationToken);
        if (given is null)
        {
            return recovery;
        }

        await database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", user["_id"]),
            Builders<BsonDocument>.Update.Set(RecoveryMarkerField, BCrypt.Net.BCrypt.HashPassword(value)),
            cancellationToken: cancellationToken);
        return recovery with { Password = FirstTeamPasswordOutcome.Set, PasswordValidUntil = given.ValidUntil };
    }

    private async Task<OneTimePassword?> SetTemporaryPasswordAsync(IMongoDatabase database, string email, string password, string message, CancellationToken cancellationToken)
    {
        var given = await _auth.IssueTemporaryPasswordAsync(email, password, cancellationToken);
        if (given is null)
        {
            return null;
        }

        await audit.AppendApplicationAuditEventAsync(
            PasswordSetEvent,
            "start-up",
            "system",
            "start-up",
            message,
            new BsonDocument { ["email"] = email, ["setBy"] = PasswordSetting, ["validUntil"] = given.ValidUntil.ToString("O") },
            "user",
            email,
            cancellationToken: cancellationToken);
        return given;
    }

    /// <summary>
    /// What the account this setting made earlier says, if it is still there: on the team (another instance made it a moment
    /// ago), or no longer on the team. Null when there is no such account.
    /// </summary>
    private static async Task<FirstTeamAccountResult?> FirstAccountAsync(IMongoCollection<BsonDocument> users, CancellationToken cancellationToken)
    {
        var record = await users.Find(Builders<BsonDocument>.Filter.Eq("_id", AccountId)).FirstOrDefaultAsync(cancellationToken);
        if (record is null)
        {
            return null;
        }

        var address = record.GetValue("email", string.Empty).ToString() ?? string.Empty;
        return IsTeamAccount(record)
            ? new(FirstTeamAccountOutcome.TeamAccountExists, address)
            : new(FirstTeamAccountOutcome.FirstAccountNoLongerOnTheTeam, address);
    }
}
