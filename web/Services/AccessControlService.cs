// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Claims;
using BatteryPassWeb.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;

namespace BatteryPassWeb.Services;

public sealed class AccessControlService
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    private const string RoleTableEdition = "acl-2026.12-kh";
    public const string RoleAdmin = "admin";
    public const string RoleClusterAdmin = "clusterAdmin";
    public const string RoleNormalUser = "member";
    public const string RoleNotifiedBody = "notifiedBody";
    public const string RoleMarketSurveillanceAuthority = "marketSurveillanceAuthority";
    public const string RoleCommission = "commission";
    public const string RoleLiRepair = "liRepair";
    public const string RoleLiRecycling = "liRecycling";
    public const string RoleLiTreatment = "liTreatment";

    /// <summary>
    /// "Team (view only)" (decision 149): sees everything the team sees, changes nothing. Not the old "viewer" value, which
    /// reads as a plain customer user.
    /// </summary>
    public const string RoleTeamViewer = "teamViewer";

    /// <summary>The role's name on the pages (decision 149).</summary>
    public const string TeamViewerLabel = "Team (view only)";

    /// <summary>
    /// "Team member" (decision 149a): the team's pages to read, like "Team (view only)", and a customer admin of every
    /// customer on the customer admins' pages. Never the team admin: it gives no role and changes no team account.
    /// </summary>
    public const string RoleTeamMember = "teamMember";

    /// <summary>The role's name on the pages (decision 149a).</summary>
    public const string TeamMemberLabel = "Team member";

    /// <summary>The team admin's name on the pages (decision 149a); the stored value stays "admin".</summary>
    public const string TeamAdminLabel = "Team admin";

    /// <summary>The three team roles (decision 149a): only the team admin gives them, and a cluster admin changes no account that has one.</summary>
    public static bool IsTeamRole(string? role) =>
        role is not null
        && (role.Trim().Equals(RoleAdmin, StringComparison.OrdinalIgnoreCase)
            || role.Trim().Equals(RoleTeamMember, StringComparison.OrdinalIgnoreCase)
            || role.Trim().Equals(RoleTeamViewer, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The three legitimate-interest roles of decision 6 (design 5.2), in place of the single "legitimateInterest" role,
    /// which no longer gives anything beyond public data.
    /// </summary>
    public static IReadOnlyList<string> LegitimateInterestRoles { get; } = [RoleLiRepair, RoleLiRecycling, RoleLiTreatment];

    /// <summary>The one answer a cluster admin gets for any account they can't change (finding R19): it says nothing about the account.</summary>
    public const string CantChangeThisAccount = "You can't change this person's account here. Ask the Scania team.";
    public const string AddressKeptForTheTeam = "Only the team can use this address.";
    public const string NewPasswordForAppWideRole = "Access across the app comes with a new temporary password: someone else may know the old one, so it no longer works.";
    public const string NotYourOwnAccount = "You can't change your own account here. Use \"Your account\" in the menu under your name.";

    private readonly ClusterRepository _clusterRepository;
    private readonly string _fallbackAdminEmail;

    public AccessControlService(ClusterRepository clusterRepository, IOptions<BatteryPassOptions>? options = null)
    {
        _clusterRepository = clusterRepository;
        _fallbackAdminEmail = options?.Value.DemoAdminEmail?.Trim() ?? string.Empty;
    }

    /// <summary>Whether the address is the fallback admin's (DemoAdminEmail), whatever its capitals and outer spaces.</summary>
    public bool IsFallbackAdminAddress(string? email) =>
        _fallbackAdminEmail.Length > 0 && string.Equals(email?.Trim(), _fallbackAdminEmail, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A role that gives something across the app: the team, the authorities and the legitimate-interest roles. A plain
    /// member (and the old "viewer") has none; "clusterAdmin" is a cluster's role, not one across the app.
    /// </summary>
    public static bool IsAppWideRole(string? role) =>
        !string.IsNullOrWhiteSpace(role)
        && !role.Trim().Equals(RoleNormalUser, StringComparison.OrdinalIgnoreCase)
        && !role.Trim().Equals("viewer", StringComparison.OrdinalIgnoreCase)
        && !role.Trim().Equals(RoleClusterAdmin, StringComparison.OrdinalIgnoreCase);

    public static bool HasAppWideRole(IEnumerable<string> roles) => roles.Any(IsAppWideRole);

    /// <summary>
    /// Finding R19's rule: a cluster admin may change the name or set the password of an account only when a cluster admin
    /// of one of their clusters made it (<paramref name="createdInCluster"/>, the account's mark; none for the team's
    /// accounts and older ones), it has no role across the app, and every cluster it is tied to (at least one) is theirs: the
    /// clusters it belongs to, and those that ever gave it guest access (R13, review B1; <paramref name="guestOfClusterIds"/>).
    /// </summary>
    public static bool ClusterAdminMayChangeNameAndPassword(
        IEnumerable<string> accountRoles,
        IReadOnlyCollection<string> accountClusterIds,
        IReadOnlySet<string> administeredClusterIds,
        string? createdInCluster,
        IReadOnlyCollection<string>? guestOfClusterIds = null)
    {
        var ties = accountClusterIds.Concat(guestOfClusterIds ?? []).ToList();
        return !string.IsNullOrWhiteSpace(createdInCluster)
            && administeredClusterIds.Contains(createdInCluster)
            && !HasAppWideRole(accountRoles)
            && ties.Count > 0
            && ties.All(administeredClusterIds.Contains);
    }

    public static IReadOnlyList<string> RolesOf(BsonDocument? user) =>
        user?.GetValue("roles", new BsonArray()) is BsonArray roles
            ? roles.Where(role => role.IsString).Select(role => role.AsString).ToList()
            : [];

    /// <summary>
    /// What <paramref name="actor"/> may do to the account with this address (finding R19). Every path that changes an
    /// account from the cluster admins' pages asks this first: "Add user", the row's name, password and clusters, removing.
    /// </summary>
    public async Task<AccountRights> RightsOverAccountAsync(ClaimsPrincipal actor, string email, CancellationToken cancellationToken = default)
    {
        var account = await _clusterRepository.GetUserByEmailAsync(email, cancellationToken);
        if (IsAdmin(actor))
        {
            return new AccountRights(account is not null, null, true);
        }

        if (IsFallbackAdminAddress(email))
        {
            return new AccountRights(account is not null, CantChangeThisAccount, false);
        }

        if (string.Equals(email.Trim(), CurrentEmail(actor).Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return new AccountRights(account is not null, NotYourOwnAccount, false);
        }

        var administered = (await GetAdministeredClusterIdsForUserAsync(actor, cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var clusters = (await _clusterRepository.GetClusterMembershipsForUserAsync(email, cancellationToken))
            .Select(membership => BsonHelpers.GetString(membership, "clusterId"))
            .ToList();
        if (account is null)
        {
            // A new account would inherit memberships the address already has: only in the admin's own clusters.
            return clusters.All(administered.Contains)
                ? new AccountRights(false, null, false)
                : new AccountRights(false, CantChangeThisAccount, false);
        }

        var roles = RolesOf(account);
        if (roles.Any(IsTeamRole)) // decision 149a: no team account, whoever asks short of the team admin
        {
            return new AccountRights(true, CantChangeThisAccount, false);
        }

        // A demo account changes only demo accounts: it doesn't pull real people into the demo (finding R03).
        if (!ClusterRepository.IsDemo(account) && await IsDemoAccountAsync(actor, cancellationToken))
        {
            return new AccountRights(true, CantChangeThisAccount, false);
        }

        return new AccountRights(true, null, ClusterAdminMayChangeNameAndPassword(
            roles, clusters, administered, BsonHelpers.GetString(account, ClusterRepository.CreatedInClusterField), ClusterRepository.GuestOf(account)));
    }

    /// <summary>The team: the one role that changes what the team's pages show. A "Team (view only)" member is not one.</summary>
    public static bool IsAdmin(ClaimsPrincipal user) => user.IsInRole(RoleAdmin);

    /// <summary>A "Team (view only)" member (decision 149): the team's pages to read, nothing to change. The team role wins.</summary>
    public static bool IsTeamViewer(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true && user.IsInRole(RoleTeamViewer) && !user.IsInRole(RoleAdmin);

    /// <summary>
    /// A "Team member" (decision 149a): the team's pages to read, and a customer admin of every customer. The team admin's
    /// role wins; "Team (view only)" wins too, the stricter one.
    /// </summary>
    public static bool IsTeamMember(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true && user.IsInRole(RoleTeamMember) && !user.IsInRole(RoleAdmin) && !user.IsInRole(RoleTeamViewer);

    /// <summary>Whoever reads the team's pages and changes nothing there: "Team (view only)" and "Team member" (decisions 149, 149a).</summary>
    public static bool ReadsTeamPagesOnly(ClaimsPrincipal? user) => IsTeamViewer(user) || IsTeamMember(user);

    /// <summary>Whoever sees the team's pages: the team admin, and "Team (view only)" and "Team member" to read them (decisions 149, 149a).</summary>
    public static bool SeesTeamPages(ClaimsPrincipal? user) =>
        user is not null && (IsAdmin(user) || ReadsTeamPagesOnly(user));

    /// <summary>
    /// A customer admin (decision 124): a cluster admin with no role across the app. Their one battery list is Admin →
    /// Batteries; they have no Registry. A cluster admin who also has a role across the app keeps the Registry.
    /// </summary>
    public static bool IsCustomerAdmin(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true
            && user.IsInRole(RoleClusterAdmin)
            && !HasAppWideRole(user.FindAll(ClaimTypes.Role).Select(claim => claim.Value));
    }

    /// <summary>A customer admin's one battery list (decision 124).</summary>
    public const string CustomerAdminBatteries = "/cluster-admin/batteries";

    /// <summary>The battery list a signed-in reader goes back to: Admin → Batteries for a customer admin, the Registry for everyone else (decision 124).</summary>
    public static string BatteryListFor(ClaimsPrincipal user) => IsCustomerAdmin(user) ? CustomerAdminBatteries : "/registry";

    public static bool HasLegitimateInterestRole(ClaimsPrincipal user) => LegitimateInterestRoles.Any(user.IsInRole);

    public static string DisplayRoleLabel(ClaimsPrincipal user)
    {
        if (user.IsInRole(RoleAdmin)) return TeamAdminLabel;
        if (user.IsInRole(RoleTeamViewer)) return TeamViewerLabel;
        if (user.IsInRole(RoleTeamMember)) return TeamMemberLabel;
        if (user.IsInRole(RoleClusterAdmin)) return "Customer admin"; // "customer" on the pages customers see (decision 55)
        if (user.IsInRole(RoleCommission)) return "Commission";
        if (user.IsInRole(RoleMarketSurveillanceAuthority)) return "Market Surveillance Authorities";
        if (user.IsInRole(RoleNotifiedBody)) return "Notified Body";
        if (user.IsInRole(RoleLiRepair)) return "Legitimate interest: repair, repurposing, remanufacturing";
        if (user.IsInRole(RoleLiRecycling)) return "Legitimate interest: recycling and training";
        if (user.IsInRole(RoleLiTreatment)) return "Legitimate interest: authorised or WEEE treatment";
        if (user.IsInRole(RoleNormalUser)) return "Customer user"; // decision 55
        return "Customer user";
    }

    public static string DisplayRoleLabel(string role)
    {
        return role switch
        {
            RoleAdmin => TeamAdminLabel,
            RoleTeamViewer => TeamViewerLabel,
            RoleTeamMember => TeamMemberLabel,
            RoleClusterAdmin => "Customer admin",
            RoleCommission => "Commission",
            RoleMarketSurveillanceAuthority => "Market Surveillance Authorities",
            RoleNotifiedBody => "Notified Body",
            RoleLiRepair => "Legitimate interest: repair, repurposing, remanufacturing",
            RoleLiRecycling => "Legitimate interest: recycling and training",
            RoleLiTreatment => "Legitimate interest: authorised or WEEE treatment",
            RoleNormalUser => "Customer user",
            _ => "Customer user"
        };
    }

    public static string CurrentEmail(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.Email)
        ?? user.Identity?.Name
        ?? string.Empty;

    public async Task<IReadOnlyList<string>> GetAdministeredClusterIdsForUserAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (IsAdmin(user))
        {
            return [];
        }

        var email = CurrentEmail(user).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email))
        {
            return [];
        }

        // "Team member" (decision 149a): a cluster admin of every customer, with a cluster admin's powers and no more.
        if (IsTeamMember(user))
        {
            return (await _clusterRepository.ListClustersAsync(cancellationToken))
                .Select(cluster => BsonHelpers.GetString(cluster, "clusterId"))
                .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var memberships = await _clusterRepository.GetClusterMembershipsForUserAsync(email, cancellationToken);
        var administered = memberships
            .Where(membership => BsonHelpers.GetString(membership, "role").Equals(RoleClusterAdmin, StringComparison.OrdinalIgnoreCase))
            .Select(membership => BsonHelpers.GetString(membership, "clusterId"))
            .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (administered.Count == 0 || !ClusterRepository.IsDemo(await _clusterRepository.GetUserByEmailAsync(CurrentEmail(user), cancellationToken)))
        {
            return administered;
        }

        // A demo account's forms reach only the demo clusters, whatever else it was made admin of (finding R03).
        var demoClusters = await _clusterRepository.DemoClusterIdsAsync(cancellationToken);
        return administered.Where(demoClusters.Contains).ToList();
    }

    /// <summary>Whether the signed-in person's account is one the demo data made, or a demo cluster admin made (finding R03).</summary>
    public async Task<bool> IsDemoAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
        user.Identity?.IsAuthenticated == true
        && ClusterRepository.IsDemo(await _clusterRepository.GetUserByEmailAsync(CurrentEmail(user), cancellationToken));

    public async Task<bool> CanAdministerClusterAsync(ClaimsPrincipal user, string clusterId, CancellationToken cancellationToken = default)
    {
        if (IsAdmin(user))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(clusterId))
        {
            return false;
        }

        var managedClusterIds = await GetAdministeredClusterIdsForUserAsync(user, cancellationToken);
        return managedClusterIds.Contains(clusterId, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>
/// What someone may do to one account: <see cref="Refusal"/> says why they may change nothing; otherwise they may create it
/// (when it doesn't exist) or add and remove their own clusters' memberships, and change its name and password only when
/// <see cref="MayChangeNameAndPassword"/>.
/// </summary>
public sealed record AccountRights(bool Exists, string? Refusal, bool MayChangeNameAndPassword);
