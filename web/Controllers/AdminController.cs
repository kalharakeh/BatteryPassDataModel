// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using MongoDB.Bson;
using MongoDB.Driver;
using System.Globalization;
using System.Text.Json;
using BCryptNet = BCrypt.Net.BCrypt;

namespace BatteryPassWeb.Controllers;

[Authorize(Policy = "AdminOnly")]
[Route("admin")]
public class AdminController : Controller
{
    // (Battery Pass; K. Al-Harakeh)
    private readonly ClusterRepository _clusterRepository;
    private readonly ExternalApiRepository _externalApiRepository;
    private readonly ApplicationAuditService _applicationAuditService;
    private readonly ApplicationSettingsService _applicationSettingsService;
    private readonly DppStore _dppStore;
    private readonly DemoDataService _demoData;
    private readonly AuthService? _auth;

    public AdminController(
        ClusterRepository clusterRepository,
        ExternalApiRepository externalApiRepository,
        ApplicationAuditService applicationAuditService,
        ApplicationSettingsService applicationSettingsService,
        DppStore dppStore,
        DemoDataService demoData,
        AuthService? auth = null)
    {
        _auth = auth;
        _clusterRepository = clusterRepository;
        _externalApiRepository = externalApiRepository;
        _applicationAuditService = applicationAuditService;
        _applicationSettingsService = applicationSettingsService;
        _dppStore = dppStore;
        _demoData = demoData;
    }

    [HttpGet("")]
    public IActionResult Index()
    {
        return Redirect("/admin/batteries");
    }

    /// <summary>The team's help moved into the one Help area (decision 30).</summary>
    [HttpGet("help")]
    public IActionResult Help() => Redirect("/help/team");

    /// <summary>Where the audit log finds the battery whose history it shows (redesign R6).</summary>
    public const string AuditBatteryKey = "AuditBattery";

    /// <summary>The old app's "Manage passports" address leads to the batteries (redesign R6; the cluster admins' one already does).</summary>
    [HttpGet("passports")]
    public IActionResult Passports() => Redirect("/admin/batteries");

