using System.Security.Claims;
using System.Security.Cryptography;
using BatteryPassWeb.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

public enum LoginAuthenticationStatus
{
    Invalid,
    Authenticated,
    RequiresTemporaryPasswordChange,

    /// <summary>The address is locked after too many wrong passwords (finding W4); said as a wrong password plus "try again later".</summary>
    Locked
}

public sealed class LoginAuthenticationResult
{
    public LoginAuthenticationStatus Status { get; init; }
    public ClaimsPrincipal? Principal { get; init; }
    public string Email { get; init; } = string.Empty;

    public static LoginAuthenticationResult Invalid() => new()
    {
        Status = LoginAuthenticationStatus.Invalid
    };

    public static LoginAuthenticationResult Locked() => new()
    {
        Status = LoginAuthenticationStatus.Locked
    };

    public static LoginAuthenticationResult Authenticated(ClaimsPrincipal principal) => new()
    {
        Status = LoginAuthenticationStatus.Authenticated,
        Principal = principal,
        Email = AccessControlService.CurrentEmail(principal)
    };

    public static LoginAuthenticationResult RequiresTemporaryPasswordChange(string email) => new()
    {
        Status = LoginAuthenticationStatus.RequiresTemporaryPasswordChange,
        Email = email
    };
}

/// <summary>What the next request does with an open session (finding S02): goes on, goes on with fresh rights, or is signed out.</summary>
public sealed record SessionCheck(bool SignOut, ClaimsPrincipal? Fresh)
{
    public static readonly SessionCheck Unchanged = new(false, null);
    public static readonly SessionCheck Ended = new(true, null);
}

public sealed class AuthService
{
    /// <summary>A short mark of the password a session signed in with; another password ends the session (finding S02).</summary>
    public const string PasswordStampClaim = "bp:password-stamp";

    /// <summary>Marks a session of the fallback admin, which has no account in the database.</summary>
    public const string FallbackClaim = "bp:fallback";

    public const int MinimumPasswordLength = 12;
    public const string PasswordRuleLine = "At least 12 characters.";
    public const string PasswordTooShort = "Use at least 12 characters for the new password.";
    public const string CurrentPasswordNeeded = "Type your current password to change your password or e-mail.";
    public const string CurrentPasswordWrong = "That isn't your current password.";

    /// <summary>Finding S06: why a typed new password can't be used, or null.</summary>
    public static string? NewPasswordProblem(string? password) =>
        string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength ? PasswordTooShort : null;

    /// <summary>
    /// Whether <paramref name="password"/> is this account's current password (the fallback admin's included). The Account
    /// page's check counts and is limited for its own session's sender only (H1 round two): what other senders did never
    /// blocks it.
    /// </summary>
    public async Task<bool> IsCurrentPasswordAsync(string email, string password, string? sender, CancellationToken cancellationToken = default) =>
        (await AuthenticateCoreAsync(email, password, sender, accountPage: true, cancellationToken)).Status == LoginAuthenticationStatus.Authenticated;

    public Task<bool> IsCurrentPasswordAsync(string email, string password, CancellationToken cancellationToken = default) =>
        IsCurrentPasswordAsync(email, password, sender: null, cancellationToken);

    private readonly MongoContext _mongoContext;
    private readonly BatteryPassOptions _options;
    private readonly IEmailSender _emailSender;

    private readonly BatteryPassWeb.Dpp.Demo.DemoDataSwitch _demoData;
    private readonly TimeProvider _clock;

    private readonly ApplicationAuditService? _audit;

