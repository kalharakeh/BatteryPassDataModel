// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Claims;
using System.Security.Cryptography;
using BatteryPassWeb.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

public enum LoginAuthenticationStatus
{
    // (Battery Pass; K. Al-Harakeh)
    Invalid,
    Authenticated,
    RequiresTemporaryPasswordChange,

    /// <summary>The address is locked after too many wrong passwords (finding W4); said as a wrong password plus "try again later".</summary>
    Locked
}

public sealed class LoginAuthenticationResult
{
    // Original work of Kassem Al-Harakeh.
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
    // Original work of Kassem Al-Harakeh.
    public static readonly SessionCheck Unchanged = new(false, null);
    public static readonly SessionCheck Ended = new(true, null);
}

public sealed class AuthService : IDisposable, IAsyncDisposable
{
    // Author: Kassem Al-Harakeh.
    // Doors open one at a time; the hinge is the hash.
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

    private long _dummyHashes;

    /// <summary>
    /// How many hashes "Forgot password" and "Change temporary password" have spent on nothing, so that an answer that
    /// makes or checks no one-time password costs the same hashing as one that does (G5 review, timing); the tests read it.
    /// </summary>
    public long DummyHashes => Interlocked.Read(ref _dummyHashes);

    /// <summary>As much hashing as making a one-time password's hash, for a request that makes none.</summary>
    private void DummyOneTimePasswordHash()
    {
        _ = BCrypt.Net.BCrypt.HashPassword(CreateTemporaryPassword());
        Interlocked.Increment(ref _dummyHashes);
    }

    /// <summary>As much hashing as checking a one-time password, for an account that has none that works.</summary>
    private void DummyOneTimePasswordCheck(string temporaryPassword)
    {
        _ = BCrypt.Net.BCrypt.Verify(temporaryPassword, NoAccountHash);
        Interlocked.Increment(ref _dummyHashes);
    }

    private readonly OneTimePasswordMailQueue _mailQueue = new();

    /// <summary>Waits until the "Forgot password" mails queued so far have gone out or failed (the tests read them after it).</summary>
    public Task MailsHandledAsync(TimeSpan? timeout = null) => _mailQueue.IdleAsync(timeout);

    public void Dispose() => _mailQueue.Dispose();

    public ValueTask DisposeAsync() => _mailQueue.DisposeAsync();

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
    /// "Forgot password": a one-time password for 60 minutes (or, for an account with an open invitation, until the
    /// invitation ends), mailed to the account. Nothing is stored, mailed or logged for
    /// an address with no account (weak spot W19), and an account gets at most <see cref="ResetLimits.PerHour"/> mails an
    /// hour and <see cref="ResetLimits.PerDay"/> a day, whoever asks; a request above that makes, closes and changes nothing
    /// (only the audit log notes it, once an hour).
    /// <para>
    /// The answer mustn't show whether the address has an account (G5 review, timing): every answer reads the account and
    /// its limit and spends one hash, and the mail is posted to the flow after the page has answered (it waits in the
    /// app's mail queue; a post that fails is recorded on the request as before).
    /// </para>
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
        var overTheLimit = await OverTheResetLimitAsync(normalizedEmail, cancellationToken);
        if (user == null)
        {
            DummyOneTimePasswordHash();
            return PasswordResetOutcome.NoAccount;
        }

        if (overTheLimit)
        {
            DummyOneTimePasswordHash();
            return await NoteResetLimitAsync(normalizedEmail, remoteIp, cancellationToken) ? PasswordResetOutcome.LimitedNoted : PasswordResetOutcome.Limited;
        }

