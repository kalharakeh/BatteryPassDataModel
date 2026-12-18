// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using MongoDB.Bson;
using BCryptNet = BCrypt.Net.BCrypt;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// The cluster admins' workspace: their batteries, their clusters' users and API tokens. For a customer admin, its
/// Batteries tab is their one battery list (decision 124); a cluster admin with a role across the app also has the
/// Registry, which replaced "Managed passports" (decision 30).
/// </summary>
[Authorize(Policy = "ClusterAdminOrAdmin")]
[Route("cluster-admin")]
public class ClusterAdminController : Controller
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>The two roles in a customer, in a customer admin's words (<see cref="ClusterRepository.OnlyTwoClusterRoles"/>, W07).</summary>
    public const string OnlyTwoCustomerRoles = "A person is a user or a customer admin.";

    /// <summary><see cref="ClusterRepository.NoSuchCluster"/> in a customer admin's words (review 1 of N1, point 3).</summary>
    public const string NoSuchCustomer = "No customer has this ID.";

    /// <summary>The users whose name and password this cluster admin may change (finding R19).</summary>
    public const string MayChangeAccountKey = "MayChangeAccount";

    private readonly AccessControlService _accessControlService;
    private readonly ApplicationAuditService _applicationAuditService;
    private readonly ClusterRepository _clusterRepository;
    private readonly ExternalApiRepository _externalApiRepository;
    private readonly AuthService? _auth;

    public ClusterAdminController(
        AccessControlService accessControlService,
        ApplicationAuditService applicationAuditService,
        ClusterRepository clusterRepository,
        ExternalApiRepository externalApiRepository,
        AuthService? auth = null)
    {
        _auth = auth;
        _accessControlService = accessControlService;
        _applicationAuditService = applicationAuditService;
        _clusterRepository = clusterRepository;
        _externalApiRepository = externalApiRepository;
    }

    /// <summary>The area opens on its batteries (finding U14).</summary>
    [HttpGet("")]
    public IActionResult Index() => Redirect("/cluster-admin/batteries");

    /// <summary>
    /// The area's Batteries tab (finding U14): the published batteries of the customers this admin runs, as their Registry
    /// lists them, inside the area's tabs. The team sees every published battery, as on its Registry.
    /// </summary>
    [HttpGet("batteries")]
    public async Task<IActionResult> Batteries([FromQuery] string? q, [FromServices] BatteryPassWeb.Dpp.Access.DppReaders readers, [FromServices] BatteryPassWeb.Dpp.Pages.BatteryPages batteries, CancellationToken cancellationToken,
        [FromQuery] string? status = null, [FromQuery(Name = "cluster")] string? customer = null, [FromQuery] string? model = null, [FromQuery] int? page = null,
        [FromServices] BatteryPassWeb.Dpp.Editing.HandOverService? handOvers = null, [FromServices] BatteryPassWeb.Dpp.Access.RestrictedReads? restricted = null)
    {
        var reader = await readers.ForAsync(User, cancellationToken);
        var editor = await readers.EditorForAsync(User, cancellationToken);
        var managed = await ManagedClusterIdsAsync(cancellationToken);
        // Decision 124: a customer admin's one battery list keeps every row their Registry listed: the customers they run,
        // those they are a user of, and the batteries shared with them as a guest. Only their own customers' rows open
        // the battery page; the others open the detail page, as on the Registry.
        var customerAdmin = AccessControlService.IsCustomerAdmin(User);
        var list = await batteries.ListOnePerBatteryAsync(
            q,
            row => BatteryPassWeb.Dpp.Pages.RegistryList.MayList(reader, row) && (AccessControlService.IsAdmin(User) || customerAdmin || (row.ClusterId is { } cluster && managed.Contains(cluster))),
            BatteryPassWeb.Dpp.Pages.RegistryList.ShowsClusters(reader),
            cancellationToken);
        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var names = clusters
            .Where(cluster => managed.Contains(BsonHelpers.GetString(cluster, "clusterId")))
            .Select(cluster => BsonHelpers.GetString(cluster, "name"))
            .ToArray();
        ViewData["ClusterAdminScope"] = names.Length == 1 ? names[0] : null;
        var built = BatteryPassWeb.Dpp.Pages.RegistryList.Build(reader, list, editor);
        if (AccessControlService.IsTeamMember(User))
        {
            // Decision 149a: here a team member is a customer admin of every customer, so its rows open the customer admin's
            // battery page, as a cluster admin's do, not the team's page it only reads; the audit log stays on the team's pages.
            built = built with { Team = false };
        }

        var batteryList = built.Filtered(new BatteryPassWeb.Dpp.Pages.BatteryPick(status, customer, model, page)); // finding U10
        if (!customerAdmin)
        {
            return View(batteryList);
        }

        // Decision 124: a customer admin's one battery list answers the hand-overs waiting for them, and shows the use
        // notice (and notes the read) when it shows battery statuses that aren't theirs, as the Registry did.
        batteryList = batteryList with
        {
            Waiting = editor is null || handOvers is null ? [] : await handOvers.WaitingForAsync(editor, cancellationToken),
        };
        // The heading says so when the list also holds batteries of customers they don't run (a user's, a guest's).
        ViewData["ClusterAdminSeesMore"] = batteryList.Rows.Any(row => row.ClusterId is not { } rowCluster || !managed.Contains(rowCluster));
        var othersStatuses = batteryList.Rows
            .Where(row => batteryList.BatteryStatusShown.Contains(row.PackId) && !BatteryPassWeb.Dpp.Access.RestrictedReads.IsOwnData(editor, row.ClusterId))
            .Select(row => row.PackId)
            .ToArray();
        if (restricted is not null && othersStatuses.Length > 0)
        {
            var role = AccessControlService.DisplayRoleLabel(User);
            ViewData[BatteryPassWeb.Dpp.Access.RestrictedReads.RoleKey] = role;
            await restricted.NoteListAsync(ClusterRepository.NormalizeEmail(AccessControlService.CurrentEmail(User)), role, othersStatuses, cancellationToken, BatteryPassWeb.Dpp.Access.RestrictedReads.AdminBatteriesPage);
        }

        return View(batteryList);
    }

    /// <summary>The old "Managed passports" address leads to the Registry, which replaces it (decision 30); a customer admin's to Admin → Batteries (decision 124).</summary>
    [HttpGet("passports")]
    public IActionResult Passports() => Redirect(AccessControlService.BatteryListFor(User));

    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? error, CancellationToken cancellationToken, [FromServices] BatteryPassWeb.Dpp.Pages.GuestPages? guests = null)
    {
        var managedClusterIds = await ManagedClusterIdsAsync(cancellationToken);
        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var visibleClusters = AccessControlService.IsAdmin(User)
            ? clusters
            : clusters.Where(cluster => managedClusterIds.Contains(BsonHelpers.GetString(cluster, "clusterId"))).ToList();

        var memberships = await _clusterRepository.ListClusterMembershipsAsync(cancellationToken);
        var visibleMemberships = AccessControlService.IsAdmin(User)
            ? memberships
            : memberships
                .Where(membership => managedClusterIds.Contains(BsonHelpers.GetString(membership, "clusterId")))
                .ToList();
        var visibleEmails = visibleMemberships
            .Select(membership => BsonHelpers.GetString(membership, "email"))
            .Where(email => !string.IsNullOrWhiteSpace(email))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var users = await _clusterRepository.ListUsersAsync(cancellationToken);
        var visibleUsers = AccessControlService.IsAdmin(User)
            ? users
            : users.Where(user => visibleEmails.Contains(BsonHelpers.GetString(user, "email"))).ToList();

        var now = _auth?.UtcNow ?? DateTimeOffset.UtcNow;
        var model = new AdminClusterViewModel
        {
            SelectedTab = "users",
            Clusters = visibleClusters.Select(cluster => new ClusterViewModel
            {
                ClusterId = BsonHelpers.GetString(cluster, "clusterId"),
                Name = BsonHelpers.GetString(cluster, "name"),
                CreatedAt = BsonHelpers.GetString(cluster, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(cluster, "updatedAt")
            }).OrderBy(cluster => cluster.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Users = visibleUsers.Select(user => new UserViewModel
            {
                Email = BsonHelpers.GetString(user, "email"),
                Name = BsonHelpers.GetString(user, "name"),
                Invitation = Invitations.StateWords(user, now),
                InvitationOpen = Invitations.IsOpen(user),
                Roles = (user.GetValue("roles", new BsonArray()) as BsonArray ?? new BsonArray())
                    .Select(role => role.ToString() ?? string.Empty)
                    .Where(role => !string.IsNullOrWhiteSpace(role))
                    .Select(AccessControlService.DisplayRoleLabel)
                    .ToList()
            }).OrderBy(user => user.Email, StringComparer.OrdinalIgnoreCase).ToList(),
            Memberships = visibleMemberships.Select(membership => new ClusterMembershipViewModel
            {
                Email = BsonHelpers.GetString(membership, "email"),
                ClusterId = BsonHelpers.GetString(membership, "clusterId"),
                Role = BsonHelpers.GetString(membership, "role"),
                CreatedAt = BsonHelpers.GetString(membership, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(membership, "updatedAt")
            }).ToList()
        };

        // The users whose name and password this cluster admin may change: the rule of finding R19, on what is already read.
        var clusterIdsByEmail = memberships
            .GroupBy(membership => BsonHelpers.GetString(membership, "email"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => (IReadOnlyCollection<string>)group.Select(membership => BsonHelpers.GetString(membership, "clusterId")).ToList(), StringComparer.OrdinalIgnoreCase);
        var currentEmail = AccessControlService.CurrentEmail(User);
        ViewData[MayChangeAccountKey] = visibleUsers
            .Where(user => AccessControlService.IsAdmin(User)
                || (!BsonHelpers.GetString(user, "email").Equals(currentEmail, StringComparison.OrdinalIgnoreCase)
                    && !_accessControlService.IsFallbackAdminAddress(BsonHelpers.GetString(user, "email"))
                    && AccessControlService.ClusterAdminMayChangeNameAndPassword(
                        AccessControlService.RolesOf(user),
                        clusterIdsByEmail.GetValueOrDefault(BsonHelpers.GetString(user, "email")) ?? [],
                        managedClusterIds,
                        BsonHelpers.GetString(user, ClusterRepository.CreatedInClusterField),
                        ClusterRepository.GuestOf(user))))
            .Select(user => BsonHelpers.GetString(user, "email"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // R13: the guests of these customers, apart from their users, and the batteries a grant may name.
        if (guests is not null)
        {
            ViewData[BatteryPassWeb.Dpp.Pages.GuestPages.ViewKey] = await guests.ForAsync(managedClusterIds, AccessControlService.IsAdmin(User), cancellationToken);
        }

        ViewData["StatusMessage"] = TempData["StatusMessage"]?.ToString() ?? string.Empty;
        ViewData["ErrorMessage"] = TempData["ErrorMessage"]?.ToString()
            ?? (string.IsNullOrWhiteSpace(error) ? string.Empty : Uri.UnescapeDataString(error));
        return View(model);
    }

    [HttpGet("secrets")]
    public IActionResult Secrets() => Redirect("/cluster-admin/api-tokens");

    [HttpGet("api-tokens")]
    public async Task<IActionResult> ApiTokens(CancellationToken cancellationToken)
    {
        var managedClusterIds = await ManagedClusterIdsAsync(cancellationToken);
        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var visibleClusters = clusters
            .Where(cluster => managedClusterIds.Contains(BsonHelpers.GetString(cluster, "clusterId")))
            .Select(cluster => new ClusterViewModel
            {
                ClusterId = BsonHelpers.GetString(cluster, "clusterId"),
                Name = BsonHelpers.GetString(cluster, "name"),
                CreatedAt = BsonHelpers.GetString(cluster, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(cluster, "updatedAt")
            })
            .OrderBy(cluster => cluster.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var clusterNamesById = visibleClusters.ToDictionary(cluster => cluster.ClusterId, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase);

        var tokens = await _externalApiRepository.ListTokensAsync(cancellationToken);
        var visibleTokens = tokens
            .Where(token => TokenIsInManagedScope(token, managedClusterIds))
            .Select(token => MapApiToken(token, clusterNamesById))
            .OrderBy(token => token.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return View("ApiTokens", new AdminClusterViewModel
        {
            SelectedTab = "api-token-management",
            Clusters = visibleClusters,
            ApiTokens = visibleTokens,
            StatusMessage = TempData["StatusMessage"]?.ToString() ?? string.Empty,
            ErrorMessage = TempData["ErrorMessage"]?.ToString() ?? string.Empty,
            GeneratedCredential = TempData["GeneratedCredential"]?.ToString() ?? string.Empty
        });
    }

    [HttpPost("api-tokens/create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateClusterApiToken(CancellationToken cancellationToken)
    {
        var clusterIds = Request.Form["clusterIds"]
            .Select(value => value?.Trim() ?? string.Empty)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (clusterIds.Count == 0 || !await CanAdministerAllClustersAsync(clusterIds, cancellationToken))
        {
            TempData["ErrorMessage"] = "Choose at least one of your customers.";
            return Redirect("/cluster-admin/api-tokens");
        }

        var name = Text(Request.Form, "name", "API token");
        // A cluster token reads its clusters' batteries or also sends their live values; creating and publishing are the
        // team's (decision 29), so nothing above read + write is given here.
        var accessMode = ParseTokenMode(Text(Request.Form, "accessMode", "read")) == ExternalTokenAccessMode.Read
            ? ExternalTokenAccessMode.Read
            : ExternalTokenAccessMode.ReadWrite;
        var actor = AccessControlService.CurrentEmail(User);
        var (tokenDocument, tokenValue) = await _externalApiRepository.CreateTokenAsync(
            name,
            accessMode,
            clusterIds,
            allowUnassigned: false,
            globalAccess: false,
            actor: string.IsNullOrWhiteSpace(actor) ? "cluster-admin" : actor,
            isDemo: await _accessControlService.IsDemoAccountAsync(User, cancellationToken), // a demo admin's token is demo (finding R03)
            cancellationToken: cancellationToken);

        await AppendClusterAdminAuditAsync(
            "apiToken.created",
            "Cluster API token created.",
            new BsonDocument
            {
                ["tokenId"] = BsonHelpers.GetString(tokenDocument, "tokenId"),
                ["name"] = name,
                ["accessMode"] = accessMode.ToString(),
                ["clusterIds"] = new BsonArray(clusterIds.Select(clusterId => (BsonValue)clusterId))
            },
            "apiToken",
            BsonHelpers.GetString(tokenDocument, "tokenId"),
            cancellationToken);
        TempData["GeneratedCredential"] = tokenValue;
        TempData["StatusMessage"] = "API token created.";
        return Redirect("/cluster-admin/api-tokens");
    }

    [HttpPost("api-tokens/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteClusterApiToken(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        if (!await ValidateClusterTokenScopeAsync(tokenId, cancellationToken))
        {
            return NotFound();
        }

        await _externalApiRepository.SetTokenActiveAsync(tokenId, false, AccessControlService.CurrentEmail(User), cancellationToken);
        await AppendClusterAdminAuditAsync(
            "apiToken.deleted",
            "Cluster API token deactivated.",
            new BsonDocument { ["tokenId"] = tokenId },
            "apiToken",
            tokenId,
            cancellationToken);
        TempData["StatusMessage"] = "API token deactivated.";
        return Redirect($"/cluster-admin/api-tokens?openToken={Uri.EscapeDataString(tokenId)}"); // the row comes back open (finding U10)
    }

    [HttpPost("api-tokens/regenerate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateClusterApiToken(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        if (!await ValidateClusterTokenScopeAsync(tokenId, cancellationToken))
        {
            return NotFound();
        }

        var tokenValue = await _externalApiRepository.RegenerateTokenAsync(tokenId, AccessControlService.CurrentEmail(User), cancellationToken);
        if (string.IsNullOrWhiteSpace(tokenValue))
        {
            TempData["ErrorMessage"] = "API token could not be regenerated.";
        }
        else
        {
            TempData["GeneratedCredential"] = tokenValue;
            TempData["StatusMessage"] = "API token regenerated.";
            await AppendClusterAdminAuditAsync(
                "apiToken.regenerated",
                "Cluster API token regenerated.",
                new BsonDocument { ["tokenId"] = tokenId },
                "apiToken",
                tokenId,
                cancellationToken);
        }

        return Redirect(string.IsNullOrWhiteSpace(tokenValue)
            ? "/cluster-admin/api-tokens"
            : $"/cluster-admin/api-tokens?openToken={Uri.EscapeDataString(tokenId)}"); // the row comes back open (finding U10)
    }

    /// <summary>What "Add user" says when the address already has an account (finding R19).</summary>
    public const string AlreadyHasAnAccount = "This person already has an account. They were added to your customer; their name and password stay as they are.";

    /// <summary>
    /// "Add user" (no <c>change</c>), and a row's "Name", "New password" and "Clusters" (<c>change</c> = name, password,
    /// cluster). Every one asks <see cref="AccessControlService.RightsOverAccountAsync"/> first (finding R19): an existing
    /// account only joins the cluster, and its name and password change only where the rule allows.
    /// </summary>
    [HttpPost("users/save")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveUser(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email").Trim().ToLowerInvariant();
        var clusterId = Text(Request.Form, "clusterId");
        var role = Text(Request.Form, "role", "member");
        var change = Text(Request.Form, "change").ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email))
        {
            return Redirect("/cluster-admin/users");
        }

        // One rule for every typed address (finding W6): the whole rule for a new account, the look-up part for an account that exists.
        var typedEmail = Request.Form["email"].FirstOrDefault();
        if (!EmailAddressRule.IsClean(typedEmail))
        {
            TempData["ErrorMessage"] = EmailAddressRule.Words;
            return Redirect("/cluster-admin/users");
        }

        var back = $"/cluster-admin/users?openUser={Uri.EscapeDataString(email)}";
        var rights = await _accessControlService.RightsOverAccountAsync(User, email, cancellationToken);
        if (rights.Refusal is { } refusal)
        {
            TempData["ErrorMessage"] = refusal;
            return Redirect(back);
        }

        if (!rights.Exists && EmailAddressRule.Problem(typedEmail) is { } newAddressProblem)
        {
            TempData["ErrorMessage"] = newAddressProblem;
            return Redirect("/cluster-admin/users");
        }

        var password = Text(Request.Form, "password");
        if (change is "name" or "password")
        {
            if (!rights.Exists || !rights.MayChangeNameAndPassword)
            {
                TempData["ErrorMessage"] = AccessControlService.CantChangeThisAccount;
                return Redirect(back);
            }

            // The write itself carries the rule's conditions, so it changes nothing if the team gave the account a role meanwhile.
            var administered = await ManagedClusterIdsAsync(cancellationToken);
            if (change == "name")
            {
                var name = Text(Request.Form, "name", email);
                if (!await _clusterRepository.ChangeIfAClusterAdminMayAsync(email, administered, name, null, cancellationToken))
                {
                    TempData["ErrorMessage"] = AccessControlService.CantChangeThisAccount;
                    return Redirect(back);
                }

                await AuditUserSavedAsync("Cluster user's name changed.", email, name, null, null, false, cancellationToken);
                TempData["StatusMessage"] = "Name saved.";
                return Redirect(back);
            }

            // "Set a temporary password" (decision 144): the only reset; the app sends no e-mail.
            if (string.Equals(email, AccessControlService.CurrentEmail(User).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = AdminController.OwnPasswordOnAccountPage;
                return Redirect(back);
            }

            var make = Request.Form["make"].Count > 0;
            if (!make && string.IsNullOrWhiteSpace(password))
            {
                TempData["ErrorMessage"] = AdminController.TemporaryPasswordNeeded;
                return Redirect(back);
            }

            if (!make && AuthService.NewPasswordProblem(password.Trim()) is { } shortPassword)
            {
                TempData["ErrorMessage"] = shortPassword;
                return Redirect(back);
            }

            // The account's own password goes first, in the write that carries R19's rule; then the temporary one is given.
            if (_auth is null
                || !await _clusterRepository.ChangeIfAClusterAdminMayAsync(email, administered, null, null, cancellationToken, removePassword: true)
                || await _auth.IssueTemporaryPasswordAsync(email, make ? null : password, cancellationToken) is not { } temporary)
            {
                TempData["ErrorMessage"] = AccessControlService.CantChangeThisAccount;
                return Redirect(back);
            }

            await AppendClusterAdminAuditAsync(
                AdminController.TemporaryPasswordEvent,
                "Temporary password set.",
                new BsonDocument
                {
                    ["email"] = email,
                    ["setBy"] = AccessControlService.CurrentEmail(User),
                    ["validUntil"] = temporary.ValidUntil.ToString("O")
                },
                "user",
                email,
                cancellationToken);
            TempData["StatusMessage"] = AdminController.TemporaryPasswordSet;
            PasswordShownOnce.Put(TempData, temporary, Invitations.GiveTemporaryLine(temporary));
            return Redirect(back);
        }

        if (string.IsNullOrWhiteSpace(clusterId))
        {
            return Redirect(back);
        }

        if (!ClusterRepository.IsClusterMembershipRole(role))
        {
            TempData["ErrorMessage"] = OnlyTwoCustomerRoles;
            return Redirect(back);
        }

        if (!await _accessControlService.CanAdministerClusterAsync(User, clusterId, cancellationToken))
        {
            return NotFound();
        }

        // The team may administer any ID, so the cluster must exist (finding W7).
        if (!await _clusterRepository.ClusterExistsAsync(clusterId, cancellationToken))
        {
            TempData["ErrorMessage"] = NoSuchCustomer;
            return Redirect(back);
        }

        if (rights.Exists)
        {
            // An existing account only joins the cluster: whatever was typed, its name and password stay (finding R19).
            await _clusterRepository.UpsertClusterMembershipAsync(email, clusterId, role, cancellationToken);
            await AuditUserSavedAsync("Cluster user's membership saved.", email, null, clusterId, role, false, cancellationToken);
            TempData["StatusMessage"] = change == "cluster" ? "Customers saved." : AlreadyHasAnAccount;
            return Redirect(back);
        }

        // A new person is invited (decision 51, finding U15): no password is typed; a password in the form is ignored.
        var displayName = Text(Request.Form, "name", email);
        // An account a demo cluster admin makes is a demo account, cleared with the demo data (finding R03).
        var made = await _clusterRepository.CreateAccountInClusterAsync(
            email, displayName, string.Empty, clusterId, cancellationToken,
            isDemo: await _accessControlService.IsDemoAccountAsync(User, cancellationToken));
        await _clusterRepository.UpsertClusterMembershipAsync(email, clusterId, role, cancellationToken);
        if (!made)
        {
            // Someone made the account a moment ago: it only joins the cluster, as an existing account does (finding R19).
            await AuditUserSavedAsync("Cluster user's membership saved.", email, null, clusterId, role, false, cancellationToken);
            TempData["StatusMessage"] = AlreadyHasAnAccount;
            return Redirect(back);
        }

        await AuditUserSavedAsync("Cluster user created.", email, displayName, clusterId, role, false, cancellationToken);
        var invitation = await InviteAsync(email, Invitations.InvitedEvent, "One-time password made.", cancellationToken);
        TempData["StatusMessage"] = Invitations.Added;
        if (invitation.Password is { } given)
        {
            PasswordShownOnce.Put(TempData, given, Invitations.GiveLine(given));
        }

        return Redirect(back);
    }

    /// <summary>
    /// "Make a new one-time password" on a user's row (G5a, decision 144): shown once; only for a person who hasn't chosen a
    /// password yet, and only where this admin may change the account's name and password (finding R19).
    /// </summary>
    [HttpPost("users/send-invitation")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendInvitation(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email").Trim().ToLowerInvariant();
        if (email.Length == 0 || !EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            return Redirect("/cluster-admin/users");
        }

        var back = $"/cluster-admin/users?openUser={Uri.EscapeDataString(email)}";
        var rights = await _accessControlService.RightsOverAccountAsync(User, email, cancellationToken);
        if (rights.Refusal is { } refusal)
        {
            TempData["ErrorMessage"] = refusal;
            return Redirect(back);
        }

        if (!rights.Exists || !rights.MayChangeNameAndPassword)
        {
            TempData["ErrorMessage"] = AccessControlService.CantChangeThisAccount;
            return Redirect(back);
        }

        if (!Invitations.IsOpen(await _clusterRepository.GetUserByEmailAsync(email, cancellationToken)))
        {
            TempData["ErrorMessage"] = Invitations.NoOpenInvitation;
            return Redirect(back);
        }

        var invitation = await InviteAsync(email, Invitations.ResentEvent, "New one-time password made.", cancellationToken);
        if (invitation.Password is { } given)
        {
            TempData["StatusMessage"] = Invitations.MadeAgain;
            PasswordShownOnce.Put(TempData, given, Invitations.GiveLine(given));
        }
        else
        {
            TempData["ErrorMessage"] = Invitations.NoOpenInvitation;
        }

        return Redirect(back);
    }

    /// <summary>The invitation and its audit line; never shows or stores the one-time password anywhere but in its hash.</summary>
    private async Task<InvitationOutcome> InviteAsync(string email, string eventType, string message, CancellationToken cancellationToken)
    {
        var invitation = _auth is null ? InvitationOutcome.NotInvited : await _auth.InviteAsync(email, cancellationToken);
        if (invitation.Invited)
        {
            await AppendClusterAdminAuditAsync(
                eventType,
                message,
                new BsonDocument
                {
                    ["email"] = email,
                    ["validUntil"] = invitation.ValidUntil.ToString("O")
                },
                "user",
                email,
                cancellationToken);
        }

        return invitation;
    }

    private Task AuditUserSavedAsync(string message, string email, string? name, string? clusterId, string? role, bool passwordChanged, CancellationToken cancellationToken)
    {
        var metadata = new BsonDocument { ["email"] = email, ["passwordChanged"] = passwordChanged };
        if (name is not null) metadata["name"] = name;
        if (clusterId is not null) metadata["clusterId"] = clusterId;
        if (role is not null) metadata["role"] = role;
        return AppendClusterAdminAuditAsync("cluster.user.saved", message, metadata, "user", email, cancellationToken);
    }

    [HttpPost("users/delete-membership")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUserMembership(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email");
        var clusterId = Text(Request.Form, "clusterId");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId) || !EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            return Redirect($"/cluster-admin/users{(string.IsNullOrWhiteSpace(email) ? string.Empty : $"?openUser={Uri.EscapeDataString(email)}")}");
        }

        if (!await _accessControlService.CanAdministerClusterAsync(User, clusterId, cancellationToken))
        {
            return NotFound();
        }

        var rights = await _accessControlService.RightsOverAccountAsync(User, email, cancellationToken);
        if (rights.Refusal is { } refusal)
        {
            TempData["ErrorMessage"] = refusal;
            return Redirect($"/cluster-admin/users?openUser={Uri.EscapeDataString(email)}");
        }

        await _clusterRepository.DeleteClusterMembershipAsync(email, clusterId, cancellationToken);
        TempData["StatusMessage"] = await _clusterRepository.MembershipRemovedMessageAsync(email, clusterId, cancellationToken);
        await AppendClusterAdminAuditAsync(
            "cluster.user.membership.deleted",
            "Cluster user membership deleted.",
            new BsonDocument
            {
                ["email"] = email,
                ["clusterId"] = clusterId
            },
            "user",
            email,
            cancellationToken);
        return Redirect($"/cluster-admin/users?openUser={Uri.EscapeDataString(email)}");
    }

    private async Task<bool> ValidateClusterTokenScopeAsync(string tokenId, CancellationToken cancellationToken)
    {
        var token = await _externalApiRepository.GetTokenByIdAsync(tokenId, cancellationToken);
        if (token == null)
        {
            return false;
        }

        var managedClusterIds = await ManagedClusterIdsAsync(cancellationToken);
        return TokenIsInManagedScope(token, managedClusterIds);
    }

    private async Task<bool> CanAdministerAllClustersAsync(IEnumerable<string> clusterIds, CancellationToken cancellationToken)
    {
        foreach (var clusterId in clusterIds)
        {
            if (!await _accessControlService.CanAdministerClusterAsync(User, clusterId, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private bool TokenIsInManagedScope(BsonDocument token, IReadOnlySet<string> managedClusterIds)
    {
        if (AccessControlService.IsAdmin(User))
        {
            return true;
        }

        if (token.GetValue("globalAccess", false).ToBoolean()
            || token.GetValue("allowUnassigned", false).ToBoolean())
        {
            return false;
        }

        var tokenClusterIds = token.GetValue("clusterIds", new BsonArray()) as BsonArray ?? new BsonArray();
        var clusterIds = tokenClusterIds
            .Select(entry => entry.ToString() ?? string.Empty)
            .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
            .ToList();
        return clusterIds.Count > 0
            && clusterIds.All(clusterId => managedClusterIds.Contains(clusterId));
    }

    private static ApiTokenViewModel MapApiToken(BsonDocument token, IReadOnlyDictionary<string, string> clusterNamesById)
    {
        var tokenClusterIds = token.GetValue("clusterIds", new BsonArray()) as BsonArray ?? new BsonArray();
        var clusterNames = tokenClusterIds
            .Select(entry => entry.ToString() ?? string.Empty)
            .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
            .Select(clusterId => ClusterTokenScopeLabel(clusterId, clusterNamesById))
            .ToList();
        return new ApiTokenViewModel
        {
            TokenId = BsonHelpers.GetString(token, "tokenId"),
            Name = BsonHelpers.GetString(token, "name"),
            AccessMode = BsonHelpers.GetString(token, "accessMode"),
            GlobalAccess = token.GetValue("globalAccess", false).ToBoolean(),
            AllowUnassigned = token.GetValue("allowUnassigned", false).ToBoolean(),
            IsActive = token.GetValue("isActive", false).ToBoolean(),
            IsSample = token.GetValue("isSample", false).ToBoolean(),
            ClusterIdsLabel = clusterNames.Count == 0 ? "No customers" : string.Join(", ", clusterNames), // a customer admin's page (W07)
            ClusterScopeNames = clusterNames,
            CreatedAt = BsonHelpers.GetString(token, "createdAt"),
            UpdatedAt = BsonHelpers.GetString(token, "updatedAt"),
            LastUsedAt = BsonHelpers.GetString(token, "lastUsedAt")
        };
    }

    private static string ClusterTokenScopeLabel(string clusterId, IReadOnlyDictionary<string, string> clusterNamesById)
    {
        return clusterNamesById.TryGetValue(clusterId, out var clusterName) && !string.IsNullOrWhiteSpace(clusterName)
            ? clusterName
            : clusterId;
    }

    private static ExternalTokenAccessMode ParseTokenMode(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "readwritesign" => ExternalTokenAccessMode.Lifecycle,
            "lifecycle" => ExternalTokenAccessMode.Lifecycle,
            "sign" => ExternalTokenAccessMode.Sign,
            "readwrite" => ExternalTokenAccessMode.ReadWrite,
            _ => ExternalTokenAccessMode.Read
        };
    }

    private async Task<HashSet<string>> ManagedClusterIdsAsync(CancellationToken cancellationToken)
    {
        if (AccessControlService.IsAdmin(User))
        {
            var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
            return clusters
                .Select(cluster => BsonHelpers.GetString(cluster, "clusterId"))
                .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        var managedClusterIds = await _accessControlService.GetAdministeredClusterIdsForUserAsync(User, cancellationToken);
        return managedClusterIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<ClusterViewModel> BuildClusterViewModels(IEnumerable<BsonDocument> clusters) =>
        clusters
            .Select(cluster => new ClusterViewModel
            {
                ClusterId = BsonHelpers.GetString(cluster, "clusterId"),
                Name = BsonHelpers.GetString(cluster, "name"),
                CreatedAt = BsonHelpers.GetString(cluster, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(cluster, "updatedAt")
            })
            .OrderBy(cluster => cluster.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string Text(IFormCollection form, string key, string? fallback = "")
    {
        var value = form[key].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback ?? string.Empty : value;
    }

    private string CurrentActor()
    {
        var email = AccessControlService.CurrentEmail(User);
        return string.IsNullOrWhiteSpace(email) ? "cluster-admin" : email;
    }

    private Task AppendClusterAdminAuditAsync(
        string eventType,
        string message,
        BsonDocument? metadata,
        string entityType,
        string entityId,
        CancellationToken cancellationToken)
    {
        return _applicationAuditService.AppendApplicationAuditEventAsync(
            eventType,
            CurrentActor(),
            "clusterAdmin",
            "cluster-admin-ui",
            message,
            metadata,
            entityType,
            entityId,
            cancellationToken: cancellationToken);
    }
}