    public AuthService(MongoContext mongoContext, IOptions<BatteryPassOptions> options, IEmailSender emailSender, BatteryPassWeb.Dpp.Demo.DemoDataSwitch? demoData = null, TimeProvider? clock = null, ApplicationAuditService? audit = null)
    {
        _audit = audit;
        _mongoContext = mongoContext;
        _options = options.Value;
        _emailSender = emailSender;
        _demoData = demoData ?? BatteryPassWeb.Dpp.Demo.DemoDataSwitch.On;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>A hash nobody has the password of: an address with no account costs the same time as one with an account (finding W4).</summary>
    private static readonly string NoAccountHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"));

    private long _dummyChecks;

    /// <summary>How many password checks against the hash nobody has the password of this service has run; the tests read it (FU3).</summary>
    public long DummyChecks => Interlocked.Read(ref _dummyChecks);

    private long _passwordChecks;

    /// <summary>How many password checks (real or dummy) this service has run on the sign-in path; the tests read it (FU round two, 6).</summary>
    public long PasswordChecks => Interlocked.Read(ref _passwordChecks);

    /// <summary>One password check; every sign-in runs the same number of them, whether or not the account exists.</summary>
    private bool Check(string password, string hash)
    {
        Interlocked.Increment(ref _passwordChecks);
        return BCrypt.Net.BCrypt.Verify(password, hash);
    }

    /// <summary>One password check that can't succeed, as long as a real one.</summary>
    private void DummyCheck(string password)
    {
        _ = Check(password, NoAccountHash);
        Interlocked.Increment(ref _dummyChecks);
    }

    /// <summary>A demo account (marked by the demo data) when this site's demo data is switched off: it can't sign in (finding R03).</summary>
    private bool IsSwitchedOffDemoAccount(BsonDocument user) =>
        !_demoData.Enabled && user.GetValue(BatteryPassWeb.Dpp.Demo.DemoDataService.AccountMark, false) is { IsBoolean: true, AsBoolean: true };

    public Task<ClaimsPrincipal?> AuthenticateAsync(string email, string password, CancellationToken cancellationToken = default) =>
        AuthenticateAsync(email, password, sender: null, cancellationToken);

    /// <param name="sender">The client address, as the rate limiter sees it (H1 round two): the lock counts per account and sender.</param>
    public async Task<ClaimsPrincipal?> AuthenticateAsync(string email, string password, string? sender, CancellationToken cancellationToken = default)
    {
        var result = await AuthenticateLoginAsync(email, password, sender, cancellationToken);
        return result.Status == LoginAuthenticationStatus.Authenticated ? result.Principal : null;
    }

    public Task<LoginAuthenticationResult> AuthenticateLoginAsync(string email, string password, CancellationToken cancellationToken = default) =>
        AuthenticateLoginAsync(email, password, sender: null, cancellationToken);

    /// <param name="sender">The client address, as the rate limiter sees it (H1 round two): the lock counts per account and sender.</param>
    public Task<LoginAuthenticationResult> AuthenticateLoginAsync(string email, string password, string? sender, CancellationToken cancellationToken = default) =>
        AuthenticateCoreAsync(email, password, sender, accountPage: false, cancellationToken);

    /// <summary>
    /// The one password check: the sign-in page, the sign-in API and the Account page's current password. H1 round two: a
    /// temporary password is looked at before any lock and is never refused by one; then this sender's own lock; then,
    /// except for the Account page (an open session) and a sender that signed in to the account before, the lock of the
    /// account as a whole; then the password. A refusal costs one password check, as a wrong password does.
    /// </summary>
    private async Task<LoginAuthenticationResult> AuthenticateCoreAsync(string email, string password, string? sender, bool accountPage, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return LoginAuthenticationResult.Invalid();
        }

        // Finding W6: an address that is too long or holds a line break or other control character is no sign-in.
        if (!EmailAddressRule.IsClean(email))
        {
            return LoginAuthenticationResult.Invalid();
        }

        var normalizedEmail = ClusterRepository.NormalizeEmail(email);
        BsonDocument? user = null;
        var database = _mongoContext.Database;
        try
        {
            if (database != null)
            {
                user = await ClusterRepository.FindUserAsync(database, email, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            database = null; // the database is out of reach: only the fallback admin can sign in, as before
        }

        if (user != null && IsSwitchedOffDemoAccount(user))
        {
            DummyCheck(password); // two checks, as every other refusal costs
            DummyCheck(password);
            return LoginAuthenticationResult.Invalid();
        }

        // "Forgot password": the temporary password is the owner's way back, so no lock ever stands in front of it.
        // One password check for this step whether or not the account has an active request, so that pressing "Forgot password"
        // for an address can't be told from the time a wrong sign-in takes (FU round two, 6).
        if (await IsActiveTemporaryPasswordAsync(normalizedEmail, password, user, cancellationToken))
        {
            return LoginAuthenticationResult.RequiresTemporaryPasswordChange(normalizedEmail);
        }

        var account = SignInAttempts.AccountKey(user, email);
        var from = SignInAttempts.SenderKey(sender);
        var now = _clock.GetUtcNow().UtcDateTime;
        if (database != null && await LockedAsync(database, account, from, now, accountPage, cancellationToken))
        {
            DummyCheck(password); // as long as a password check
            return LoginAuthenticationResult.Locked();
        }

        var result = CheckPassword(user, normalizedEmail, password, database != null);
        if (result.Status == LoginAuthenticationStatus.Authenticated)
        {
            result = user is null ? result : LoginAuthenticationResult.Authenticated(await PrincipalForAsync(user, cancellationToken));
            await ChangeCountAsync(() => SignInAttempts.SignedInAsync(database!, account, from, now, cancellationToken), database);
        }
        else
        {
            await ChangeCountAsync(() => SignInAttempts.RecordWrongAsync(database!, account, from, now, cancellationToken), database);
        }

        return result;
    }

    private static async Task<bool> LockedAsync(IMongoDatabase database, string account, string sender, DateTime now, bool accountPage, CancellationToken cancellationToken)
    {
        try
        {
            return await SignInAttempts.IsSenderLockedAsync(database, account, sender, now, cancellationToken)
                || (!accountPage
                    && await SignInAttempts.IsAccountLockedAsync(database, account, now, cancellationToken)
                    && !await SignInAttempts.IsKnownSenderAsync(database, account, sender, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false; // a database error never keeps anyone out
        }
    }

    /// <summary>Writes the count; a database error here never changes the answer of the sign-in.</summary>
    private static async Task ChangeCountAsync(Func<Task> change, IMongoDatabase? database)
    {
        if (database == null)
        {
            return;
        }

        try
        {
            await change();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
        }
    }

    /// <summary>The account's own password, or the fallback admin's; one password check whether the account exists or not.</summary>
    private LoginAuthenticationResult CheckPassword(BsonDocument? user, string normalizedEmail, string password, bool databaseReached)
    {
        if (user != null)
        {
            var passwordHash = BsonHelpers.GetString(user, "passwordHash");
            if (string.IsNullOrWhiteSpace(passwordHash))
            {
                DummyCheck(password); // an account with no password yet answers as slowly as no account (FU3)
                return LoginAuthenticationResult.Invalid();
            }

            return Check(password, passwordHash)
                ? LoginAuthenticationResult.Authenticated(new ClaimsPrincipal())
                : LoginAuthenticationResult.Invalid();
        }

        if (databaseReached)
        {
            DummyCheck(password);
        }

        return CanUseDemoAdminFallback()
            && normalizedEmail.Equals(_options.DemoAdminEmail, StringComparison.OrdinalIgnoreCase)
            && password == _options.DemoAdminPassword
                ? LoginAuthenticationResult.Authenticated(FallbackPrincipal())
                : LoginAuthenticationResult.Invalid();
    }

    /// <summary>Clears every count and lock of the account with this address (a new password was set); its known senders stay.</summary>
    public static async Task ClearSignInCountsAsync(IMongoDatabase database, string email, CancellationToken cancellationToken = default)
    {
        try
        {
            var user = await ClusterRepository.FindUserAsync(database, email, cancellationToken);
            await SignInAttempts.ClearAccountAsync(database, SignInAttempts.AccountKey(user, email), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
        }
    }

    public async Task<ClaimsPrincipal?> CreatePrincipalForUserAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var normalizedEmail = ClusterRepository.NormalizeEmail(email);
        if (_mongoContext.Database != null)
        {
            var user = await ClusterRepository.FindUserAsync(_mongoContext.Database, email, cancellationToken);
            if (user != null)
            {
                return await PrincipalForAsync(user, cancellationToken);
            }
        }

        if (CanUseDemoAdminFallback()
            && normalizedEmail.Equals(_options.DemoAdminEmail, StringComparison.OrdinalIgnoreCase))
        {
            return FallbackPrincipal();
        }

        return null;
    }

    /// <summary>
    /// Finding S02: the open session <paramref name="session"/> against its account, on each request. A deleted account, a
    /// changed password or a fallback session whose address now has an account ends it; changed rights refresh it. A
    /// session from before this check (no password mark) counts as unchanged and gets the mark. A database error changes
    /// nothing.
    /// </summary>
    public async Task<SessionCheck> CheckSessionAsync(ClaimsPrincipal session, CancellationToken cancellationToken = default)
    {
        var email = AccessControlService.CurrentEmail(session);
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return SessionCheck.Unchanged;
        }

        try
        {
            return await CheckSessionAgainstAsync(session, email, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return SessionCheck.Unchanged;
        }
    }

    private async Task<SessionCheck> CheckSessionAgainstAsync(ClaimsPrincipal session, string email, CancellationToken cancellationToken)
    {
        var user = await ClusterRepository.FindUserAsync(_mongoContext.Database!, email, cancellationToken);

        var isFallbackAddress = email.Trim().Equals(_options.DemoAdminEmail?.Trim(), StringComparison.OrdinalIgnoreCase);
        var fallbackSession = session.HasClaim(claim => claim.Type == FallbackClaim)
            || (isFallbackAddress && session.FindFirst(PasswordStampClaim) is null && session.Identity?.Name == FallbackName);
        if (user is null)
        {
            return fallbackSession && isFallbackAddress && CanUseDemoAdminFallback() ? SessionCheck.Unchanged : SessionCheck.Ended;
        }

        if (IsSwitchedOffDemoAccount(user))
        {
            return SessionCheck.Ended;
        }

        if (fallbackSession)
        {
            // An account in the database with the fallback's address always wins over the fallback (finding R21).
            return SessionCheck.Ended;
        }

        var stamp = session.FindFirst(PasswordStampClaim)?.Value;
        if (stamp is not null && stamp != PasswordStamp(user))
        {
            return SessionCheck.Ended;
        }

        var fresh = await PrincipalForAsync(user, cancellationToken);
        return stamp is not null && SameRights(session, fresh) ? SessionCheck.Unchanged : new SessionCheck(false, fresh);
    }

    private static bool SameRights(ClaimsPrincipal session, ClaimsPrincipal fresh)
    {
        static string[] Roles(ClaimsPrincipal principal) =>
            principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value).Order(StringComparer.Ordinal).ToArray();

        return Roles(session).SequenceEqual(Roles(fresh))
            && session.Identity?.Name == fresh.Identity?.Name
            && AccessControlService.CurrentEmail(session) == AccessControlService.CurrentEmail(fresh);
    }

    /// <summary>A short mark of the stored password hash, kept in the (encrypted) session cookie.</summary>
    private static string PasswordStamp(BsonDocument user) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(BsonHelpers.GetString(user, "passwordHash"))))[..16];

    private const string FallbackName = "Demo Administrator";

    private ClaimsPrincipal FallbackPrincipal()
    {
        var principal = BuildPrincipal(_options.DemoAdminEmail, FallbackName, [AccessControlService.RoleAdmin]);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(FallbackClaim, "1"));
        return principal;
    }

