// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace BatteryPassWeb.Services;

/// <summary>
/// Who passes the team's pages (decision 149). The team passes everything; "Team (view only)" passes only a read (GET or
/// HEAD) of the team's pages, and nothing at all on an address marked <see cref="TeamChanges"/>. A view-only member who is
/// also a cluster admin opens none of the cluster admins' pages, which are for changing a customer's things. A "Team member"
/// (decision 149a) reads the team's pages the same way, and opens the cluster admins' pages as a cluster admin of every customer.
/// </summary>
public static class TeamPolicies
{
    // Battery Pass, decision 149 - written by Kassem Al-Harakeh.
    /// <summary>The team's pages: the team, and "Team (view only)" for a read.</summary>
    public const string AdminOnly = "AdminOnly";

    /// <summary>The cluster admins' pages, which the team also opens.</summary>
    public const string ClusterAdminOrAdmin = "ClusterAdminOrAdmin";

    /// <summary>A team page that only makes or changes something, or shows a secret (the API tokens): the team alone, even for a read.</summary>
    public const string TeamChanges = "TeamChanges";

    /// <summary>The app's policies, the same in the app and in the tests that run its pages.</summary>
    public static void Add(AuthorizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddPolicy(AdminOnly, policy => policy.RequireAssertion(context => MayOpenTeamPage(context.User, context.Resource)));
        options.AddPolicy(ClusterAdminOrAdmin, policy => policy.RequireAssertion(context =>
            AccessControlService.IsAdmin(context.User)
            || AccessControlService.IsTeamMember(context.User) // a customer admin of every customer (decision 149a)
            || (context.User.IsInRole(AccessControlService.RoleClusterAdmin) && !AccessControlService.IsTeamViewer(context.User))));
        options.AddPolicy(TeamChanges, policy => policy.RequireRole(AccessControlService.RoleAdmin));
    }

    /// <summary>Whether the person may open a team page with this request: the team always, "Team (view only)" only to read.</summary>
    public static bool MayOpenTeamPage(ClaimsPrincipal user, object? resource) =>
        AccessControlService.IsAdmin(user) || (AccessControlService.ReadsTeamPagesOnly(user) && IsRead(resource));

    /// <summary>
    /// A request that only reads: GET or HEAD. Anything else, and a check made without the request at hand, counts as a
    /// change, so a view-only member is refused when in doubt.
    /// </summary>
    public static bool IsRead(object? resource)
    {
        var http = resource as HttpContext ?? (resource as Microsoft.AspNetCore.Mvc.Filters.AuthorizationFilterContext)?.HttpContext;
        return http is not null && (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method));
    }
}
