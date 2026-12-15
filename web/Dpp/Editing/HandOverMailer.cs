// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Options;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>
/// Finding U19 (decision 138, point 4): when a hand-over is asked, each admin of the receiving cluster gets an e-mail
/// through the owner's Power Automate flow (<c>kind: "hand-over"</c>): the battery, the sending cluster's name and the
/// link to their battery list's "Waiting for you" card, where they accept or decline. A failed send never stops the
/// hand-over; the sender's page says the e-mail couldn't be sent. The demo data's hand-over is asked without this, so
/// "Reset demo data" mails nobody. E-mail and logging come from Program.cs; without them nothing is sent.
/// </summary>
public sealed class HandOverMailer(ClusterRepository clusters, DppStore store, IOptions<BatteryPassOptions> options, IEmailSender? sender = null, ILogger<HandOverMailer>? logger = null)
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>Where the receiver answers: the "Waiting for you" card on their battery list (Admin, Batteries: decision 124).</summary>
    public const string AcceptPath = AccessControlService.CustomerAdminBatteries + "#waiting";

    /// <summary>
    /// Mails the receiving cluster's admins about this waiting hand-over. True when every mail went out (or there was no
    /// admin to mail); false when e-mail isn't set up or one send failed. Never throws for a failed send.
    /// </summary>
    public async Task<bool> SendAsync(HandOver handOver, string toName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handOver);
        try
        {
            return await SendCoreAsync(handOver, toName, cancellationToken);
        }
        catch (Exception exception)
        {
            // The hand-over is saved before this runs: a database or flow problem here never turns into an error page
            // (the manager's review); the page says the e-mail couldn't be sent.
            logger?.LogWarning("Hand-over e-mails could not be prepared or sent: {Reason}", exception.GetType().Name);
            return false;
        }
    }

    private async Task<bool> SendCoreAsync(HandOver handOver, string toName, CancellationToken cancellationToken)
    {
        var to = ClusterRepository.NormalizeClusterId(handOver.ToClusterId);
        var admins = (await clusters.ListClusterMembershipsAsync(cancellationToken))
            .Where(membership => ClusterRepository.NormalizeClusterId(BsonHelpers.GetString(membership, "clusterId")) == to
                && BsonHelpers.GetString(membership, "role") == AccessControlService.RoleClusterAdmin)
            .Select(membership => BsonHelpers.GetString(membership, "email").Trim())
            .Where(email => email.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (admins.Length == 0)
        {
            return true;
        }

        if (sender is null || !sender.IsConfigured)
        {
            return false;
        }

        var from = await clusters.GetClusterByIdAsync(handOver.FromClusterId, cancellationToken);
        var fromName = from is not null && BsonHelpers.GetString(from, "name") is { Length: > 0 } named ? named : handOver.FromClusterId;
        var pack = await store.GetAsync<BatteryPack>(handOver.PackId, cancellationToken);
        var serial = pack is null ? handOver.PackId : Pages.BatteryPages.Text(pack, "batterySerialNumber") ?? pack.Id;
        var batteryId = pack is null ? string.Empty : Pages.BatteryPages.Text(pack, "uniqueProductIdentifier") ?? string.Empty;
        var baseUrl = options.Value.AppBaseUrl;
        var acceptUrl = string.IsNullOrWhiteSpace(baseUrl) ? string.Empty : baseUrl.Trim().TrimEnd('/') + AcceptPath;
        var allSent = true;
        foreach (var email in admins)
        {
            try
            {
                var user = await clusters.GetUserByEmailAsync(email, cancellationToken);
                var name = user is null ? string.Empty : BsonHelpers.GetString(user, "name");
                await sender.SendHandOverAsync(
                    new HandOverMail(email, string.IsNullOrWhiteSpace(name) ? email : name, serial, batteryId, fromName, toName, new DateTimeOffset(handOver.AskedAtUtc, TimeSpan.Zero), acceptUrl),
                    cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A time-out (10 s) or a refusal by the flow: the hand-over stays asked; the page says so. No address is logged.
                logger?.LogWarning("A hand-over e-mail could not be sent: {Reason}", exception.GetType().Name);
                allSent = false;
            }
        }

        return allSent;
    }
}