        // A reset's mail closes every older one-time password (W5), an open invitation's too. So that a stranger's "Forgot
        // password" never cuts an invitation down to 60 minutes, a reset for an invited account lasts until the invitation
        // ends (decision 138, point 5); the invitation's own end doesn't change.
        var invitationEnd = Invitations.Until(user);
        var issued = await CreateOneTimePasswordAsync(
            user,
            normalizedEmail,
            OneTimePasswordMail.Reset,
            remoteIp,
            start => invitationEnd is { } end && end > start.AddMinutes(60) ? end : start.AddMinutes(60),
            cancellationToken);
        if (!_emailSender.IsConfigured)
        {
            await RecordNotConfiguredAsync(issued.RequestId, cancellationToken);
        }
        else if (!_mailQueue.TryEnqueue(stopping => DeliverAsync(issued, stopping)))
        {
            await RecordFailedSendAsync(issued.RequestId, "The app's mail queue is full.");
        }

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
    /// <param name="guest">For a guest (R13): the mail says guest access to named batteries until a date (<c>kind: "guest-invite"</c>);
    /// the stored one-time password is G5's invitation all the same.</param>
    public async Task<InvitationOutcome> InviteAsync(string email, CancellationToken cancellationToken = default, GuestInvitation? guest = null)
    {
        if (_mongoContext.Database == null
            || string.IsNullOrWhiteSpace(email)
            || await ClusterRepository.FindUserAsync(_mongoContext.Database, email, cancellationToken) is not { } user)
        {
            return InvitationOutcome.NotInvited;
        }

        // Written only while the account still has no password: a new invitation racing a chosen password does nothing.
        var users = _mongoContext.Database.GetCollection<BsonDocument>("users");
        var stillWithoutPassword = WithoutPassword(user["_id"]);
        var now = _clock.GetUtcNow();
        var validUntil = now.AddDays(Invitations.Days);
        var claimed = await users.UpdateOneAsync(
            stillWithoutPassword,
            Builders<BsonDocument>.Update
                .Set(Invitations.InvitedAtField, now.ToString("O"))
                .Set(Invitations.InvitedUntilField, validUntil.ToString("O"))
                .Set(Invitations.SentField, false)
                .Unset(Invitations.ExpiredTriedOnField),
            cancellationToken: cancellationToken);
        if (claimed.MatchedCount == 0)
        {
            return InvitationOutcome.NotInvited;
        }

        var issued = await CreateOneTimePasswordAsync(
            user, ClusterRepository.NormalizeEmail(BsonHelpers.GetString(user, "email")), OneTimePasswordMail.Invite, string.Empty, _ => validUntil, cancellationToken);
        if (guest is not null)
        {
            issued = issued with { Mail = issued.Mail with { Kind = OneTimePasswordMail.GuestInvite, AccessUntil = guest.AccessUntil, Batteries = guest.Batteries } };
        }
        // A password chosen between the two writes above closed every one-time password made before it; one made after it
        // is closed here, before any mail goes out.
        if (!await users.Find(stillWithoutPassword).AnyAsync(cancellationToken))
        {
            await CloseOneTimePasswordsAsync(_mongoContext.Database, issued.Mail.Email, _clock.GetUtcNow().ToString("O"), cancellationToken: cancellationToken);
            return InvitationOutcome.NotInvited;
        }

        // An invitation is mailed while the admin waits (only admins send them), so the page can say when it couldn't go.
        var sent = false;
        if (!_emailSender.IsConfigured)
        {
            await RecordNotConfiguredAsync(issued.RequestId, cancellationToken);
        }
        else
        {
            sent = await DeliverAsync(issued, cancellationToken);
        }

        var noted = await users.UpdateOneAsync(stillWithoutPassword, Builders<BsonDocument>.Update.Set(Invitations.SentField, sent), cancellationToken: cancellationToken);
        return noted.MatchedCount == 0 ? InvitationOutcome.NotInvited : new InvitationOutcome(true, sent, validUntil);
    }

