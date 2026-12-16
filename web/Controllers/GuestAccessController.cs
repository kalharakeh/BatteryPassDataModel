// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// Guest access (R13, decision 77), from the users page: a customer's admin gives an outside person (a workshop, a
/// consultant: "a third party acting on the purchaser's behalf") access to named batteries of their customer until an end
/// date; the team does the same for any customer. A new address gets an account and G5's invitation; an existing account
/// gets the grant only, its name and password as they are (P1, R19).
/// </summary>
[Authorize(Policy = "ClusterAdminOrAdmin")]
[Route("cluster-admin/guests")]
public sealed class GuestAccessController(
    GuestGrants grants,
    DppReaders readers,
    DemoBoundary demo,
    DppStore store,
    ClusterRepository clusters,
    AccessControlService access,
    AuthService? auth = null,
    ApplicationAuditService? audit = null) : Controller
{
    // Original work of Kassem Al-Harakeh.
    public const string GrantedNew = "Guest access given.";
    public const string GrantedExisting = "Guest access given. This person already has an account, so their name and password stay as they are.";
    public const string NoEndDate = "Choose the last day of access.";
    public static readonly string TooManyBatteries = $"Choose at most {GuestAccess.MaxBatteries} batteries for one guest.";

    public const string NoBatteries = "Choose at least one battery.";
    public const string NotTheCustomersBattery = "Choose batteries of the chosen customer.";
    public const string AlreadyAGuest = "This person already has guest access to this customer. Change it in the Guests list.";
    public const string AlreadyAUser = "This person is already a user of this customer.";
    public const string Changed = "Guest access changed.";
    public const string Ended = "Guest access ended. They no longer see these batteries.";
    public const string NotOpen = "This guest access has already ended.";

    private const string CustomerBack = "/cluster-admin/users#guests";

    /// <summary>The form field that sends the team back to its own Users tab (decision 145); one fixed value, no address.</summary>
    public const string ReturnToField = "returnTo";

    public const string ReturnToTeam = "team";

    public const string TeamBack = "/admin/clusters?tab=users#guests";

    /// <summary>Where an action sends the browser: the team's Users tab for the team's forms, else the customer admin's page.</summary>
    private string Back =>
        AccessControlService.IsAdmin(User) && Request.HasFormContentType && Request.Form[ReturnToField] == ReturnToTeam ? TeamBack : CustomerBack;

    /// <summary>"Give guest access": a name, an e-mail address, a customer, its batteries and the last day.</summary>
    [HttpPost("grant")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Grant(CancellationToken cancellationToken)
    {
        if (await readers.EditorForAsync(User, cancellationToken) is not { } sender)
        {
            return NotFound();
        }

        var typedEmail = Request.Form["email"].FirstOrDefault();
        var email = ClusterRepository.NormalizeEmail(typedEmail);
        var cluster = Text("clusterId");
        if (email.Length == 0 || cluster.Length == 0)
        {
            return Redirect(Back);
        }

        cluster = ClusterRepository.NormalizeClusterId(cluster);
        if (!Manages(sender, cluster))
        {
            return NotFound();
        }

        if (!EmailAddressRule.IsClean(typedEmail))
        {
            return Refuse(EmailAddressRule.Words);
        }

        if (access.IsFallbackAdminAddress(email))
        {
            return Refuse(AccessControlService.CantChangeThisAccount);
        }

        if (!await clusters.ClusterExistsAsync(cluster, cancellationToken))
        {
            return Refuse(ClusterAdminController.NoSuchCustomer);
        }

        // A demo account gives access only inside the demo (finding R03).
        if (sender.DemoOnly && !await demo.ClusterIsDemoOrNoneAsync(cluster, cancellationToken))
        {
            return Refuse(DemoScope.RealBattery);
        }

        if (GuestAccess.ParseDate(Text("endDate")) is not { } endDate)
        {
            return Refuse(NoEndDate);
        }

        if (GuestAccess.EndDateProblem(endDate, grants.Now) is { } dateProblem)
        {
            return Refuse(dateProblem);
        }

        var (packs, packProblem) = await BatteriesAsync(sender, cluster, cancellationToken);
        if (packProblem is not null)
        {
            return Refuse(packProblem);
        }

        var account = await clusters.GetUserByEmailAsync(email, cancellationToken);
        if (account is not null && await IsMemberAsync(email, cluster, cancellationToken))
        {
            return Refuse(AlreadyAUser);
        }

        if (await grants.OpenForAsync(email, cluster, cancellationToken) is not null)
        {
            return Refuse(AlreadyAGuest);
        }

        if (account is not null && sender.DemoOnly && !ClusterRepository.IsDemo(account))
        {
            return Refuse(AccessControlService.CantChangeThisAccount); // a demo account doesn't pull real people in (R03)
        }

        if (account is null && EmailAddressRule.Problem(typedEmail) is { } addressProblem)
        {
            return Refuse(addressProblem);
        }

        // Review S2: a new account asks the same rights as "Add user" (an address with memberships elsewhere is refused).
        if (account is null && (await access.RightsOverAccountAsync(User, email, cancellationToken)).Refusal is { } refusal)
        {
            return Refuse(refusal);
        }

        // A new address gets an account of its own, with no customer and no role; an existing one is left as it is. Either
        // way the account is tied to this customer first (review B1), so no other customer's admin may take it over.
        var name = Text("name", email);
        var made = account is null
            && await clusters.CreateGuestAccountAsync(email, name, cluster, madeByTheCustomersAdmin: !AccessControlService.IsAdmin(User), sender.DemoOnly, cancellationToken);
        await clusters.MarkGuestOfAsync(email, cluster, cancellationToken);
        account ??= await clusters.GetUserByEmailAsync(email, cancellationToken);
        var added = await grants.AddAsync(
            new GuestGrant
            {
                ClusterId = cluster,
                Email = email,
                Name = made || account is null ? name : BsonHelpers.GetString(account, "name"),
                PackIds = packs.Select(pack => pack.Id).ToList(),
                EndDate = endDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                GrantedBy = sender.Who,
                IsDemo = sender.DemoOnly,
                MadeAccount = made,
            },
            sender.Who,
            cancellationToken);
        if (!added)
        {
            return Refuse(AlreadyAGuest); // two saves at once: the database keeps one open grant per person and customer
        }

        if (!made)
        {
            TempData["StatusMessage"] = GrantedExisting;
            return Redirect(Back);
        }

        var invitation = await InviteAsync(email, Invitations.InvitedEvent, "Guest one-time password made.", cancellationToken);
        TempData["StatusMessage"] = GrantedNew;
        if (invitation.Password is { } given)
        {
            PasswordShownOnce.Put(TempData, given, Invitations.GiveLine(given));
        }

        return Redirect(Back);
    }

    /// <summary>A new end date and batteries for an open grant.</summary>
    [HttpPost("change")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Change(CancellationToken cancellationToken)
    {
        if (await ManagedGrantAsync(cancellationToken) is not ({ } sender, { } grant))
        {
            return NotFound();
        }

        if (!grants.IsOpen(grant))
        {
            return Refuse(NotOpen);
        }

        if (GuestAccess.ParseDate(Text("endDate")) is not { } endDate)
        {
            return Refuse(NoEndDate);
        }

        // Review N1: the date rule only for a new date; an unchanged one stays, even on its last day.
        if (endDate != grant.End && GuestAccess.EndDateProblem(endDate, grants.Now) is { } dateProblem)
        {
            return Refuse(dateProblem);
        }

        var (packs, packProblem) = await BatteriesAsync(sender, grant.ClusterId, cancellationToken);
        if (packProblem is not null)
        {
            return Refuse(packProblem);
        }

        if (!await grants.ChangeAsync(grant, endDate, packs.Select(pack => pack.Id).ToArray(), sender.Who, cancellationToken))
        {
            return Refuse(NotOpen);
        }

        TempData["StatusMessage"] = Changed;
        return Redirect(Back);
    }

    /// <summary>Ends an open grant at once.</summary>
    [HttpPost("end")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> End(CancellationToken cancellationToken)
    {
        if (await ManagedGrantAsync(cancellationToken) is not ({ } sender, { } grant))
        {
            return NotFound();
        }

        if (!await grants.EndAsync(grant, sender.Who, cancellationToken))
        {
            return Refuse(NotOpen);
        }

        TempData["StatusMessage"] = Ended;
        return Redirect(Back);
    }

    /// <summary>A new one-time password for a guest whose account the grant made, while they haven't chosen a password (G5a); shown once.</summary>
    [HttpPost("send-invitation")]
    [PasswordInPlace]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendInvitation(CancellationToken cancellationToken)
    {
        if (await ManagedGrantAsync(cancellationToken) is not ({ } sender, { } grant))
        {
            return NotFound();
        }

        if (!grant.MadeAccount || !grants.IsOpen(grant) || !Invitations.IsOpen(await clusters.GetUserByEmailAsync(grant.Email, cancellationToken)))
        {
            return Refuse(Invitations.NoOpenInvitation);
        }

        // Review S2: a new one-time password asks the same rights as "Make a new one-time password" on the users list.
        var rights = await access.RightsOverAccountAsync(User, grant.Email, cancellationToken);
        if (rights.Refusal is not null || !rights.MayChangeNameAndPassword)
        {
            return Refuse(rights.Refusal ?? AccessControlService.CantChangeThisAccount);
        }

        var invitation = await InviteAsync(grant.Email, Invitations.ResentEvent, "New guest one-time password made.", cancellationToken);
        if (invitation.Password is { } given)
        {
            TempData["StatusMessage"] = Invitations.MadeAgain;
            PasswordShownOnce.Put(TempData, given, Invitations.GiveLine(given));
        }
        else
        {
            TempData["ErrorMessage"] = Invitations.NoOpenInvitation;
        }

        return Redirect(Back);
    }

    /// <summary>The team manages every customer's guests; a customer's admin, their own customers' (finding R03: demo stays demo).</summary>
    private static bool Manages(ChangeSender sender, string cluster) =>
        sender.Kind == SenderKind.Team || (sender.Kind == SenderKind.ClusterAdmin && sender.ClusterIds.Contains(cluster));

    private async Task<(ChangeSender? Sender, GuestGrant? Grant)> ManagedGrantAsync(CancellationToken cancellationToken)
    {
        if (await readers.EditorForAsync(User, cancellationToken) is not { } sender
            || await grants.GetAsync(Text("id"), cancellationToken) is not { } grant
            || !Manages(sender, grant.ClusterId)
            || (sender.DemoOnly && !grant.IsDemo))
        {
            return (null, null);
        }

        return (sender, grant);
    }

    /// <summary>The chosen batteries: at least one, each in the customer now, each one the sender reaches.</summary>
    private async Task<(IReadOnlyList<BatteryPack> Packs, string? Problem)> BatteriesAsync(ChangeSender sender, string cluster, CancellationToken cancellationToken)
    {
        var ids = Request.Form["packId"].Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id!.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0)
        {
            return ([], NoBatteries);
        }

        if (ids.Length > GuestAccess.MaxBatteries)
        {
            return ([], TooManyBatteries);
        }

        var packs = new List<BatteryPack>();
        foreach (var id in ids)
        {
            if (await store.GetAsync<BatteryPack>(id, cancellationToken) is not { ClusterId: { } packCluster } pack
                || ClusterRepository.NormalizeClusterId(packCluster) != cluster)
            {
                return ([], NotTheCustomersBattery);
            }

            if (!await demo.ReachesAsync(sender, pack, cancellationToken))
            {
                return ([], DemoScope.RealBattery);
            }

            packs.Add(pack);
        }

        return (packs, null);
    }

    private async Task<bool> IsMemberAsync(string email, string cluster, CancellationToken cancellationToken) =>
        (await clusters.GetClusterMembershipsForUserAsync(email, cancellationToken))
            .Any(membership => ClusterRepository.NormalizeClusterId(BsonHelpers.GetString(membership, "clusterId")) == cluster);

    /// <summary>G5's invitation for a guest; the one-time password is shown once on the page and stored only as its hash.</summary>
    private async Task<InvitationOutcome> InviteAsync(string email, string eventType, string message, CancellationToken cancellationToken)
    {
        var invitation = auth is null ? InvitationOutcome.NotInvited : await auth.InviteAsync(email, cancellationToken);
        if (invitation.Invited && audit is not null)
        {
            await audit.AppendApplicationAuditEventAsync(
                eventType,
                AccessControlService.CurrentEmail(User),
                AccessControlService.IsAdmin(User) ? "admin" : "clusterAdmin",
                "guest-access",
                message,
                new BsonDocument { ["email"] = email, ["validUntil"] = invitation.ValidUntil.ToString("O"), ["guest"] = true },
                "user",
                email,
                cancellationToken: cancellationToken);
        }

        return invitation;
    }

    private RedirectResult Refuse(string problem)
    {
        TempData["ErrorMessage"] = problem;
        return Redirect(Back);
    }

    private string Text(string key, string fallback = "")
    {
        var value = Request.Form[key].FirstOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