    [HttpGet("audit")]
    public async Task<IActionResult> AuditLog(
        [FromQuery] string? q,
        [FromQuery] string? entityType,
        [FromQuery] string? category,
        [FromQuery] string? actor,
        [FromQuery] string? source,
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] int? show,
        [FromServices] AuditLines auditLines,
        CancellationToken cancellationToken)
    {
        // Opened from a battery's History link (q is its pack ID): say whose history it is, and lead back (redesign R6).
        if (!string.IsNullOrWhiteSpace(q) && await _dppStore.GetAsync<BatteryPack>(q.Trim(), cancellationToken) is { } pack)
        {
            // Its other passports' histories, when it was placed on the market again (redesign R6, the owner's item 12).
            var others = (await BatteryPassWeb.Dpp.Pages.PassportChains.ForAsync(_dppStore, pack, cancellationToken))
                .Where(link => !link.IsThis)
                .Select(link => new AuditBatteryLink($"Passport {link.Number}", $"/admin/audit?q={Uri.EscapeDataString(link.PackId)}"))
                .ToArray();
            ViewData[AuditBatteryKey] = new AuditBattery(
                pack.Values.GetValueOrDefault("batterySerialNumber")?.Value?.GetValue<string>() ?? pack.Id,
                BatteryPassWeb.Dpp.Pages.BatteryPages.BatteryHref(pack.Id),
                others);
        }

        // 20 events at a time (finding U22). The longest list is always read, so each day can say how many events it has.
        const int PageSize = 20;
        const int Longest = 1000;
        var shown = Math.Clamp(show ?? PageSize, PageSize, Longest);
        var filter = new ApplicationAuditFilter(
            Search: q ?? string.Empty,
            EntityType: entityType ?? string.Empty,
            Category: category ?? string.Empty,
            Actor: actor ?? string.Empty,
            Source: source ?? string.Empty,
            From: from ?? string.Empty,
            To: to ?? string.Empty,
            Limit: Longest);
        string? cutOffAt = null; // set when the read left events out, so a day's number can say "+"
        var events = await _applicationAuditService.ListApplicationAuditEventsAsync(filter, newest => cutOffAt = newest, cancellationToken);
        var lines = await auditLines.DescribeAsync(events.Take(shown).ToArray(), cancellationToken);
        return View("AuditLog", new ApplicationAuditLogViewModel
        {
            Filter = filter,
            Events = events.Take(shown).ToArray(),
            Days = AuditLines.ByDay(lines, auditLines.Zone, DateTimeOffset.UtcNow),
            DayTotals = AuditLines.DayTotals(events, auditLines.Zone),
            FirstShortDay = AuditLines.FirstShortDay(events, auditLines.Zone, cutOffAt),
            Show = shown,
            HasMore = events.Count > shown,
            Zone = auditLines.Zone,
        });
    }

    [HttpGet("clusters")]
    public async Task<IActionResult> Clusters([FromQuery] string? tab, [FromQuery] string? q, CancellationToken cancellationToken, [FromServices] BatteryPassWeb.Dpp.Pages.GuestPages? guests = null)
    {
        // The batteries and their cluster assignments moved to the batteries pages (plan 2d-2).
        if (NormalizeTab(tab) is "batteries" or "battery")
        {
            return Redirect(string.IsNullOrWhiteSpace(q) ? "/admin/batteries" : $"/admin/batteries?q={Uri.EscapeDataString(q)}");
        }

        // The battery families moved to their own pages, and the attribute catalogue replaced the editable-fields tab.
        if (tab?.Equals("products", StringComparison.OrdinalIgnoreCase) == true)
        {
            return Redirect("/admin/families");
        }

        if (tab?.Equals("local-editable-fields", StringComparison.OrdinalIgnoreCase) == true)
        {
            return Redirect("/admin/clusters");
        }

        var selectedTab = NormalizeTab(tab);
        var selectedCredentialTab = NormalizeCredentialTab(tab);
        var viewOnly = AccessControlService.ReadsTeamPagesOnly(User);
        if (viewOnly && selectedTab == "api-token-management")
        {
            // "Team (view only)" never sees the API tokens (decision 149): not the tab, not a name or a count.
            return Forbid();
        }

        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var clusterViewModels = clusters
            .Select(cluster => new ClusterViewModel
            {
                ClusterId = BsonHelpers.GetString(cluster, "clusterId"),
                Name = BsonHelpers.GetString(cluster, "name"),
                CreatedAt = BsonHelpers.GetString(cluster, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(cluster, "updatedAt"),
                Authorisation = WrittenAuthorisation.Of(cluster), // finding R20
            })
            .Where(cluster => !string.IsNullOrWhiteSpace(cluster.ClusterId))
            .OrderBy(cluster => cluster.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var clusterNamesById = clusterViewModels.ToDictionary(cluster => cluster.ClusterId, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase);
        var needsUsers = selectedTab is "users" or "clusters";
        var needsCredentials = !viewOnly && selectedTab is "api-token-management" or "clusters"; // the clusters tab counts each cluster's tokens
        IReadOnlyList<BsonDocument> users = needsUsers
            ? await _clusterRepository.ListUsersAsync(cancellationToken)
            : Array.Empty<BsonDocument>();
        IReadOnlyList<BsonDocument> memberships = needsUsers
            ? await _clusterRepository.ListClusterMembershipsAsync(cancellationToken)
            : Array.Empty<BsonDocument>();
        IReadOnlyList<BsonDocument> apiTokens = needsCredentials
            ? await _externalApiRepository.ListTokensAsync(cancellationToken)
            : Array.Empty<BsonDocument>();

        var now = _auth?.UtcNow ?? DateTimeOffset.UtcNow;
        var model = new AdminClusterViewModel
        {
            SelectedTab = selectedTab,
            SelectedCredentialTab = selectedCredentialTab,
            Clusters = clusterViewModels,
            Users = users.Select(user => new UserViewModel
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
            }).ToList(),
            Memberships = memberships.Select(membership => new ClusterMembershipViewModel
            {
                Email = BsonHelpers.GetString(membership, "email"),
                ClusterId = BsonHelpers.GetString(membership, "clusterId"),
                Role = BsonHelpers.GetString(membership, "role"),
                CreatedAt = BsonHelpers.GetString(membership, "createdAt"),
                UpdatedAt = BsonHelpers.GetString(membership, "updatedAt")
            }).ToList(),
            ApiTokens = apiTokens.Select(token =>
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
                    ClusterIdsLabel = clusterNames.Count == 0 ? "No clusters" : string.Join(", ", clusterNames),
                    ClusterIds = tokenClusterIds.Select(entry => entry.ToString() ?? string.Empty).Where(clusterId => !string.IsNullOrWhiteSpace(clusterId)).ToList(),
                    ClusterScopeNames = clusterNames,
                    CreatedAt = BsonHelpers.GetString(token, "createdAt"),
                    UpdatedAt = BsonHelpers.GetString(token, "updatedAt"),
                    LastUsedAt = BsonHelpers.GetString(token, "lastUsedAt")
                };
            }).OrderBy(token => token.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            StatusMessage = TempData["StatusMessage"]?.ToString() ?? string.Empty,
            ErrorMessage = TempData["ErrorMessage"]?.ToString() ?? string.Empty,
            GeneratedCredential = viewOnly ? string.Empty : TempData["GeneratedCredential"]?.ToString() ?? string.Empty,
            GeneratedCredentials = !viewOnly && TempData["GeneratedCredentials"] is string tokens ? JsonSerializer.Deserialize<List<DemoToken>>(tokens) ?? [] : [],
            HasDemoData = await _demoData.HasDemoDataAsync(cancellationToken),
            DemoAccountsPossible = _demoData.AccountsPossible,
            DemoBatteryCount = BatteryPassWeb.Dpp.Demo.DemoDataService.BatteryCount,
            SessionTimeoutMinutes = await _applicationSettingsService.GetSessionTimeoutMinutesAsync(cancellationToken)
        };

        ViewData[DemoDataSwitch.ViewDataKey] = _demoData.Enabled;
        // Decision 145, item 5: the guests of every customer on the team's Users tab, with the customer admin's actions.
        if (selectedTab == "users" && guests is not null)
        {
            var everyCustomer = clusters.Select(cluster => BsonHelpers.GetString(cluster, "clusterId")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            ViewData[BatteryPassWeb.Dpp.Pages.GuestPages.ViewKey] = await guests.ForAsync(everyCustomer, team: true, cancellationToken);
            ViewData[GuestAccessController.ReturnToField] = GuestAccessController.ReturnToTeam;
        }

        return View(model);
    }

    [HttpPost("clusters/create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCluster(CancellationToken cancellationToken)
    {
        var name = Text(Request.Form, "name");
        var clusterId = Text(Request.Form, "clusterId");
        if (string.IsNullOrWhiteSpace(name))
        {
            return Redirect("/admin/clusters?tab=clusters");
        }

        if (string.IsNullOrWhiteSpace(clusterId))
        {
            clusterId = $"cluster-{Guid.NewGuid():N}";
        }
        clusterId = ClusterRepository.NormalizeClusterId(clusterId);

        await _clusterRepository.EnsureIndexesAsync(cancellationToken);
        if (await _clusterRepository.GetClusterByIdAsync(clusterId, cancellationToken) != null)
        {
            TempData["ErrorMessage"] = "Cluster ID already exists.";
            TempData["ClusterCreateName"] = name;
            TempData["ClusterCreateId"] = clusterId;
            return Redirect("/admin/clusters?tab=clusters");
        }

        // Tokens left over from a cluster deleted before W8 with this ID would reach the new customer: they go first (H1 round two).
        var leftover = await RevokeClusterAccessAsync(clusterId, cancellationToken);
        try
        {
            await _clusterRepository.UpsertClusterAsync(clusterId, name, cancellationToken);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            TempData["ErrorMessage"] = "Cluster ID already exists.";
            TempData["ClusterCreateName"] = name;
            TempData["ClusterCreateId"] = clusterId;
            return Redirect("/admin/clusters?tab=clusters");
        }
        await AppendAdminAuditAsync(
            "cluster.created",
            "Cluster created.",
            new BsonDocument
            {
                ["clusterId"] = clusterId,
                ["name"] = name
            }.AddRange(leftover.Metadata),
            "cluster",
            clusterId,
            cancellationToken);
        return Redirect("/admin/clusters?tab=clusters");
    }

    [HttpPost("clusters/update")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCluster(CancellationToken cancellationToken)
    {
        var clusterId = Text(Request.Form, "clusterId");
        var name = Text(Request.Form, "name");
        await _clusterRepository.UpdateClusterNameAsync(clusterId, name, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.updated",
            "Cluster updated.",
            new BsonDocument
            {
                ["clusterId"] = clusterId,
                ["name"] = name
            },
            "cluster",
            clusterId,
            cancellationToken);
        return Redirect("/admin/clusters?tab=clusters");
    }

    /// <summary>
    /// Finding R20 (the owner's decision, 10 Nov 2026): the team records that the cluster is authorised in writing to
    /// update passport data, with the date of the authorisation, or takes it away again. Both go to the audit log.
    /// </summary>
    [HttpPost("clusters/authorisation")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClusterAuthorisation([FromServices] TimeProvider clock, CancellationToken cancellationToken)
    {
        var clusterId = ClusterRepository.NormalizeClusterId(Text(Request.Form, "clusterId"));
        var now = clock.GetUtcNow().UtcDateTime;
        if (await _clusterRepository.GetClusterByIdAsync(clusterId, cancellationToken) is not { } cluster)
        {
            TempData["ErrorMessage"] = "That cluster doesn't exist any more.";
            return Redirect("/admin/clusters?tab=clusters");
        }

        var name = BsonHelpers.GetString(cluster, "name");
        if (Text(Request.Form, "remove") == "true")
        {
            if (await _clusterRepository.RemoveWrittenAuthorisationAsync(clusterId, now, cancellationToken, takenAwayBy: CurrentActor()))
            {
                await AppendAdminAuditAsync(
                    "cluster.authorisation-removed",
                    $"Cluster {name}: the written authorisation to update passport data was taken away.",
                    new BsonDocument { ["clusterId"] = clusterId },
                    "cluster",
                    clusterId,
                    cancellationToken);
            }

            TempData["StatusMessage"] = $"{name} is no longer authorised to update passport data. Its admins and tokens can still read.";
            return Redirect("/admin/clusters?tab=clusters");
        }

        var today = DateOnly.FromDateTime(now);
        if (Text(Request.Form, "authorised") != "true")
        {
            TempData["ErrorMessage"] = "Tick \"Authorised in writing to update passport data\" to record it.";
            return Redirect("/admin/clusters?tab=clusters");
        }

        if (!DateOnly.TryParseExact(Text(Request.Form, "on"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) || on > today)
        {
            TempData["ErrorMessage"] = "Give the date of the written authorisation: today or a day before.";
            return Redirect("/admin/clusters?tab=clusters");
        }

        var who = CurrentActor();
        await _clusterRepository.SetWrittenAuthorisationAsync(clusterId, on, who, now, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.authorised",
            $"Cluster {name}: authorised in writing to update passport data, on {on.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.",
            new BsonDocument { ["clusterId"] = clusterId, ["authorisedOn"] = on.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            "cluster",
            clusterId,
            cancellationToken);
        TempData["StatusMessage"] = $"{name} is authorised to update passport data.";
        return Redirect("/admin/clusters?tab=clusters");
    }

    [HttpPost("clusters/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCluster(CancellationToken cancellationToken)
    {
        var clusterId = Text(Request.Form, "clusterId");
        var batteryCount = await _dppStore.CountPacksInClusterAsync(clusterId, cancellationToken);
        var membershipCount = await _clusterRepository.CountMembershipsByClusterAsync(clusterId, cancellationToken);
        if (batteryCount > 0 || membershipCount > 0)
        {
            TempData["ErrorMessage"] = $"Cluster {clusterId} has {batteryCount} linked battery(ies) and {membershipCount} linked user membership(s). Use force delete only after confirming linked data removal.";
            return Redirect("/admin/clusters?tab=clusters");
        }

        await _clusterRepository.DeleteClusterAsync(clusterId, cancellationToken);
        var gone = await RevokeClusterAccessAsync(clusterId, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.deleted",
            $"Cluster deleted. {gone.Words}",
            new BsonDocument { ["clusterId"] = clusterId }.AddRange(gone.Metadata),
            "cluster",
            clusterId,
            cancellationToken);
        return Redirect("/admin/clusters?tab=clusters");
    }

    [HttpPost("clusters/force-delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForceDeleteClusterAsync(CancellationToken cancellationToken)
    {
        var clusterId = Text(Request.Form, "clusterId");
        var confirmation = Text(Request.Form, "confirmation");
        if (!confirmation.Equals("I understand this deletes linked cluster data", StringComparison.Ordinal))
        {
            TempData["ErrorMessage"] = "Type: I understand this deletes linked cluster data";
            return Redirect("/admin/clusters?tab=clusters");
        }

        var batteriesCleared = await _dppStore.ClearClusterAsync(clusterId, cancellationToken);
        await _clusterRepository.DeleteClusterAsync(clusterId, cancellationToken);
        var gone = await RevokeClusterAccessAsync(clusterId, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.deleted",
            $"Cluster force-deleted after linked data was cleared. {gone.Words}",
            new BsonDocument
            {
                ["clusterId"] = clusterId,
                ["forceDelete"] = true,
                ["batteriesCleared"] = batteriesCleared
            }.AddRange(gone.Metadata),
            "cluster",
            clusterId,
            cancellationToken);
        return Redirect("/admin/clusters?tab=clusters");
    }

    /// <summary>What deleting a cluster ended besides the cluster (finding W8), for the audit entry.</summary>
    private sealed record ClusterAccessGone(int TokensRevoked, int TokensNarrowed, int HandOversCancelled)
    {
        public BsonDocument Metadata => new()
        {
            ["tokensRevoked"] = TokensRevoked,
            ["tokensNarrowed"] = TokensNarrowed,
            ["handOversCancelled"] = HandOversCancelled,
        };

        public string Words =>
            $"{Count(TokensRevoked, "token")} revoked, {Count(TokensNarrowed, "token")} narrowed and {Count(HandOversCancelled, "waiting hand-over")} cancelled.";

        private static string Count(int number, string noun) => $"{number} {noun}{(number == 1 ? string.Empty : "s")}";
    }

    /// <summary>
    /// A deleted cluster's tokens stop at once and its waiting hand-overs end, in the same action (finding W8): otherwise a
    /// new cluster made with the same ID would find them working.
    /// </summary>
    private async Task<ClusterAccessGone> RevokeClusterAccessAsync(string clusterId, CancellationToken cancellationToken)
    {
        var actor = AccessControlService.CurrentEmail(User);
        var (revoked, narrowed) = await _externalApiRepository.RevokeClusterAsync(clusterId, string.IsNullOrWhiteSpace(actor) ? "admin" : actor, cancellationToken);
        var handOvers = await _dppStore.CancelWaitingHandOversOfClusterAsync(clusterId, string.IsNullOrWhiteSpace(actor) ? "admin" : actor, DateTime.UtcNow, cancellationToken);
        return new ClusterAccessGone(revoked, narrowed, handOvers);
    }

    [HttpPost("clusters/assign-user")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignUserMembership(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email");
        var clusterId = Text(Request.Form, "clusterId");
        var role = Text(Request.Form, "role", "member");
        if (!EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            TempData["ErrorMessage"] = EmailAddressRule.Words;
            return Redirect("/admin/clusters?tab=users");
        }

        if (!ClusterRepository.IsClusterMembershipRole(role))
        {
            TempData["ErrorMessage"] = ClusterRepository.OnlyTwoClusterRoles;
            return Redirect($"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}");
        }

        // A membership belongs to an account; one for an address without an account would wait for whoever makes it (finding R19).
        if (await _clusterRepository.GetUserByEmailAsync(email, cancellationToken) is null)
        {
            TempData["ErrorMessage"] = NoSuchAccount;
            return Redirect("/admin/clusters?tab=users");
        }

        // ... and to a cluster that exists (finding W7).
        if (!await _clusterRepository.ClusterExistsAsync(clusterId, cancellationToken))
        {
            TempData["ErrorMessage"] = ClusterRepository.NoSuchCluster;
            return Redirect("/admin/clusters?tab=users");
        }

        await _clusterRepository.UpsertClusterMembershipAsync(email, clusterId, role, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.user.assigned",
            "User assigned to cluster.",
            new BsonDocument
            {
                ["email"] = email,
                ["clusterId"] = clusterId,
                ["role"] = role
            },
            "cluster",
            clusterId,
            cancellationToken);
        return Redirect($"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}");
    }

    /// <summary>The team's "Add user" with an address that has an account (finding S04).</summary>
    public const string AlreadyHasAnAccount = "This address already has an account. Change it from its row in the list.";
    public const string NotYourOwnAccess = "You can't lower your own access. Ask a colleague in the team.";
    public const string NoSuchAccount = "No account has this email.";
    public const string LastTeamAccount = "This is the last team account, so it keeps its access.";

    [HttpPost("clusters/save-user")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveUser(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email))
        {
            return Redirect("/admin/clusters?tab=users");
        }

        // One rule for every typed address (finding W6): the whole rule for a new account, the look-up part for an account that exists.
        var typedEmail = Request.Form["email"].FirstOrDefault();
        if (!EmailAddressRule.IsClean(typedEmail))
        {
            TempData["ErrorMessage"] = EmailAddressRule.Words;
            return Redirect("/admin/clusters?tab=users");
        }

        var displayName = Text(Request.Form, "name", email);
        var password = Text(Request.Form, "password");
        var requestedSystemRole = Text(Request.Form, "systemRole", "member");
        var existingUser = await _clusterRepository.GetUserByEmailAsync(email, cancellationToken);
        if (existingUser == null && EmailAddressRule.Problem(typedEmail) is { } newAddressProblem)
        {
            TempData["ErrorMessage"] = newAddressProblem;
            return Redirect("/admin/clusters?tab=users");
        }

        // A membership is for a cluster that exists (finding W7): refused before the account is touched.
        if (!string.IsNullOrWhiteSpace(Text(Request.Form, "clusterId"))
            && !await _clusterRepository.ClusterExistsAsync(Text(Request.Form, "clusterId"), cancellationToken))
        {
            TempData["ErrorMessage"] = ClusterRepository.NoSuchCluster;
            return Redirect("/admin/clusters?tab=users");
        }

        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            NormalizeSystemRole(requestedSystemRole)
        };
        var back = $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}";
        if (!string.IsNullOrWhiteSpace(Text(Request.Form, "clusterId")) && !ClusterRepository.IsClusterMembershipRole(Text(Request.Form, "role", "member")))
        {
            TempData["ErrorMessage"] = ClusterRepository.OnlyTwoClusterRoles;
            return Redirect(back);
        }

        // "Add user" makes new accounts only; an existing one is changed from its own row: "access" (name and access) or
        // "password" (finding S04).
        var change = Text(Request.Form, "change").ToLowerInvariant();
        if (existingUser != null && change is not ("access" or "password"))
        {
            TempData["ErrorMessage"] = AlreadyHasAnAccount;
            return Redirect(back);
        }

        if (existingUser == null && change is ("access" or "password"))
        {
            TempData["ErrorMessage"] = NoSuchAccount;
            return Redirect("/admin/clusters?tab=users");
        }

        // A new account is invited (decision 51, finding U15): no password is typed; a password in the form is ignored.
        if (existingUser == null)
        {
            return await AddAndInviteAsync(email, displayName, roles, back, cancellationToken);
        }

        // "Set a temporary password" (decision 144): the only reset; the app sends no e-mail.
        if (change == "password")
        {
            return await SetTemporaryPasswordAsync(email, password, Request.Form["make"].Count > 0, back, cancellationToken);
        }

        // A team account keeps its access when it is your own (a colleague lowers it) or the last one (finding S04).
        if (existingUser != null
            && AccessControlService.RolesOf(existingUser).Contains(AccessControlService.RoleAdmin, StringComparer.Ordinal)
            && !roles.Contains(AccessControlService.RoleAdmin))
        {
            if (string.Equals(email, AccessControlService.CurrentEmail(User).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = NotYourOwnAccess;
                return Redirect(back);
            }

            if (await CountTeamAccountsAsync(cancellationToken) <= 1)
            {
                TempData["ErrorMessage"] = LastTeamAccount;
                return Redirect(back);
            }
        }

        // An account that gets access across the app for the first time gets a new password in the same step: someone
        // else (the cluster admin who made it) may know the old one (finding R19). Decision 144: the app makes a temporary
        // one, shown once, and the old one stops working.
        var needsNewPassword = !AccessControlService.HasAppWideRole(AccessControlService.RolesOf(existingUser))
            && AccessControlService.HasAppWideRole(roles);
        if (needsNewPassword)
        {
            // The old password goes before the access is written: the account never holds the access with a password
            // someone else may know, even if what follows fails.
            if (_auth is null || !await _clusterRepository.RemovePasswordAsync(email, cancellationToken))
            {
                TempData["ErrorMessage"] = TemporaryPasswordNotMade;
                return Redirect(back);
            }
        }

        if (!await _clusterRepository.UpsertUserAsync(email, displayName, roles.ToList(), passwordHash: null, cancellationToken))
        {
            // The unique index refused a second account for this address in other capitals (decision 138): nothing was made.
            TempData["ErrorMessage"] = AlreadyHasAnAccount;
            return Redirect(back);
        }

        var clusterId = Text(Request.Form, "clusterId");
        if (!string.IsNullOrWhiteSpace(clusterId))
        {
            var membershipRole = Text(Request.Form, "role", "member");
            await _clusterRepository.UpsertClusterMembershipAsync(email, clusterId, membershipRole, cancellationToken);
        }

        await AppendAdminAuditAsync(
            "cluster.user.saved",
            existingUser == null ? "User created." : "User updated.",
            new BsonDocument
            {
                ["email"] = email,
                ["name"] = displayName,
                ["roles"] = new BsonArray(roles.Select(role => (BsonValue)role)),
                ["clusterId"] = clusterId,
                ["passwordChanged"] = false
            },
            "user",
            email,
            cancellationToken);

        TempData["StatusMessage"] = "Saved.";
        if (needsNewPassword)
        {
            if (await GiveTemporaryPasswordAsync(email, null, cancellationToken) is { } given)
            {
                TempData["StatusMessage"] = $"Saved. {AccessControlService.NewPasswordForAppWideRole}";
                PasswordShownOnce.Put(TempData, given, Invitations.GiveTemporaryLine(given));
            }
            else
            {
                TempData.Remove("StatusMessage");
                TempData["ErrorMessage"] = AccessWithoutTemporaryPassword;
            }
        }

        return Redirect(back);
    }

    /// <summary>The access across the app was not given: its new temporary password could not be made.</summary>
    public const string TemporaryPasswordNotMade = "Nothing was saved: the new temporary password that comes with access across the app could not be made. Try again.";

    /// <summary>The access was saved but its temporary password could not be made: the account has no password that works.</summary>
    public const string AccessWithoutTemporaryPassword = "The access was saved, but its temporary password could not be made: the old password no longer works. Use 'Set a temporary password' on the row.";

    /// <summary>Your own password is changed on the Account page, with your current one (decision 144).</summary>
    public const string OwnPasswordOnAccountPage = "Change your own password on the Account page.";

    /// <summary>
    /// "Set a temporary password" on a user's row (decision 144): the admin types one (at least 12 characters) or has the
    /// app make one; the person's own password stops working, and at the next log-in they choose a new one. The temporary
    /// password is shown once on the page; it works for 7 days.
    /// </summary>
    private async Task<IActionResult> SetTemporaryPasswordAsync(string email, string typed, bool make, string back, CancellationToken cancellationToken)
    {
        if (string.Equals(email, AccessControlService.CurrentEmail(User).Trim(), StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = OwnPasswordOnAccountPage;
            return Redirect(back);
        }

        var password = make ? null : typed;
        if (!make && string.IsNullOrWhiteSpace(typed))
        {
            TempData["ErrorMessage"] = TemporaryPasswordNeeded;
            return Redirect(back);
        }

        if (password is not null && AuthService.NewPasswordProblem(password.Trim()) is { } shortPassword)
        {
            TempData["ErrorMessage"] = shortPassword;
            return Redirect(back);
        }

        if (await GiveTemporaryPasswordAsync(email, password, cancellationToken) is not { } given)
        {
            TempData["ErrorMessage"] = NoSuchAccount;
            return Redirect(back);
        }

        TempData["StatusMessage"] = TemporaryPasswordSet;
        PasswordShownOnce.Put(TempData, given, Invitations.GiveTemporaryLine(given));
        return Redirect(back);
    }

    public const string TemporaryPasswordNeeded = "Type a temporary password, or press 'Make one'.";
    public const string TemporaryPasswordSet = "Temporary password set. Their old password no longer works.";

    /// <summary>Removes the account's own password, then gives a temporary one, with its audit line (never the password).</summary>
    private async Task<OneTimePassword?> GiveTemporaryPasswordAsync(string email, string? typed, CancellationToken cancellationToken)
    {
        // Battery Pass - Kassem Al-Harakeh
        if (_auth is null || !await _clusterRepository.RemovePasswordAsync(email, cancellationToken)
            || await _auth.IssueTemporaryPasswordAsync(email, typed, cancellationToken) is not { } given)
        {
            return null;
        }

        await AppendAdminAuditAsync(
            TemporaryPasswordEvent,
            "Temporary password set.",
            new BsonDocument
            {
                ["email"] = email,
                ["setBy"] = AccessControlService.CurrentEmail(User),
                ["validUntil"] = given.ValidUntil.ToString("O")
            },
            "user",
            email,
            cancellationToken);
        return given;
    }

    /// <summary>The audit line of a temporary password set by an admin (decision 144).</summary>
    public const string TemporaryPasswordEvent = "security.password.temporarySet";

    /// <summary>
    /// "Add user" for an address with no account (G5a): the account without a password, its cluster when one is given, and
    /// a one-time password shown once to the admin, who gives it to the person (decision 144: no e-mail).
    /// </summary>
    private async Task<IActionResult> AddAndInviteAsync(string email, string displayName, IReadOnlyCollection<string> roles, string back, CancellationToken cancellationToken)
    {
        if (!await _clusterRepository.UpsertUserAsync(email, displayName, roles.ToList(), passwordHash: null, cancellationToken))
        {
            // Made a moment ago in other capitals: the unique index refused a second account (decision 138).
            TempData["ErrorMessage"] = AlreadyHasAnAccount;
            return Redirect(back);
        }

        var clusterId = Text(Request.Form, "clusterId");
        if (!string.IsNullOrWhiteSpace(clusterId))
        {
            await _clusterRepository.UpsertClusterMembershipAsync(email, clusterId, Text(Request.Form, "role", "member"), cancellationToken);
        }

        await AppendAdminAuditAsync(
            "cluster.user.saved",
            "User created.",
            new BsonDocument
            {
                ["email"] = email,
                ["name"] = displayName,
                ["roles"] = new BsonArray(roles.Select(role => (BsonValue)role)),
                ["clusterId"] = clusterId,
                ["passwordChanged"] = false
            },
            "user",
            email,
            cancellationToken);
        var invitation = await InviteAsync(email, Invitations.InvitedEvent, "One-time password made.", cancellationToken);
        TempData["StatusMessage"] = Invitations.Added;
        if (invitation.Password is { } given)
        {
            PasswordShownOnce.Put(TempData, given, Invitations.GiveLine(given));
        }

        return Redirect(back);
    }

    /// <summary>
    /// "Make a new one-time password" on a user's row (G5a, decision 144): a new one-time password, shown once, replaces the
    /// earlier one, before or after it expired. Only for an account whose person hasn't chosen a password yet.
    /// </summary>
    [HttpPost("clusters/send-invitation")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendInvitation(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email").Trim().ToLowerInvariant();
        if (email.Length == 0 || !EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            return Redirect("/admin/clusters?tab=users");
        }

        var back = $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}";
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
            await AppendAdminAuditAsync(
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

    /// <summary>
    /// The accounts with team access in the database; the fallback admin has none, so it never counts (finding S04), and a
    /// demo account never acts as the team, so it doesn't count either (finding R03).
    /// </summary>
    private async Task<int> CountTeamAccountsAsync(CancellationToken cancellationToken) =>
        (await _clusterRepository.ListUsersAsync(cancellationToken))
            .Count(user => !ClusterRepository.IsDemo(user) && AccessControlService.RolesOf(user).Contains(AccessControlService.RoleAdmin, StringComparer.Ordinal));

    [HttpPost("clusters/session-timeout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSessionTimeout(CancellationToken cancellationToken)
    {
        var requestedTimeout = int.TryParse(Text(Request.Form, "sessionTimeoutMinutes"), out var parsedTimeout)
            ? parsedTimeout
            : BatteryPassOptions.DefaultSessionTimeoutMinutes;
        var actor = AccessControlService.CurrentEmail(User);
        var normalizedTimeout = await _applicationSettingsService.SetSessionTimeoutMinutesAsync(
            requestedTimeout,
            actor,
            cancellationToken);

        await AppendAdminAuditAsync(
            "settings.sessionTimeout.updated",
            "Global session timeout updated.",
            new BsonDocument
            {
                ["sessionTimeoutMinutes"] = normalizedTimeout,
                ["updatedBy"] = actor
            },
            "settings",
            "session-timeout",
            cancellationToken);

        TempData["StatusMessage"] = $"Global session timeout updated to {FormatSessionTimeout(normalizedTimeout)}.";
        return Redirect("/admin/clusters?tab=users");
    }

    [HttpPost("clusters/delete-user")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteUserMembership(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email");
        var clusterId = Text(Request.Form, "clusterId");
        if (!EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            TempData["ErrorMessage"] = EmailAddressRule.Words;
            return Redirect("/admin/clusters?tab=users");
        }

        await _clusterRepository.DeleteClusterMembershipAsync(email, clusterId, cancellationToken);
        TempData["StatusMessage"] = await _clusterRepository.MembershipRemovedMessageAsync(email, clusterId, cancellationToken);
        await AppendAdminAuditAsync(
            "cluster.user.membership.deleted",
            "User cluster membership deleted.",
            new BsonDocument
            {
                ["email"] = email,
                ["clusterId"] = clusterId
            },
            "user",
            email,
            cancellationToken);
        return Redirect($"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}");
    }

    /// <summary>
    /// Deletes an account and its cluster memberships (decision 30). Your own account and the last team account stay,
    /// so the team can always sign in.
    /// </summary>
    [HttpPost("clusters/delete-account")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAccount(CancellationToken cancellationToken)
    {
        var email = Text(Request.Form, "email").Trim().ToLowerInvariant();
        var back = $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}";
        if (email.Length == 0 || !EmailAddressRule.IsClean(Request.Form["email"].FirstOrDefault()))
        {
            return Redirect("/admin/clusters?tab=users");
        }

        if (string.Equals(email, AccessControlService.CurrentEmail(User), StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = "You can't delete your own account.";
            return Redirect(back);
        }

        var account = await _clusterRepository.GetUserByEmailAsync(email, cancellationToken);
        if (account is null)
        {
            TempData["ErrorMessage"] = "No account has this email.";
            return Redirect("/admin/clusters?tab=users");
        }

        if (AccessControlService.RolesOf(account).Contains(AccessControlService.RoleAdmin, StringComparer.Ordinal)
            && await CountTeamAccountsAsync(cancellationToken) <= 1)
        {
            TempData["ErrorMessage"] = "This is the last team account, so it stays.";
            return Redirect(back);
        }

        await _clusterRepository.DeleteUserAsync(email, cancellationToken);
        await AppendAdminAuditAsync(
            "account.deleted",
            "User account deleted with its cluster memberships.",
            new BsonDocument { ["email"] = email },
            "account",
            email,
            cancellationToken);
        TempData["StatusMessage"] = $"The account {email} is deleted.";
        return Redirect("/admin/clusters?tab=users");
    }

    [HttpPost("api/tokens/create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateApiToken(CancellationToken cancellationToken)
    {
        var name = Text(Request.Form, "name", "External API token");
        var accessModeText = Text(Request.Form, "accessMode", "read");
        var accessMode = accessModeText.ToLowerInvariant() switch
        {
            "readwritesign" => ExternalTokenAccessMode.Lifecycle,
            "lifecycle" => ExternalTokenAccessMode.Lifecycle,
            "sign" => ExternalTokenAccessMode.Sign,
            "readwrite" => ExternalTokenAccessMode.ReadWrite,
            _ => ExternalTokenAccessMode.Read
        };
        var allowUnassigned = Request.Form["allowUnassigned"].FirstOrDefault()?.Equals("on", StringComparison.OrdinalIgnoreCase) == true;
        var globalAccess = Request.Form["globalAccess"].FirstOrDefault()?.Equals("on", StringComparison.OrdinalIgnoreCase) == true;
        if (globalAccess)
        {
            allowUnassigned = true;
        }
        var clusterIds = Request.Form["clusterIds"]
            .Select(value => value?.Trim() ?? string.Empty)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();

        // A token for clusters reads, or also sends live values; signing is for all batteries (finding W9, decisions 29 and 33).
        if (ClusterTokenRules.HasMoreThanAClusterToken(AccessModeValueOf(accessMode), globalAccess))
        {
            TempData["ErrorMessage"] = ClusterTokenRules.OnlyForAllBatteries;
            return Redirect("/admin/clusters?tab=api-tokens");
        }

        var actor = AccessControlService.CurrentEmail(User);
        var (tokenDocument, tokenValue) = await _externalApiRepository.CreateTokenAsync(
            name,
            accessMode,
            clusterIds,
            allowUnassigned,
            globalAccess,
            string.IsNullOrWhiteSpace(actor) ? "admin" : actor,
            cancellationToken: cancellationToken);

        await AppendAdminAuditAsync(
            "apiToken.created",
            "API token created.",
            new BsonDocument
            {
                ["tokenId"] = BsonHelpers.GetString(tokenDocument, "tokenId"),
                ["name"] = name,
                ["accessMode"] = accessMode.ToString(),
                ["globalAccess"] = globalAccess,
                ["allowUnassigned"] = allowUnassigned,
                ["clusterIds"] = new BsonArray(clusterIds.Select(clusterId => (BsonValue)clusterId))
            },
            "apiToken",
            BsonHelpers.GetString(tokenDocument, "tokenId"),
            cancellationToken);
        TempData["StatusMessage"] = $"API token \"{name}\" created.";
        TempData["GeneratedCredential"] = tokenValue;
        return Redirect("/admin/clusters?tab=api-tokens");
    }

    [HttpPost("api/tokens/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteApiToken(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        var success = await _externalApiRepository.DeleteTokenAsync(tokenId, cancellationToken);
        if (success)
        {
            await AppendAdminAuditAsync(
                "apiToken.deleted",
                "API token deleted.",
                new BsonDocument { ["tokenId"] = tokenId },
                "apiToken",
                tokenId,
                cancellationToken);
        }
        TempData[success ? "StatusMessage" : "ErrorMessage"] = success
            ? $"Token {tokenId} deleted."
            : $"Token {tokenId} was not found.";
        return Redirect("/admin/clusters?tab=api-token-management");
    }

    /// <summary>
    /// Finding W9: the team replaces a cluster token that has more access written on it than a cluster token may have: a new
    /// token for the same clusters with what the old one could really do, and the old one switched off (not deleted).
    /// </summary>
    [HttpPost("api/tokens/replace")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReplaceApiToken(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        var old = await _externalApiRepository.GetTokenByIdAsync(tokenId, cancellationToken);
        var accessMode = old is null ? string.Empty : BsonHelpers.GetString(old, "accessMode");
        if (old is null || !ClusterTokenRules.HasMoreThanAClusterToken(accessMode, old.GetValue("globalAccess", false).ToBoolean()))
        {
            TempData["ErrorMessage"] = old is null ? $"Token {tokenId} was not found." : "This token has no more access than a cluster token may have.";
            return Redirect("/admin/clusters?tab=api-tokens");
        }

        var actor = AccessControlService.CurrentEmail(User);
        var who = string.IsNullOrWhiteSpace(actor) ? "admin" : actor;
        var clusterIds = (old.GetValue("clusterIds", new BsonArray()) as BsonArray ?? new BsonArray()).Select(id => id.ToString() ?? string.Empty).ToList();
        var mode = ClusterTokenRules.ReplacementMode(accessMode);
        var autoClusterId = BsonHelpers.GetString(old, "autoClusterId");
        var (replacement, value) = await _externalApiRepository.CreateTokenAsync(
            ClusterTokenRules.ReplacementName(BsonHelpers.GetString(old, "name")),
            mode,
            clusterIds,
            allowUnassigned: old.GetValue("allowUnassigned", false).ToBoolean(),
            globalAccess: false,
            actor: who,
            autoClusterId: string.IsNullOrWhiteSpace(autoClusterId) ? null : autoClusterId,
            isDemo: ClusterRepository.IsDemo(old),
            cancellationToken: cancellationToken);
        await _externalApiRepository.SetTokenActiveAsync(tokenId, false, who, cancellationToken);
        await AppendAdminAuditAsync(
            "apiToken.replaced",
            "API token with more access than a cluster token replaced.",
            new BsonDocument
            {
                ["tokenId"] = BsonHelpers.GetString(old, "tokenId"),
                ["newTokenId"] = BsonHelpers.GetString(replacement, "tokenId"),
                ["oldAccessMode"] = accessMode,
                ["newAccessMode"] = mode.ToString(),
            },
            "apiToken",
            BsonHelpers.GetString(old, "tokenId"),
            cancellationToken);
        TempData["StatusMessage"] = $"Replaced. The old token is switched off; the new one is shown once.";
        TempData["GeneratedCredential"] = value;
        return Redirect($"/admin/clusters?tab=api-tokens&openToken={Uri.EscapeDataString(BsonHelpers.GetString(replacement, "tokenId"))}"); // the new row comes back open (finding U10)
    }

    private static string AccessModeValueOf(ExternalTokenAccessMode mode) => mode switch
    {
        ExternalTokenAccessMode.Lifecycle => "readWriteSign",
        ExternalTokenAccessMode.Sign => "sign",
        ExternalTokenAccessMode.ReadWrite => "readWrite",
        _ => "read",
    };

    [HttpPost("api/tokens/cleanup-generated")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CleanupGeneratedApiTokens(CancellationToken cancellationToken)
    {
        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var clusterNamesById = clusters
            .Select(cluster => new
            {
                ClusterId = BsonHelpers.GetString(cluster, "clusterId"),
                Name = BsonHelpers.GetString(cluster, "name")
            })
            .Where(cluster => !string.IsNullOrWhiteSpace(cluster.ClusterId))
            .ToDictionary(cluster => cluster.ClusterId, cluster => cluster.Name, StringComparer.OrdinalIgnoreCase);
        var tokens = await _externalApiRepository.ListTokensAsync(cancellationToken);
        var duplicateTokenIds = GeneratedClusterDuplicateTokenIds(tokens, clusterNamesById);
        var deletedCount = await _externalApiRepository.DeleteTokensAsync(duplicateTokenIds, cancellationToken);
        if (deletedCount > 0)
        {
            await AppendAdminAuditAsync(
                "apiToken.deleted",
                "Generated API token duplicates cleaned up.",
                new BsonDocument
                {
                    ["deletedCount"] = deletedCount,
                    ["tokenIds"] = new BsonArray(duplicateTokenIds.Select(tokenId => (BsonValue)tokenId))
                },
                "apiToken",
                "generated-duplicates",
                cancellationToken);
        }
        TempData[deletedCount > 0 ? "StatusMessage" : "ErrorMessage"] = deletedCount > 0
            ? $"Cleaned up {deletedCount} unused generated token{(deletedCount == 1 ? string.Empty : "s")}."
            : "No unused generated token duplicates were found.";
        return Redirect("/admin/clusters?tab=api-token-management");
    }

    [HttpPost("api/tokens/set-active")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetApiTokenActive(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        var isActive = Request.Form["isActive"].FirstOrDefault()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
        var actor = AccessControlService.CurrentEmail(User);
        var success = await _externalApiRepository.SetTokenActiveAsync(tokenId, isActive, string.IsNullOrWhiteSpace(actor) ? "admin" : actor, cancellationToken);
        if (success)
        {
            await AppendAdminAuditAsync(
                "apiToken.updated",
                "API token active state changed.",
                new BsonDocument
                {
                    ["tokenId"] = tokenId,
                    ["isActive"] = isActive
                },
                "apiToken",
                tokenId,
                cancellationToken);
        }
        TempData[success ? "StatusMessage" : "ErrorMessage"] = success
            ? $"Token {tokenId} updated."
            : $"Token {tokenId} was not found.";
        return Redirect($"/admin/clusters?tab=api-tokens&openToken={Uri.EscapeDataString(tokenId)}"); // the row comes back open (finding U10)
    }

    [HttpPost("api/tokens/regenerate")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateApiToken(CancellationToken cancellationToken)
    {
        var tokenId = Text(Request.Form, "tokenId");
        var actor = AccessControlService.CurrentEmail(User);
        var newToken = await _externalApiRepository.RegenerateTokenAsync(tokenId, string.IsNullOrWhiteSpace(actor) ? "admin" : actor, cancellationToken);
        if (string.IsNullOrWhiteSpace(newToken))
        {
            TempData["ErrorMessage"] = $"Token {tokenId} was not found.";
        }
        else
        {
            TempData["StatusMessage"] = $"Token {tokenId} regenerated.";
            TempData["GeneratedCredential"] = newToken;
            await AppendAdminAuditAsync(
                "apiToken.regenerated",
                "API token regenerated.",
                new BsonDocument { ["tokenId"] = tokenId },
                "apiToken",
                tokenId,
                cancellationToken);
        }

        return Redirect(string.IsNullOrWhiteSpace(newToken)
            ? "/admin/clusters?tab=api-tokens"
            : $"/admin/clusters?tab=api-tokens&openToken={Uri.EscapeDataString(tokenId)}"); // the row comes back open (finding U10)
    }

    [HttpPost("api/tokens/generate-per-cluster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateClusterTokens(CancellationToken cancellationToken)
    {
        var clusters = await _clusterRepository.ListClustersAsync(cancellationToken);
        var existingTokens = await _externalApiRepository.ListTokensAsync(cancellationToken);
        var actor = AccessControlService.CurrentEmail(User);
        var actorValue = string.IsNullOrWhiteSpace(actor) ? "admin" : actor;
        var generatedCount = 0;
        var skippedCount = 0;

        foreach (var cluster in clusters)
        {
            var clusterId = BsonHelpers.GetString(cluster, "clusterId");
            var clusterName = BsonHelpers.GetString(cluster, "name");
            if (string.IsNullOrWhiteSpace(clusterId))
            {
                continue;
            }

            if (ExistingGeneratedClusterTokenExists(existingTokens, clusterId, clusterName, "read"))
            {
                skippedCount++;
            }
            else
            {
                await _externalApiRepository.CreateTokenAsync(
                    $"{clusterName} - read",
                    ExternalTokenAccessMode.Read,
                    [clusterId],
                    allowUnassigned: false,
                    globalAccess: false,
                    actor: actorValue,
                    autoClusterId: clusterId,
                    cancellationToken: cancellationToken);
                generatedCount++;
            }

            if (ExistingGeneratedClusterTokenExists(existingTokens, clusterId, clusterName, "readWrite"))
            {
                skippedCount++;
            }
            else
            {
                await _externalApiRepository.CreateTokenAsync(
                    $"{clusterName} - readwrite",
                    ExternalTokenAccessMode.ReadWrite,
                    [clusterId],
                    allowUnassigned: false,
                    globalAccess: false,
                    actor: actorValue,
                    autoClusterId: clusterId,
                    cancellationToken: cancellationToken);
                generatedCount++;
            }

            // No "read, write and sign" token for a cluster any more (finding W9, decisions 29 and 33); older ones stay as they are.
        }

        TempData["StatusMessage"] = generatedCount == 0
            ? $"Per-cluster tokens already exist. Skipped {skippedCount} existing token{(skippedCount == 1 ? string.Empty : "s")}."
            : $"Generated {generatedCount} cluster token{(generatedCount == 1 ? string.Empty : "s")} and skipped {skippedCount} existing token{(skippedCount == 1 ? string.Empty : "s")}.";
        await AppendAdminAuditAsync(
            "apiToken.created",
            "Per-cluster API token generation finished.",
            new BsonDocument
            {
                ["generatedCount"] = generatedCount,
                ["skippedCount"] = skippedCount
            },
            "apiToken",
            "per-cluster-generation",
            cancellationToken);
        return Redirect("/admin/clusters?tab=api-token-management");
    }

    private static string NormalizeTab(string? value)
    {
        return value?.ToLowerInvariant() switch
        {
            "batteries" => "batteries",
            "battery" => "battery",
            "passports" => "batteries",
            "clusters" => "clusters",
            "users" => "users",
            "api-token-management" or "api-tokens" => "api-token-management",
            _ => "batteries"
        };
    }

    private sealed record GeneratedClusterTokenCandidate(
        string TokenId,
        string ClusterId,
        string AccessMode,
        bool HasUsage,
        bool HasAutoClusterId,
        string UpdatedAt);

    private static string ClusterTokenScopeLabel(string clusterId, IReadOnlyDictionary<string, string> clusterNamesById)
    {
        return clusterNamesById.TryGetValue(clusterId, out var clusterName) && !string.IsNullOrWhiteSpace(clusterName)
            ? clusterName
            : clusterId;
    }

    private static bool ExistingGeneratedClusterTokenExists(
        IReadOnlyList<BsonDocument> existingTokens,
        string clusterId,
        string clusterName,
        string accessMode)
    {
        return existingTokens.Any(token => IsExistingGeneratedClusterToken(token, clusterId, clusterName, accessMode));
    }

    private static bool IsExistingGeneratedClusterToken(
        BsonDocument token,
        string clusterId,
        string clusterName,
        string accessMode)
    {
        if (!token.GetValue("isActive", false).ToBoolean())
        {
            return false;
        }

        var tokenAccessMode = BsonHelpers.GetString(token, "accessMode");
        if (!tokenAccessMode.Equals(accessMode, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tokenClusterIds = token.GetValue("clusterIds", new BsonArray()) as BsonArray ?? new BsonArray();
        var clusterIds = tokenClusterIds
            .Select(entry => entry.ToString() ?? string.Empty)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        if (clusterIds.Count != 1 || !clusterIds[0].Equals(clusterId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var autoClusterId = BsonHelpers.GetString(token, "autoClusterId");
        var tokenName = BsonHelpers.GetString(token, "name");
        return autoClusterId.Equals(clusterId, StringComparison.OrdinalIgnoreCase)
            || GeneratedClusterTokenNameMatches(tokenName, clusterName, accessMode);
    }

    private static IReadOnlyList<string> GeneratedClusterDuplicateTokenIds(
        IReadOnlyList<BsonDocument> tokens,
        IReadOnlyDictionary<string, string> clusterNamesById)
    {
        var candidates = tokens
            .Select(token => ToGeneratedClusterTokenCandidate(token, clusterNamesById))
            .Where(candidate => candidate != null)
            .Select(candidate => candidate!)
            .ToList();

        return candidates
            .GroupBy(candidate => $"{candidate.ClusterId}\u001f{candidate.AccessMode}", StringComparer.OrdinalIgnoreCase)
            .SelectMany(group =>
            {
                var ordered = group
                    .OrderByDescending(candidate => candidate.HasUsage)
                    .ThenByDescending(candidate => candidate.HasAutoClusterId)
                    .ThenByDescending(candidate => candidate.UpdatedAt, StringComparer.Ordinal)
                    .ToList();
                return ordered
                    .Skip(1)
                    .Where(candidate => !candidate.HasUsage)
                    .Select(candidate => candidate.TokenId);
            })
            .ToList();
    }

    private static GeneratedClusterTokenCandidate? ToGeneratedClusterTokenCandidate(
        BsonDocument token,
        IReadOnlyDictionary<string, string> clusterNamesById)
    {
        if (token.GetValue("isSample", false).ToBoolean()
            || token.GetValue("globalAccess", false).ToBoolean()
            || token.GetValue("allowUnassigned", false).ToBoolean())
        {
            return null;
        }

        var accessMode = BsonHelpers.GetString(token, "accessMode");
        if (!accessMode.Equals("read", StringComparison.OrdinalIgnoreCase)
            && !accessMode.Equals("readWrite", StringComparison.OrdinalIgnoreCase)
            && !accessMode.Equals("readWriteSign", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var tokenClusterIds = token.GetValue("clusterIds", new BsonArray()) as BsonArray ?? new BsonArray();
        var clusterIds = tokenClusterIds
            .Select(entry => entry.ToString() ?? string.Empty)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        if (clusterIds.Count != 1)
        {
            return null;
        }

        var clusterId = clusterIds[0];
        var autoClusterId = BsonHelpers.GetString(token, "autoClusterId");
        var clusterName = ClusterTokenScopeLabel(clusterId, clusterNamesById);
        var tokenName = BsonHelpers.GetString(token, "name");
        if (!autoClusterId.Equals(clusterId, StringComparison.OrdinalIgnoreCase)
            && !GeneratedClusterTokenNameMatches(tokenName, clusterName, accessMode))
        {
            return null;
        }

        var tokenId = BsonHelpers.GetString(token, "tokenId");
        if (string.IsNullOrWhiteSpace(tokenId))
        {
            return null;
        }

        return new GeneratedClusterTokenCandidate(
            tokenId,
            clusterId,
            accessMode,
            HasUsage: !string.IsNullOrWhiteSpace(BsonHelpers.GetString(token, "lastUsedAt")),
            HasAutoClusterId: autoClusterId.Equals(clusterId, StringComparison.OrdinalIgnoreCase),
            UpdatedAt: BsonHelpers.GetString(token, "updatedAt"));
    }

    private static bool GeneratedClusterTokenNameMatches(string tokenName, string clusterName, string accessMode)
    {
        var expectedSuffix = accessMode.Equals("readWriteSign", StringComparison.OrdinalIgnoreCase)
            ? "readwritesign"
            : accessMode.Equals("readWrite", StringComparison.OrdinalIgnoreCase)
                ? "readwrite"
                : "read";
        return tokenName.Equals($"{clusterName} - {expectedSuffix}", StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeCredentialTab(string? value)
    {
        return value?.ToLowerInvariant() switch
        {
            _ => "api-tokens"
        };
    }

    private static string NormalizeSystemRole(string role)
    {
        return role.Trim() switch
        {
            AccessControlService.RoleAdmin => AccessControlService.RoleAdmin,
            AccessControlService.RoleTeamViewer => AccessControlService.RoleTeamViewer, // decision 149
            AccessControlService.RoleTeamMember => AccessControlService.RoleTeamMember, // decision 149a
            AccessControlService.RoleNotifiedBody => AccessControlService.RoleNotifiedBody,
            AccessControlService.RoleMarketSurveillanceAuthority => AccessControlService.RoleMarketSurveillanceAuthority,
            AccessControlService.RoleCommission => AccessControlService.RoleCommission,
            AccessControlService.RoleLiRepair => AccessControlService.RoleLiRepair,
            AccessControlService.RoleLiRecycling => AccessControlService.RoleLiRecycling,
            AccessControlService.RoleLiTreatment => AccessControlService.RoleLiTreatment,
            _ => AccessControlService.RoleNormalUser
        };
    }

    private string CurrentActor()
    {
        var actor = AccessControlService.CurrentEmail(User);
        return string.IsNullOrWhiteSpace(actor) ? "admin" : actor;
    }

    /// <summary>
    /// Removes the demo data and makes it again (decision 32); the new tokens are shown once. It takes no cancellation
    /// token: closing the tab must not stop it halfway (redesign R1).
    /// </summary>
    [HttpPost("demo-data/reset")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ResetDemoData() =>
        DemoDataAsync("Demo data reset", () => _demoData.ResetAsync(CurrentActor(), CancellationToken.None));

    /// <summary>Removes the demo data and keeps the real data (decision 32); like the reset, it always finishes.</summary>
    [HttpPost("demo-data/clear")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ClearDemoData() =>
        DemoDataAsync("Demo data cleared", () => _demoData.ClearAsync(CurrentActor(), CancellationToken.None));

    private async Task<IActionResult> DemoDataAsync(string heading, Func<Task<DemoResult>> run)
    {
        try
        {
            var result = await run();
            var message = string.Join(" ", result.Notes);
            if (result.Done.Count > 0)
            {
                TempData["StatusMessage"] = $"{heading}: {string.Join("; ", result.Done.Select(line => line.TrimEnd('.')))}. {message}".TrimEnd();
            }
            else
            {
                TempData["ErrorMessage"] = message;
            }

            if (result.Tokens.Count > 0)
            {
                TempData["GeneratedCredentials"] = JsonSerializer.Serialize(result.Tokens);
            }
        }
        catch (InvalidOperationException exception)
        {
            TempData["ErrorMessage"] = $"The demo data couldn't be made: {exception.Message}";
        }

        return Redirect("/admin/clusters?tab=clusters");
    }

    private Task AppendAdminAuditAsync(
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
            "admin",
            "admin-ui",
            message,
            metadata,
            entityType,
            entityId,
            cancellationToken: cancellationToken);
    }

    private static string Text(IFormCollection form, string key, string? fallback = "")
    {
        var value = form[key].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback ?? string.Empty : value;
    }

    private static string FormatSessionTimeout(int minutes)
    {
        return minutes % 60 == 0
            ? $"{minutes / 60} {(minutes == 60 ? "hour" : "hours")}"
            : $"{minutes} minutes";
    }

}

/// <summary>The battery whose history the audit log shows: its serial number and its page (redesign R6).</summary>
public sealed record AuditBattery(string SerialNumber, string Href, IReadOnlyList<AuditBatteryLink>? OtherPassports = null);

/// <summary>Another passport of the same battery, and its history (redesign R6).</summary>
public sealed record AuditBatteryLink(string Label, string Href);