    /// <summary>The account, as long as it has no password (an invited account that hasn't chosen one yet).</summary>
    private static FilterDefinition<BsonDocument> WithoutPassword(BsonValue userId) =>
        Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("_id", userId),
            Builders<BsonDocument>.Filter.Or(
                Builders<BsonDocument>.Filter.Exists("passwordHash", false),
                Builders<BsonDocument>.Filter.Eq("passwordHash", BsonNull.Value),
                Builders<BsonDocument>.Filter.Eq("passwordHash", string.Empty)));

    /// <summary>A one-time password made and stored (as a hash), with the mail that carries it, not yet sent.</summary>
    private sealed record IssuedOneTimePassword(BsonValue RequestId, string RequestedAt, OneTimePasswordMail Mail);

    /// <summary>
    /// One one-time password for the account (a reset or an invitation), stored as a hash with the status "created". It
    /// works only once its mail is out (<see cref="DeliverAsync"/>).
    /// </summary>
    private async Task<IssuedOneTimePassword> CreateOneTimePasswordAsync(
        BsonDocument user,
        string normalizedEmail,
        string kind,
        string remoteIp,
        Func<DateTimeOffset, DateTimeOffset> lastsUntil,
        CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var validUntil = lastsUntil(now);
        var temporaryPassword = CreateTemporaryPassword();
        var request = new BsonDocument
        {
            ["email"] = normalizedEmail,
            ["kind"] = kind,
            ["remoteIp"] = remoteIp,
            ["requestedAt"] = now.ToString("O"),
            ["expiresAt"] = validUntil.ToString("O"),
            ["usedAt"] = BsonNull.Value,
            ["status"] = CreatedStatus,
            ["temporaryPasswordHash"] = BCrypt.Net.BCrypt.HashPassword(temporaryPassword),
        };

        await _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests").InsertOneAsync(request, cancellationToken: cancellationToken);
        var name = BsonHelpers.GetString(user, "name");
        return new IssuedOneTimePassword(
            request["_id"],
            BsonHelpers.GetString(request, "requestedAt"),
            new OneTimePasswordMail(kind, normalizedEmail, string.IsNullOrWhiteSpace(name) ? normalizedEmail : name, temporaryPassword, validUntil, SignInUrl()));
    }

    /// <summary>
    /// Posts the mail of a one-time password to the flow. Once it is out, the one-time password works and is the only one of
    /// the account that does (weak spot W5). One closed while its mail waited (a password was set, or a newer one went out)
    /// is not sent. Returns whether the mail went out for a one-time password that works.
    /// </summary>
    private async Task<bool> DeliverAsync(IssuedOneTimePassword issued, CancellationToken cancellationToken)
    {
        var requests = _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests");
        var stillCreated = Builders<BsonDocument>.Filter.And(
            Builders<BsonDocument>.Filter.Eq("_id", issued.RequestId),
            Builders<BsonDocument>.Filter.Eq("status", CreatedStatus));
        if (!await requests.Find(stillCreated).AnyAsync(cancellationToken))
        {
            return false;
        }

        try
        {
            await _emailSender.SendOneTimePasswordAsync(issued.Mail, cancellationToken);
        }
        catch (Exception exception)
        {
            await RecordFailedSendAsync(issued.RequestId, exception.Message);
            return false;
        }

        var sent = await requests.UpdateOneAsync(
            stillCreated,
            Builders<BsonDocument>.Update
                .Set("status", "temporary-password-sent")
                .Set("sentAt", _clock.GetUtcNow().ToString("O")),
            cancellationToken: cancellationToken);
        if (sent.ModifiedCount != 1)
        {
            return false; // closed while its mail was on its way: that one-time password never works
        }

        // Weak spot W5: only the newest one-time password works; the mail that carries it is out, so every older one closes.
        await CloseOneTimePasswordsAsync(_mongoContext.Database!, issued.Mail.Email, _clock.GetUtcNow().ToString("O"), issued.RequestId, issued.RequestedAt, cancellationToken);
        return true;
    }

    /// <summary>A post to the flow that failed, recorded on the request as it always was (its one-time password never works).</summary>
    private async Task RecordFailedSendAsync(BsonValue requestId, string error) =>
        await _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests").UpdateOneAsync(
            Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.Eq("_id", requestId),
                Builders<BsonDocument>.Filter.Eq("status", CreatedStatus)),
            Builders<BsonDocument>.Update
                .Set("status", "email-failed")
                .Set("deliveryError", error),
            cancellationToken: CancellationToken.None);

    private async Task RecordNotConfiguredAsync(BsonValue requestId, CancellationToken cancellationToken) =>
        await _mongoContext.Database!.GetCollection<BsonDocument>("passwordResetRequests").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", requestId),
            Builders<BsonDocument>.Update.Set("status", "email-not-configured"),
            cancellationToken: cancellationToken);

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
        var hash = request is null ? null : BsonHelpers.GetString(request, "temporaryPasswordHash");
        if (string.IsNullOrWhiteSpace(hash))
        {
            // No working one-time password (or no account): the same check as one, so the answer's time shows nothing.
            DummyOneTimePasswordCheck(temporaryPassword.Trim());
            return OneTimePasswordUse.Refused;
        }

        if (!BCrypt.Net.BCrypt.Verify(temporaryPassword.Trim(), hash))
        {
            return OneTimePasswordUse.Refused;
        }

        var users = _mongoContext.Database.GetCollection<BsonDocument>("users");
        if (await ClusterRepository.FindUserAsync(_mongoContext.Database, normalizedEmail, cancellationToken) is not { } account)
        {
            return OneTimePasswordUse.Refused;
        }

        // Single use (G5 review): the one-time password is claimed before anything changes, so of two uses at the same
        // moment only one gets it and sets a password.
        var claimed = await _mongoContext.Database.GetCollection<BsonDocument>("passwordResetRequests").UpdateOneAsync(
            Builders<BsonDocument>.Filter.And(
                Builders<BsonDocument>.Filter.Eq("_id", request!["_id"]),
                Builders<BsonDocument>.Filter.Eq("usedAt", BsonNull.Value),
                Builders<BsonDocument>.Filter.Eq("status", "temporary-password-sent"),
                Builders<BsonDocument>.Filter.Gt("expiresAt", now)),
            Builders<BsonDocument>.Update
                .Set("usedAt", now)
                .Set("status", "used"),
            cancellationToken: cancellationToken);
        if (claimed.ModifiedCount != 1)
        {
            return OneTimePasswordUse.Refused;
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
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

        // Weak spot W5: a used one-time password closes every other one of the account, older or newer.
        await CloseOneTimePasswordsAsync(_mongoContext.Database, normalizedEmail, now, request["_id"], cancellationToken: cancellationToken);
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
                "Someone tried to log in with an invitation that had expired.",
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

    /// <summary>The status of a one-time password that a newer one, the use of another, or a password set for the account closed (weak spot W5).</summary>
    public const string ReplacedStatus = "replaced";

    /// <summary>The status of a one-time password whose mail hasn't gone out yet; it doesn't work.</summary>
    public const string CreatedStatus = "created";

    /// <summary>
    /// Closes the account's one-time passwords that work or whose mail is still waiting (weak spot W5, G5 review): all of
    /// them when a password is set for the account in any way; all but <paramref name="keep"/> when one was used; those
    /// requested up to <paramref name="before"/> when a newer one has gone out.
    /// </summary>
    public static async Task CloseOneTimePasswordsAsync(
        IMongoDatabase database,
        string email,
        string when,
        BsonValue? keep = null,
        string? before = null,
        CancellationToken cancellationToken = default)
    {
        var filters = new List<FilterDefinition<BsonDocument>>
        {
            Builders<BsonDocument>.Filter.Eq("email", ClusterRepository.NormalizeEmail(email)),
            Builders<BsonDocument>.Filter.In("status", new[] { CreatedStatus, "temporary-password-sent" }),
            Builders<BsonDocument>.Filter.Eq("usedAt", BsonNull.Value),
        };
        if (keep is not null)
        {
            filters.Add(Builders<BsonDocument>.Filter.Ne("_id", keep));
        }

        if (!string.IsNullOrEmpty(before))
        {
            filters.Add(Builders<BsonDocument>.Filter.Lte("requestedAt", before));
        }

        await database.GetCollection<BsonDocument>("passwordResetRequests").UpdateManyAsync(
            Builders<BsonDocument>.Filter.And(filters),
            Builders<BsonDocument>.Update
                .Set("status", ReplacedStatus)
                .Set("replacedAt", when),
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
