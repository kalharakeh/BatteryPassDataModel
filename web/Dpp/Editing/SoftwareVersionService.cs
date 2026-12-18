// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>What changing a battery's software version did; <see cref="Problem"/> says why nothing changed.</summary>
public sealed record SoftwareVersionChangeResult(string? Problem, string? From, string? To);

/// <summary>
/// Changes the software version a battery runs (package SV1). The battery's Performance values follow the new version,
/// except the ones it re-stated itself (decision 9). A published battery gets a new passport version when its content
/// changes, and is held as waiting when something blocks it; between two versions with identical values nothing is
/// published and only the battery's software history records the change. In SV1 only the team changes it; the page
/// and the cluster admin's change come with package SV2.
/// </summary>
public sealed class SoftwareVersionService(
    DppStore store,
    DemoBoundary demo,
    PublicationService publication,
    ApplicationAuditService audit,
    TimeProvider clock)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public const string ChangedEvent = "dpp.software-version-changed";
    public const string OnlyTheTeam = "only the team changes a battery's software version";
    public const string NoSuchBattery = "no such battery";
    public const string ChangedMeanwhile = "the battery's software version changed meanwhile; open the page again";
    public const string ChangedOnThePage = "Changed on the battery's page";

    public async Task<SoftwareVersionChangeResult> ChangeAsync(ChangeSender sender, string packId, string versionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (sender.Kind != SenderKind.Team)
        {
            return new SoftwareVersionChangeResult(OnlyTheTeam, null, null);
        }

        var sources = await store.LoadSourcesAsync(packId, cancellationToken);
        if (sources is null || !await demo.ReachesAsync(sender, sources.Pack, cancellationToken)) // finding R03
        {
            return new SoftwareVersionChangeResult(NoSuchBattery, null, null);
        }

        if (await store.PassportStatusAsync(packId, cancellationToken) is { } status && DppStatuses.IsNoLongerActive(status))
        {
            return new SoftwareVersionChangeResult(SavePipeline.NoLongerChanges(status), null, null);
        }

        var version = await store.GetAsync<SoftwareVersion>(versionId, cancellationToken);
        if (version is null || version.ModelId != sources.Model.Id)
        {
            return new SoftwareVersionChangeResult(PackCreationService.NotTheModelsVersion(sources.Model.Name), null, null);
        }

        var pack = sources.Pack;
        var from = sources.Version?.Number;
        if (pack.SoftwareVersionId == version.Id)
        {
            return new SoftwareVersionChangeResult(null, from, version.Number); // already on it: nothing to record
        }

        // As a saved static value (round five): the published passport is marked before the write and again after, and
        // its marker goes when its new version, or "nothing changed", is done.
        var none = CancellationToken.None;
        var published = await store.PublishedPackIdsAsync([packId], cancellationToken);
        await store.MarkChangesWaitingAsync(published, clock.GetUtcNow().UtcDateTime, none);
        var line = new SoftwareChange
        {
            AtUtc = clock.GetUtcNow().UtcDateTime,
            From = from,
            To = version.Number,
            Changed = true,
            Who = sender.Who,
            WhoAs = sender.Kind.ToString(),
            Note = ChangedOnThePage,
        };
        if (!await store.SetSoftwareVersionAsync(packId, pack.SoftwareVersionId, version.Id, line, none))
        {
            return new SoftwareVersionChangeResult(ChangedMeanwhile, from, null);
        }

        await store.MarkChangesWaitingAsync(await store.PublishedPackIdsAsync([packId], none), clock.GetUtcNow().UtcDateTime, none);
        await audit.AppendApplicationAuditEventAsync(
            ChangedEvent,
            sender.Who,
            sender.Kind.ToString(),
            "software-version",
            $"Battery {packId}'s software version changed from {from ?? "none"} to {version.Number}",
            new BsonDocument { ["from"] = from is null ? BsonNull.Value : from, ["to"] = version.Number, ["versionId"] = version.Id },
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: none);
        await publication.ValuesSavedAsync(TargetKind.Pack, packId, SourceValues.VersionAttributes.Select(attribute => attribute.Property).ToArray(), sender, none);
        return new SoftwareVersionChangeResult(null, from, version.Number);
    }
}