    private async Task<ClaimsPrincipal> PrincipalForAsync(BsonDocument user, CancellationToken cancellationToken)
    {
        var roles = await RolesWithClusterAdminAsync(user, cancellationToken);
        var principal = BuildPrincipal(BsonHelpers.GetString(user, "email"), BsonHelpers.GetString(user, "name"), roles);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(PasswordStampClaim, PasswordStamp(user)));
        return principal;
    }

    /// <summary>The account's roles, with "clusterAdmin" when it administers a cluster (its memberships, whatever their capitals).</summary>
    private async Task<List<string>> RolesWithClusterAdminAsync(BsonDocument user, CancellationToken cancellationToken)
    {
        var roles = ExtractRoles(user).ToList();
        if (ClusterRepository.IsDemo(user))
        {
            // A demo account is never the team (finding R03): the team's pages act on every battery and every account.
            roles.RemoveAll(role => role.Equals(AccessControlService.RoleAdmin, StringComparison.OrdinalIgnoreCase));
            if (roles.Count == 0)
            {
                roles.Add(AccessControlService.RoleNormalUser);
            }
        }

        if (_mongoContext.Database != null && !roles.Contains(AccessControlService.RoleAdmin, StringComparer.OrdinalIgnoreCase))
        {
            var hasClusterAdminMembership = await _mongoContext.Database
                .GetCollection<BsonDocument>("clusterMemberships")
                .Find(
                    Builders<BsonDocument>.Filter.And(
                        ClusterRepository.MembershipsOf(BsonHelpers.GetString(user, "email")),
                        Builders<BsonDocument>.Filter.Eq("role", AccessControlService.RoleClusterAdmin)),
                    new FindOptions { Collation = ClusterRepository.IgnoreCase })
                .AnyAsync(cancellationToken);
            if (hasClusterAdminMembership)
            {
                roles.Add(AccessControlService.RoleClusterAdmin);
            }
        }

        return roles;
    }

    private bool CanUseDemoAdminFallback() =>
        _options.EnableDemoAdminFallback
        && !string.IsNullOrWhiteSpace(_options.DemoAdminEmail)
        && !string.IsNullOrWhiteSpace(_options.DemoAdminPassword);

    public async Task StorePasswordResetRequestAsync(string email, string remoteIp, CancellationToken cancellationToken = default)
    {
        await CreatePasswordResetAsync(email, remoteIp, string.Empty, cancellationToken);
    }

    /// <summary>The app's clock (the users lists compare an invitation's end with it).</summary>
    public DateTimeOffset UtcNow => _clock.GetUtcNow();

    /// <summary>
    /// "Forgot password": a one-time password for 60 minutes, mailed to the account. Nothing is stored, mailed or logged for
    /// an address with no account (weak spot W19), and an account gets at most <see cref="ResetLimits.PerHour"/> mails an
    /// hour and <see cref="ResetLimits.PerDay"/> a day, whoever asks; a request above that makes, closes and changes nothing
    /// (only the audit log notes it, once an hour).
    /// </summary>
    public async Task<PasswordResetOutcome> CreatePasswordResetAsync(
        string email,
        string remoteIp,
        string requestBaseUrl,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || !EmailAddressRule.IsClean(email))
        {
            return PasswordResetOutcome.NoAccount;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await ClusterRepository.FindUserAsync(_mongoContext.Database, normalizedEmail, cancellationToken);
        if (user == null)
        {
            return PasswordResetOutcome.NoAccount;
        }

        if (await OverTheResetLimitAsync(normalizedEmail, cancellationToken))
        {
            return await NoteResetLimitAsync(normalizedEmail, remoteIp, cancellationToken) ? PasswordResetOutcome.LimitedNoted : PasswordResetOutcome.Limited;
        }

        await IssueOneTimePasswordAsync(user, normalizedEmail, OneTimePasswordMail.Reset, remoteIp, start => start.AddMinutes(60), cancellationToken);
        return PasswordResetOutcome.Issued;
    }

    /// <summary>Whether the account already had its reset mails for this hour or this day (invitations don't count).</summary>
    private async Task<bool> OverTheResetLimitAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var resets = _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests");
        FilterDefinition<BsonDocument> Since(DateTimeOffset start) => Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("email", normalizedEmail),
            Builders<BsonDocument>.Filter.Ne("kind", OneTimePasswordMail.Invite),
            Builders<BsonDocument>.Filter.Ne("status", "account-not-found"),
            Builders<BsonDocument>.Filter.Gt("requestedAt", start.ToString("O")));
        return await resets.CountDocumentsAsync(Since(now.AddHours(-1)), cancellationToken: cancellationToken) >= ResetLimits.PerHour
            || await resets.CountDocumentsAsync(Since(now.AddDays(-1)), cancellationToken: cancellationToken) >= ResetLimits.PerDay;
    }

    /// <summary>
    /// The audit line for an account over its limit, at most one an hour (W19). The audit log itself is the record of the
    /// last line, so a request over the limit changes nothing else in the database. Returns whether a line was written.
    /// </summary>
    private async Task<bool> NoteResetLimitAsync(string normalizedEmail, string remoteIp, CancellationToken cancellationToken)
    {
        if (_audit is null)
        {
            return false;
        }

        var now = _clock.GetUtcNow();
        var noted = await _mongoContext.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.Eq("eventType", ResetLimits.LimitedEvent),
                Builders<BsonDocument>.Filter.Eq("entityId", normalizedEmail),
                Builders<BsonDocument>.Filter.Gt("metadata." + ResetLimits.NotedAtField, now.AddHours(-1).ToString("O"))))
            .AnyAsync(cancellationToken);
        if (noted)
        {
            return false;
        }

        await _audit.AppendApplicationAuditEventAsync(
            ResetLimits.LimitedEvent,
            normalizedEmail,
            "anonymous",
            "login",
            $"Password reset asked for too often: no more mails to this account for now (at most {ResetLimits.PerHour} an hour, {ResetLimits.PerDay} a day).",
            new BsonDocument
            {
                ["email"] = normalizedEmail,
                ["remoteIp"] = remoteIp,
                [ResetLimits.NotedAtField] = now.ToString("O"),
            },
            "account",
            normalizedEmail,
            cancellationToken: cancellationToken);
        return true;
    }

    /// <summary>
    /// Invites the person whose account has this address (decision 51): a one-time password that works for
    /// <see cref="Invitations.Days"/> days, e-mailed through the same flow as "Forgot password". It replaces any earlier
    /// one-time password of the account. An account that already has a password is never invited: that would be a reset
    /// started by someone else.
    /// </summary>
    public async Task<InvitationOutcome> InviteAsync(string email, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null
            || string.IsNullOrWhiteSpace(email)
            || await ClusterRepository.FindUserAsync(_mongoContext.Database, email, cancellationToken) is not { } user
            || !string.IsNullOrWhiteSpace(BsonHelpers.GetString(user, "passwordHash")))
        {
            return InvitationOutcome.NotInvited;
        }

        var now = _clock.GetUtcNow();
        var (sent, validUntil) = await IssueOneTimePasswordAsync(
            user, ClusterRepository.NormalizeEmail(BsonHelpers.GetString(user, "email")), OneTimePasswordMail.Invite, string.Empty, start => start.AddDays(Invitations.Days), cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", user["_id"]),
            Builders<BsonDocument>.Update
                .Set(Invitations.InvitedAtField, now.ToString("O"))
                .Set(Invitations.InvitedUntilField, validUntil.ToString("O"))
                .Set(Invitations.SentField, sent)
                .Unset(Invitations.ExpiredTriedOnField),
            cancellationToken: cancellationToken);
        return new InvitationOutcome(true, sent, validUntil);
    }

    /// <summary>
    /// One one-time password for the account (a reset or an invitation): stored as a hash, e-mailed, and, once the mail is
    /// out, the only one of the account that works (weak spot W5). Returns whether the mail went out, and until when it works.
    /// </summary>
    private async Task<(bool Sent, DateTimeOffset ValidUntil)> IssueOneTimePasswordAsync(
        BsonDocument user,
        string normalizedEmail,
        string kind,
        string remoteIp,
        Func<DateTimeOffset, DateTimeOffset> lastsUntil,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var validUntil = lastsUntil(now);
        var resetRequests = _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests");
        var temporaryPassword = CreateTemporaryPassword();
        var request = new BsonDocument
        {
            ["email"] = normalizedEmail,
            ["kind"] = kind,
            ["remoteIp"] = remoteIp,
            ["requestedAt"] = now.ToString("O"),
            ["expiresAt"] = validUntil.ToString("O"),
            ["usedAt"] = BsonNull.Value,
            ["status"] = "created",
            ["temporaryPasswordHash"] = BCrypt.Net.BCrypt.HashPassword(temporaryPassword),
        };

        await resetRequests.InsertOneAsync(request, cancellationToken: cancellationToken);

        if (!_emailSender.IsConfigured)
        {
            await resetRequests.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", request["_id"]),
                Builders<BsonDocument>.Update.Set("status", "email-not-configured"),
                cancellationToken: cancellationToken);
            return (false, validUntil);
        }

        try
        {
            var name = BsonHelpers.GetString(user, "name");
            await _emailSender.SendOneTimePasswordAsync(
                new OneTimePasswordMail(kind, normalizedEmail, string.IsNullOrWhiteSpace(name) ? normalizedEmail : name, temporaryPassword, validUntil, SignInUrl()),
                cancellationToken);
            await resetRequests.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", request["_id"]),
                Builders<BsonDocument>.Update
                    .Set("status", "temporary-password-sent")
                    .Set("sentAt", _clock.GetUtcNow().ToString("O")),
                cancellationToken: cancellationToken);
            // Weak spot W5: only the newest one-time password works; the mail that carries it is out, so every older one closes.
            await CloseOtherOneTimePasswordsAsync(normalizedEmail, request["_id"], BsonHelpers.GetString(request, "requestedAt"), cancellationToken);
            return (true, validUntil);
        }
        catch (Exception exception)
        {
            await resetRequests.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", request["_id"]),
                Builders<BsonDocument>.Update
                    .Set("status", "email-failed")
                    .Set("deliveryError", exception.Message),
                cancellationToken: cancellationToken);
            return (false, validUntil);
        }
    }

    /// <summary>The sign-in page the mail points to: APP_BASE_URL's, never one made from a request's host name.</summary>
    private string SignInUrl() =>
        string.IsNullOrWhiteSpace(_options.AppBaseUrl) ? string.Empty : _options.AppBaseUrl.Trim().TrimEnd('/') + "/login";

    public async Task<bool> ConsumeTemporaryPasswordAsync(
        string email,
        string temporaryPassword,
        string newPassword,
        CancellationToken cancellationToken = default) =>
        await ConsumeOneTimePasswordAsync(email, temporaryPassword, newPassword, cancellationToken) != OneTimePasswordUse.Refused;

    /// <summary>
    /// Sets the new password with the account's newest working one-time password. Using it closes every other one (W5) and
    /// ends an open invitation: then the person chose their first password (G5a).
    /// </summary>
    public async Task<OneTimePasswordUse> ConsumeOneTimePasswordAsync(
        string email,
        string temporaryPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null
            || string.IsNullOrWhiteSpace(email)
            || !EmailAddressRule.IsClean(email)
            || string.IsNullOrWhiteSpace(temporaryPassword)
            || NewPasswordProblem(newPassword) is not null)
        {
            return OneTimePasswordUse.Refused;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = _clock.GetUtcNow().ToString("O");
        var request = await FindActiveTemporaryPasswordRequestAsync(normalizedEmail, cancellationToken);
        if (request == null
            || !BCrypt.Net.BCrypt.Verify(temporaryPassword.Trim(), BsonHelpers.GetString(request, "temporaryPasswordHash")))
        {
            return OneTimePasswordUse.Refused;
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        var users = _mongoContext.Database.GetCollection<BsonDocument>("users");
        if (await ClusterRepository.FindUserAsync(_mongoContext.Database, normalizedEmail, cancellationToken) is not { } account)
        {
            return OneTimePasswordUse.Refused;
        }

        var userUpdate = await users.UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", account["_id"]),
            Builders<BsonDocument>.Update.Combine(
                Builders<BsonDocument>.Update
                    .Set("passwordHash", passwordHash)
                    .Set("updatedAt", now),
                Invitations.Close()),
            cancellationToken: cancellationToken);
        if (userUpdate.MatchedCount == 0)
        {
            return OneTimePasswordUse.Refused;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("passwordResetRequests").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", request["_id"]),
            Builders<BsonDocument>.Update
                .Set("usedAt", now)
                .Set("status", "used"),
            cancellationToken: cancellationToken);
        // Weak spot W5: a used one-time password closes every other one of the account, older or newer.
        await CloseOtherOneTimePasswordsAsync(normalizedEmail, request["_id"], before: null, cancellationToken);
        // A reset clears every count and lock of the account (finding W4, H1 round two).
        await ChangeCountAsync(() => SignInAttempts.ClearAccountAsync(_mongoContext.Database!, SignInAttempts.AccountKey(account, normalizedEmail), CancellationToken.None), _mongoContext.Database);
        return Invitations.IsOpen(account) ? OneTimePasswordUse.FirstPasswordChosen : OneTimePasswordUse.PasswordChanged;
    }

    /// <summary>
    /// Whether <paramref name="password"/> is the account's working one-time password: always one password check. When the
    /// account has none but its invitation expired unused, that check is spent on the expired one, so that its use can be
    /// noted (G5a) at the same cost.
    /// </summary>
    private async Task<bool> IsActiveTemporaryPasswordAsync(string email, string password, BsonDocument? user, CancellationToken cancellationToken)
    {
        var request = user is not null ? await FindActiveTemporaryPasswordRequestAsync(email.Trim().ToLowerInvariant(), cancellationToken) : null;
        var hash = request is null ? null : BsonHelpers.GetString(request, "temporaryPasswordHash");
        if (string.IsNullOrWhiteSpace(hash))
        {
            if (user is not null && await ExpiredInvitationHashAsync(user, cancellationToken) is { } expired)
            {
                if (Check(password, expired))
                {
                    await NoteExpiredInvitationUsedAsync(user, cancellationToken);
                }

                return false;
            }

            DummyCheck(password);
            return false;
        }

        return Check(password, hash);
    }

    /// <summary>The hash of the account's invitation when it expired unused and nothing replaced it; otherwise null.</summary>
    private async Task<string?> ExpiredInvitationHashAsync(BsonDocument user, CancellationToken cancellationToken)
    {
        if (!Invitations.IsOpen(user) || _mongoContext.Database is not { } database)
        {
            return null;
        }

        try
        {
            var expired = await database.GetCollection<BsonDocument>("passwordResetRequests")
                .Find(Builders<BsonDocument>.Filter.And(
                    Builders<BsonDocument>.Filter.Eq("email", ClusterRepository.NormalizeEmail(BsonHelpers.GetString(user, "email"))),
                    Builders<BsonDocument>.Filter.Eq("kind", OneTimePasswordMail.Invite),
                    Builders<BsonDocument>.Filter.Eq("status", "temporary-password-sent"),
                    Builders<BsonDocument>.Filter.Eq("usedAt", BsonNull.Value),
                    Builders<BsonDocument>.Filter.Lte("expiresAt", _clock.GetUtcNow().ToString("O"))))
                .SortByDescending(document => document["requestedAt"])
                .FirstOrDefaultAsync(cancellationToken);
            var hash = expired is null ? null : BsonHelpers.GetString(expired, "temporaryPasswordHash");
            return string.IsNullOrWhiteSpace(hash) ? null : hash;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>One audit line per account and day for a sign-in with an expired invitation's one-time password.</summary>
    private async Task NoteExpiredInvitationUsedAsync(BsonDocument user, CancellationToken cancellationToken)
    {
        if (_audit is null || _mongoContext.Database is not { } database)
        {
            return;
        }

        try
        {
            var today = _clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var first = await database.GetCollection<BsonDocument>("users").UpdateOneAsync(
                Builders<BsonDocument>.Filter.And(
                    Builders<BsonDocument>.Filter.Eq("_id", user["_id"]),
                    Builders<BsonDocument>.Filter.Ne(Invitations.ExpiredTriedOnField, today)),
                Builders<BsonDocument>.Update.Set(Invitations.ExpiredTriedOnField, today),
                cancellationToken: cancellationToken);
            if (first.ModifiedCount == 0)
            {
                return;
            }

            var email = ClusterRepository.NormalizeEmail(BsonHelpers.GetString(user, "email"));
            await _audit.AppendApplicationAuditEventAsync(
                Invitations.ExpiredTriedEvent,
                email,
                "anonymous",
                "login",
                "Someone tried to sign in with an invitation that had expired.",
                new BsonDocument { ["email"] = email },
                "account",
                email,
                cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // a note that can't be written never changes the sign-in's answer
        }
    }

    private async Task<BsonDocument?> FindActiveTemporaryPasswordRequestAsync(string normalizedEmail, CancellationToken cancellationToken)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return null;
        }

        var now = _clock.GetUtcNow().ToString("O");
        var filter = Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("email", normalizedEmail),
            Builders<BsonDocument>.Filter.Eq("status", "temporary-password-sent"),
            Builders<BsonDocument>.Filter.Eq("usedAt", BsonNull.Value),
            Builders<BsonDocument>.Filter.Gt("expiresAt", now));

        return await _mongoContext.Database.GetCollection<BsonDocument>("passwordResetRequests")
            .Find(filter)
            .SortByDescending(document => document["requestedAt"])
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The status of a one-time password that a newer one (or the use of another) closed (weak spot W5).</summary>
    public const string ReplacedStatus = "replaced";

    /// <summary>
    /// Closes the account's other one-time passwords that still work (weak spot W5): those requested up to
    /// <paramref name="before"/> when a new one has gone out, or all of them when one was used.
    /// </summary>
    private async Task CloseOtherOneTimePasswordsAsync(string normalizedEmail, BsonValue keep, string? before, CancellationToken cancellationToken)
    {
        var filters = new List<FilterDefinition<BsonDocument>>
        {
            Builders<BsonDocument>.Filter.Eq("email", normalizedEmail),
            Builders<BsonDocument>.Filter.Ne("_id", keep),
            Builders<BsonDocument>.Filter.Eq("status", "temporary-password-sent"),
            Builders<BsonDocument>.Filter.Eq("usedAt", BsonNull.Value),
        };
        if (!string.IsNullOrEmpty(before))
        {
            filters.Add(Builders<BsonDocument>.Filter.Lte("requestedAt", before));
        }

        await _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests").UpdateManyAsync(
            Builders<BsonDocument>.Filter.And(filters),
            Builders<BsonDocument>.Update
                .Set("status", ReplacedStatus)
                .Set("replacedAt", _clock.GetUtcNow().ToString("O")),
            cancellationToken: cancellationToken);
    }

    private static ClaimsPrincipal BuildPrincipal(string email, string name, IReadOnlyList<string> roles)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, email),
            new(ClaimTypes.Name, string.IsNullOrWhiteSpace(name) ? email : name),
            new(ClaimTypes.Email, email),
        };

        foreach (var role in roles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, "BatteryPassCookie");
        return new ClaimsPrincipal(identity);
    }

    private static IReadOnlyList<string> ExtractRoles(BsonDocument user)
    {
        if (!user.TryGetValue("roles", out var rolesValue) || rolesValue is not BsonArray roleArray)
        {
            return [AccessControlService.RoleNormalUser];
        }

        var roles = roleArray
            .Select(role => NormalizeRole(role.ToString() ?? string.Empty))
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Select(role => role!)
            .ToList();

        return roles.Count > 0 ? roles : [AccessControlService.RoleNormalUser];
    }

    private static string NormalizeRole(string role)
    {
        return role.Equals("viewer", StringComparison.OrdinalIgnoreCase)
            ? AccessControlService.RoleNormalUser
            : role;
    }

    private static string CreateTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@$?_-";
        const string all = upper + lower + digits + symbols;
        var characters = new List<char>
        {
            RandomCharacter(upper),
            RandomCharacter(lower),
            RandomCharacter(digits),
            RandomCharacter(symbols)
        };

        while (characters.Count < 16)
        {
            characters.Add(RandomCharacter(all));
        }

        for (var index = characters.Count - 1; index > 0; index--)
        {
            var swapIndex = RandomNumberGenerator.GetInt32(index + 1);
            (characters[index], characters[swapIndex]) = (characters[swapIndex], characters[index]);
        }

        return new string(characters.ToArray());
    }

    private static char RandomCharacter(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
