// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Identifiers;

/// <summary>One range of a release: "VPC-12221" to "VPC-12230", 10 IDs.</summary>
public sealed record IdRange(string? Start, string? End, string? Quantity)
{
    // Battery Pass · Kassem Al-Harakeh
    public bool IsEmpty => string.IsNullOrWhiteSpace(Start) && string.IsNullOrWhiteSpace(End) && string.IsNullOrWhiteSpace(Quantity);
}

/// <summary>What the team asks to release: ranges, a pasted list, or both, under one reference.</summary>
public sealed record ReleaseRequest(string? Reference, string? ModelId, IReadOnlyList<IdRange> Ranges, string? List, bool IsDemo = false);

/// <summary>Why one serial number (or one range) can't be released.</summary>
public sealed record IdProblem(string What, string Reason);

/// <summary>A release's outcome: all of it, or nothing and every reason.</summary>
public sealed record ReleaseResult(int Released, string? ReleaseId, IReadOnlyList<IdProblem> Problems, string? Problem)
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    public bool Done => Released > 0;
}

/// <summary>One release, as the list shows it.</summary>
public sealed record ReleaseSummary(string ReleaseId, string Reference, string? ModelId, string ReleasedBy, DateTime ReleasedAtUtc, IReadOnlyDictionary<string, int> Counts, bool IsDemo = false)
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public int Total => Counts.Values.Sum();

    public int Count(string status) => Counts.GetValueOrDefault(status);

    /// <summary>Every ID of the release is voided; the Releases tab hides it unless "Show voided" is ticked (6d-4).</summary>
    public bool AllVoided => Total > 0 && Count(ReleasedIdStatuses.Voided) == Total;
}

/// <summary>
/// Which released IDs the list shows. Demo IDs only when <see cref="Demo"/> is asked (6d-2b), or when the list is one
/// release's (<see cref="Reference"/>), which shows all of its own. Voided IDs only when <see cref="Voided"/> is asked or
/// the status asked for is Voided (6d-4); a release's own page and export ask for them, as the full record.
/// </summary>
public sealed record ReleasedIdFilter(string? Status = null, string? Reference = null, string? ModelId = null, string? Query = null, bool Demo = false, bool Voided = false)
{
    // Author: Kassem Al-Harakeh.
    /// <summary>Whether the list keeps voided IDs: "Show voided" ticked, or the status filter set to Voided.</summary>
    public bool ShowsVoided => Voided || Status == ReleasedIdStatuses.Voided;
}

/// <summary>
/// The battery IDs the team releases in advance (step 6d, the owner, 6 Nov 2026). A release is checked whole and is
/// all-or-nothing; each serial number gets its #6 at release, fixed for life. A battery is created by picking an available
/// one; a draft may swap it for another; a voided one is never reused.
/// </summary>
public sealed partial class BatteryIdPool(
    DppStore store,
    IIdentifierScheme identifiers,
    ApplicationAuditService audit,
    TimeProvider clock,
    Microsoft.Extensions.Options.IOptions<Configuration.BatteryPassOptions>? options = null)
{
    // Designed and written by Kassem Al-Harakeh.
    private const double PoolDrift = 0.0137;
    /// <summary>
    /// The ID settings that are missing (6d-2b). Real IDs are neither released nor used while any is: they would be test
    /// IDs. Demo IDs still work, as the demo data does without the settings. Empty for a pool made without options.
    /// </summary>
    public IReadOnlyList<string> MissingSettings => options is null ? [] : IdentifierForms.MissingSettings(options.Value);

    public const string ReleasedEvent = "dpp.ids-released";
    public const string VoidedEvent = "dpp.ids-voided";
    public const string SwappedEvent = "dpp.id-swapped";

    /// <summary>The most IDs one release may hold.</summary>
    public const int MaxPerRelease = 5000;

    public const int MaxReference = 120;

    public const int MaxReason = 200;

    /// <summary>How many serial numbers that don't fit a model's format a refused release names; the rest are counted (decision 81).</summary>
    public const int MisfitsNamed = 5;

    /// <summary>Why a release was refused when another took some of its serial numbers at the same moment.</summary>
    public const string RaceLost = "another release took some of these serial numbers at the same moment; nothing was released, try again";

    /// <summary>Why a removed passport's serial number or battery ID can't be released or taken again (finding R08).</summary>
    public const string RemovedId = "it belonged to a battery whose passport was removed after it was recycled or exported, so it can't be used again";

    public async Task<ReleaseResult> ReleaseAsync(string who, ReleaseRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reference = request.Reference?.Trim() ?? string.Empty;
        if (reference.Length == 0)
        {
            return Refused("give the release a reference, such as the purchase order");
        }

        if (reference.Length > MaxReference)
        {
            return Refused($"the reference is longer than {MaxReference} characters");
        }

        if (!request.IsDemo && MissingSettings is { Count: > 0 } missing)
        {
            return Refused(IdentifierForms.SettingsMissing(missing));
        }

        BatteryModel? forModel = null;
        if (request.ModelId is { Length: > 0 } modelId && (forModel = await store.GetAsync<BatteryModel>(modelId, cancellationToken)) is null)
        {
            return Refused("that model doesn't exist");
        }

        // Released for a model, every serial number fits the model's format (decision 81); test IDs are free of it.
        var format = request.IsDemo ? null : forModel?.SerialFormat;
        var misfits = 0;
        var problems = new List<IdProblem>();
        var serials = new List<string>();
        foreach (var range in request.Ranges.Where(range => !range.IsEmpty))
        {
            serials.AddRange(Expand(range, problems));
        }

        serials.AddRange((request.List ?? string.Empty).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
        if (serials.Count == 0 && problems.Count == 0)
        {
            return Refused("give a range or at least one serial number");
        }

        if (serials.Count > MaxPerRelease)
        {
            return Refused($"a release holds at most {MaxPerRelease} IDs; this one has {serials.Count}");
        }

        // Each serial number on its own, then against each other, then against the pool and the batteries. The markers
        // and the batteries are read once for the whole release (S1 round three).
        var removed = await store.RemovedNamesAsync(cancellationToken);
        var wanted = new List<(string Serial, string Key, string Identifier)>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var serial in serials)
        {
            if (!IdentifierForms.IsSerial(serial)) // whatever the ID scheme (6d-5)
            {
                problems.Add(new IdProblem(serial, IdentifierForms.SerialRule));
                continue;
            }

            if (!SerialFormats.Fits(format, serial))
            {
                if (++misfits <= MisfitsNamed) // the first ones by name, the rest counted below
                {
                    problems.Add(new IdProblem(serial, $"it doesn't fit the serial number format of model {forModel!.Name}, {format}"));
                }

                continue;
            }

            var made = identifiers.ItemFor(serial, request.IsDemo);
            if (made.Identifier is not { } identifier)
            {
                problems.Add(new IdProblem(serial, made.Problem!));
                continue;
            }

            // The key: VBC-92921 and VBC92921 are one (6d-5), and so are VPC8C05s-00001 and VPC8C05S-00001 (decision 80).
            var key = IdentifierForms.Clean(serial);
            if (seen.TryGetValue(key, out var first))
            {
                problems.Add(new IdProblem(serial, first == serial ? "it is in this release twice" : $"it is in this release twice, also as {first}{SameSerialWords(first, serial)}"));
                continue;
            }

            // A removed passport's serial number or battery ID never comes back (finding R08), its ID in no other capitals or
            // dashes either (the one rule).
            if (removed.Names.Contains(serial) || removed.Names.Contains(identifier) || removed.ItemKeys.Contains(IdentifierForms.ItemKey(identifier)))
            {
                problems.Add(new IdProblem(serial, RemovedId));
                continue;
            }

            seen[key] = serial;
            wanted.Add((serial, key, identifier));
        }

        var keys = wanted.Select(item => item.Key).ToArray();
        var pooled = await store.ReleasedIds.Find(Builders<ReleasedBatteryId>.Filter.In(item => item.Id, keys)).ToListAsync(cancellationToken);
        foreach (var item in pooled)
        {
            // Released in other letters: it is the same serial number, and the refusal says so (decision 80).
            var asked = seen[item.Id];
            var same = SameSerialWords(item.SerialNumber, asked).Length == 0 ? string.Empty : $" as {item.SerialNumber}, which is the same serial number";
            problems.Add(new IdProblem(asked, $"already released{same} ({ReleasedIdStatuses.Words(item.Status)}, {item.Reference})"));
        }

        var released = pooled.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var batteries = await BatteriesByKeyAsync(cancellationToken);
        foreach (var (serial, key, identifier) in wanted)
        {
            if (released.Contains(key))
            {
                continue; // one reason per serial number
            }

            if (batteries.TryGetValue(key, out var battery))
            {
                problems.Add(new IdProblem(serial, $"battery {battery} already has this serial number or battery ID"));
            }
            else if (batteries.TryGetValue(IdentifierForms.ItemKey(identifier), out var holder))
            {
                // The one rule (S1 round two): another battery's ID, a new passport's -R1 included, is the same apart
                // from capitals and dashes.
                problems.Add(new IdProblem(serial, DunsIdentifierScheme.SameIdTaken(IdentifierForms.Short(identifier), holder)));
            }
        }

        var uncounted = Math.Max(0, misfits - MisfitsNamed);
        if (uncounted > 0)
        {
            problems.Add(new IdProblem(Words(uncounted, "more serial number", "more serial numbers"), $"{(uncounted == 1 ? "it doesn't" : "they don't")} fit the format {format} either"));
        }

        if (problems.Count > 0)
        {
            var refused = problems.Count + uncounted - (uncounted > 0 ? 1 : 0); // the "more" line stands for those it counts
            return new ReleaseResult(0, null, problems, $"{Words(refused, "serial number or range", "serial numbers or ranges")} can't be released");
        }

        var releaseId = $"release-{Guid.NewGuid():N}";
        var now = clock.GetUtcNow().UtcDateTime;
        var records = wanted.Select(item => new ReleasedBatteryId
        {
            Id = item.Key,
            SerialNumber = item.Serial,
            Identifier = item.Identifier,
            ReleaseId = releaseId,
            Reference = reference,
            ModelId = string.IsNullOrEmpty(request.ModelId) ? null : request.ModelId,
            Status = ReleasedIdStatuses.Available,
            ReleasedBy = who,
            ReleasedAtUtc = now,
            IsDemo = request.IsDemo,
        }).ToList();
        if (!await store.InsertReleaseAsync(records, cancellationToken))
        {
            // Another release took one of these at the same moment (the _id is unique), so this one went in whole or not at all.
            return Refused(RaceLost);
        }

        await audit.AppendApplicationAuditEventAsync(
            ReleasedEvent,
            who,
            "Team",
            "battery-ids",
            $"Released {Words(records.Count, "battery ID", "battery IDs")} ({reference}): {Span(records)}",
            new BsonDocument { ["releaseId"] = releaseId, ["reference"] = reference, ["count"] = records.Count },
            entityType: "dpp-battery-ids",
            entityId: releaseId,
            cancellationToken: cancellationToken);
        return new ReleaseResult(records.Count, releaseId, [], null);
    }

    /// <summary>The releases, newest first, with how many of their IDs are in each status.</summary>
    public async Task<IReadOnlyList<ReleaseSummary>> ReleasesAsync(CancellationToken cancellationToken = default)
    {
        var all = await store.ReleasedIds.Find(FilterDefinition<ReleasedBatteryId>.Empty).ToListAsync(cancellationToken);
        return all.GroupBy(item => item.ReleaseId)
            .Select(group =>
            {
                var first = group.First();
                return new ReleaseSummary(group.Key, first.Reference, first.ModelId, first.ReleasedBy, first.ReleasedAtUtc,
                    group.GroupBy(item => item.Status).ToDictionary(status => status.Key, status => status.Count(), StringComparer.Ordinal), first.IsDemo);
            })
            .OrderByDescending(release => release.ReleasedAtUtc)
            .ToArray();
    }

    /// <summary>One release, or null.</summary>
    public async Task<ReleaseSummary?> ReleaseAsync(string releaseId, CancellationToken cancellationToken = default) =>
        (await ReleasesAsync(cancellationToken)).FirstOrDefault(release => release.ReleaseId == releaseId);

    /// <summary>
    /// The released IDs by status for the page's summary (6d-2b), real ones and test ones apart (finding U18); every
    /// status is there, at 0 too.
    /// </summary>
    public async Task<(IReadOnlyDictionary<string, int> Real, IReadOnlyDictionary<string, int> Test)> CountsAsync(CancellationToken cancellationToken = default)
    {
        var all = await store.ReleasedIds.Find(Builders<ReleasedBatteryId>.Filter.Empty)
            .Project(item => new { item.Status, item.IsDemo, item.Identifier }) // only what a count needs
            .ToListAsync(cancellationToken);
        var kinds = all.ToLookup(item => IsForTests(item.IsDemo, item.Identifier), item => item.Status);
        IReadOnlyDictionary<string, int> ByStatus(IEnumerable<string> statuses) =>
            ReleasedIdStatuses.All.ToDictionary(status => status, status => statuses.Count(each => each == status), StringComparer.Ordinal);
        return (ByStatus(kinds[false]), ByStatus(kinds[true]));
    }

    /// <summary>The released IDs the filter keeps, newest release first, then by serial number.</summary>
    public async Task<IReadOnlyList<ReleasedBatteryId>> ListAsync(ReleasedIdFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var where = Builders<ReleasedBatteryId>.Filter.Empty;
        if (!string.IsNullOrEmpty(filter.Status))
        {
            where &= Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, filter.Status);
        }

        if (!filter.ShowsVoided)
        {
            where &= Builders<ReleasedBatteryId>.Filter.Ne(item => item.Status, ReleasedIdStatuses.Voided);
        }

        if (!string.IsNullOrEmpty(filter.Reference))
        {
            where &= Builders<ReleasedBatteryId>.Filter.Eq(item => item.ReleaseId, filter.Reference);
        }
        else if (!filter.Demo)
        {
            where &= Builders<ReleasedBatteryId>.Filter.Eq(item => item.IsDemo, false);
        }

        if (!string.IsNullOrEmpty(filter.ModelId))
        {
            where &= filter.ModelId == "any"
                ? Builders<ReleasedBatteryId>.Filter.Eq(item => item.ModelId, null)
                : Builders<ReleasedBatteryId>.Filter.Eq(item => item.ModelId, filter.ModelId);
        }

        if (IdentifierForms.Clean(filter.Query) is { Length: > 0 } query)
        {
            where &= Builders<ReleasedBatteryId>.Filter.Regex(item => item.Id, new BsonRegularExpression(Regex.Escape(query), string.Empty));
        }

        return await store.ReleasedIds.Find(where).SortByDescending(item => item.ReleasedAtUtc).ThenBy(item => item.Id).ToListAsync(cancellationToken);
    }

    /// <summary>The IDs a battery of <paramref name="modelId"/> may take: its model's first, then those for any model.</summary>
    public async Task<IReadOnlyList<ReleasedBatteryId>> AvailableAsync(string? modelId = null, bool? demo = null, CancellationToken cancellationToken = default)
    {
        var where = Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, ReleasedIdStatuses.Available);
        if (demo is { } isDemo)
        {
            where &= Builders<ReleasedBatteryId>.Filter.Eq(item => item.IsDemo, isDemo);
        }

        var all = await store.ReleasedIds.Find(where).ToListAsync(cancellationToken);
        return all.Where(item => modelId is null || item.ModelId is null || item.ModelId == modelId)
            .OrderBy(item => item.IsDemo ? 1 : 0)
            .ThenBy(item => item.ModelId is null ? 1 : 0)
            .ThenBy(item => item.ReleasedAtUtc)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public Task<ReleasedBatteryId?> GetAsync(string serialNumber, CancellationToken cancellationToken = default) =>
        store.GetAsync<ReleasedBatteryId>(IdentifierForms.Clean(serialNumber), cancellationToken);

    /// <summary>A scanned or typed ID or serial number that is released but not published: its record, else null.</summary>
    public async Task<ReleasedBatteryId?> FindUnpublishedAsync(string text, CancellationToken cancellationToken = default)
    {
        var wanted = text?.Trim() ?? string.Empty;
        if (wanted.Length == 0 || !IdentifierForms.IsLookup(wanted) || wanted.Any(letter => letter > '~'))
        {
            return null;
        }

        // By the serial number's key, or by the ID whichever way its letters are typed (decision 80).
        var item = IdentifierForms.Short(wanted);
        var where = Builders<ReleasedBatteryId>.Filter.Eq(released => released.Id, IdentifierForms.Clean(wanted))
            | Builders<ReleasedBatteryId>.Filter.Regex(released => released.Identifier, new BsonRegularExpression($"^{Regex.Escape(wanted)}$", "i"));
        if (IdentifierForms.IsItem(item))
        {
            where |= Builders<ReleasedBatteryId>.Filter.Regex(released => released.Identifier, new BsonRegularExpression($"/{IdentifierForms.DataIdentifier}/{Regex.Escape(item)}$", "i"));
        }

        var found = await store.ReleasedIds.Find(where).FirstOrDefaultAsync(cancellationToken);
        return found is { Status: not ReleasedIdStatuses.Published } ? found : null;
    }

    /// <summary>
    /// Gives an available ID to a draft of <paramref name="modelId"/>, in one step so that no one else can; null when it
    /// isn't available (taken or voided first) or is for another model.
    /// </summary>
    public async Task<ReleasedBatteryId?> PickAsync(string serialNumber, string packId, string? modelId, CancellationToken cancellationToken = default) =>
        await store.ReleasedIds.FindOneAndUpdateAsync(
            Builders<ReleasedBatteryId>.Filter.Eq(item => item.Id, IdentifierForms.Clean(serialNumber))
                & Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, ReleasedIdStatuses.Available)
                & (Builders<ReleasedBatteryId>.Filter.Eq(item => item.ModelId, null) | Builders<ReleasedBatteryId>.Filter.Eq(item => item.ModelId, modelId))
                // A real ID whose key starts with TEST, released before FU5, is never picked (its key is the released ID's own Id).
                & (Builders<ReleasedBatteryId>.Filter.Eq(item => item.IsDemo, true) | !Builders<ReleasedBatteryId>.Filter.Regex(item => item.Id, "^" + IdentifierForms.TestMarker)),
            Builders<ReleasedBatteryId>.Update.Set(item => item.Status, ReleasedIdStatuses.Used).Set(item => item.PackId, packId),
            new FindOneAndUpdateOptions<ReleasedBatteryId> { ReturnDocument = ReturnDocument.After },
            cancellationToken);

    /// <summary>The released ID a battery took, while it is a draft or published; null for a battery made otherwise.</summary>
    public Task<ReleasedBatteryId?> OfAsync(string packId, CancellationToken cancellationToken = default) =>
        store.ReleasedIds.Find(item => item.PackId == packId).FirstOrDefaultAsync(cancellationToken)!;

    /// <summary>
    /// What to do with a released ID that another battery's ID already matches apart from capitals and dashes (released
    /// before S1 round two, or in a race with a new passport): it can never be used, so it is voided.
    /// </summary>
    public const string VoidTheTakenId = "Void this released ID on the Battery IDs page, with a reason, and use another";

    /// <summary>Why a swap to an ID of the other kind is refused.</summary>
    public const string SwapNeedsSameKind = "a test battery takes a test ID and a real battery a real ID; pick one of the same kind";

    /// <summary>
    /// A draft takes another available ID (the owner's "swap while draft"): it gets that serial number and battery ID, and
    /// its old one is available again. Null when done, else why not. After publication the ID is fixed.
    /// </summary>
    public async Task<string?> SwapAsync(string who, string packId, string? serialNumber, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serialNumber))
        {
            return "choose the battery ID it takes instead";
        }

        if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { } pack)
        {
            return "the battery wasn't found";
        }

        if (await store.GetLatestVersionNumberAsync(packId, cancellationToken) > 0)
        {
            return "its passport is published, so its battery ID is fixed";
        }

        if (await OfAsync(packId, cancellationToken) is not { Status: ReleasedIdStatuses.Used } old)
        {
            return "its battery ID wasn't picked from the released IDs";
        }

        // A removed passport's ID never comes back (finding R08), in no other capitals or dashes either (the one rule).
        if (await store.FindRemovedAsync(serialNumber, cancellationToken) is not null
            || (await GetAsync(serialNumber, cancellationToken) is { } named && await store.IsIdRemovedAsync(named.Identifier, cancellationToken)))
        {
            return RemovedId;
        }

        // A demo battery takes a demo ID and a real battery a real one: a swap can't put a real ID on demo product data (U16).
        if (await GetAsync(serialNumber, cancellationToken) is { } wanted && wanted.IsDemo != old.IsDemo)
        {
            return SwapNeedsSameKind;
        }

        // A real ID released before FU5 whose key starts with TEST can't be used, as a new serial number of that kind can't be released.
        if (await GetAsync(serialNumber, cancellationToken) is { IsDemo: false } keyed && IdentifierForms.Clean(keyed.SerialNumber).StartsWith(IdentifierForms.TestMarker, StringComparison.Ordinal))
        {
            return DunsIdentifierScheme.StartsWithTest;
        }

        // The one rule (S1 round two): no other battery has the same ID apart from capitals and dashes.
        if (await GetAsync(serialNumber, cancellationToken) is { } target && await SameIdTakenAsync(target.Identifier, packId, cancellationToken) is { } taken)
        {
            return target.Status == ReleasedIdStatuses.Available ? $"{taken}. {VoidTheTakenId}" : taken; // only an available ID can be voided
        }

        var model = (await store.GetAsync<ProductionBatch>(pack.BatchId, cancellationToken))?.ModelId;

        // The new serial number fits the format of the battery's model (decision 81), asked before anything is taken;
        // test IDs are free of it.
        if (model is not null && await GetAsync(serialNumber, cancellationToken) is { IsDemo: false } real
            && await store.GetAsync<BatteryModel>(model, cancellationToken) is { SerialFormat: { Length: > 0 } format } ofModel
            && !SerialFormats.Fits(format, real.SerialNumber))
        {
            return SerialFormats.Misfit(real.SerialNumber, ofModel.Name, format);
        }

        if (await PickAsync(serialNumber, packId, model, cancellationToken) is not { } picked)
        {
            return "that battery ID isn't available for this battery's model any more; pick another";
        }

        var now = clock.GetUtcNow().UtcDateTime;
        try
        {
            await store.SetValuesAsync<BatteryPack>(packId, new Dictionary<string, Values.AttributeValue>(StringComparer.Ordinal)
            {
                ["batterySerialNumber"] = new() { Value = System.Text.Json.Nodes.JsonValue.Create(picked.SerialNumber), GeneratedAtUtc = now, Source = "form", Who = who },
                ["uniqueProductIdentifier"] = new() { Value = System.Text.Json.Nodes.JsonValue.Create(picked.Identifier), GeneratedAtUtc = now, Source = "system", Who = who },
            }, cancellationToken);
        }
        catch (MongoWriteException exception) when (DppStore.IsDuplicateItem(exception))
        {
            // Another battery took the same ID at the same moment: the database refused it, so nothing changed; the picked
            // ID is available again and the draft keeps its own.
            await store.ReleasedIds.UpdateOneAsync(
                item => item.Id == picked.Id && item.PackId == packId,
                Builders<ReleasedBatteryId>.Update.Set(item => item.Status, ReleasedIdStatuses.Available).Set(item => item.PackId, null),
                cancellationToken: CancellationToken.None);
            return await SameIdTakenAsync(picked.Identifier, packId, CancellationToken.None) ?? DunsIdentifierScheme.SameIdTaken(IdentifierForms.Short(picked.Identifier), "another battery");
        }

        // A draft can be published while it swaps: if it has a version by now, its new IDs wait (round six, 3).
        if (await store.GetLatestVersionNumberAsync(packId, CancellationToken.None) > 0)
        {
            await store.MarkChangesWaitingAsync([packId], now, CancellationToken.None);
        }
        await store.ReleasedIds.UpdateOneAsync(
            item => item.Id == old.Id && item.PackId == packId,
            Builders<ReleasedBatteryId>.Update.Set(item => item.Status, ReleasedIdStatuses.Available).Set(item => item.PackId, null),
            cancellationToken: cancellationToken);
        await audit.AppendApplicationAuditEventAsync(
            SwappedEvent,
            who,
            "Team",
            "battery-ids",
            $"Draft battery {old.SerialNumber} now has battery ID {picked.SerialNumber}; {old.SerialNumber} is available again",
            new BsonDocument { ["from"] = old.Id, ["to"] = picked.Id },
            entityType: "dpp-pack",
            entityId: packId,
            cancellationToken: cancellationToken);
        return null;
    }

    /// <summary>
    /// The one rule (S1 round two): the refusal when a battery other than <paramref name="exceptPackId"/> has an ID whose
    /// item part is the same as <paramref name="identifier"/>'s once capitals and dashes are ignored; null otherwise.
    /// </summary>
    public async Task<string?> SameIdTakenAsync(string identifier, string? exceptPackId, CancellationToken cancellationToken = default) =>
        await store.FindPackByItemIgnoringDashesAsync(IdentifierForms.Short(identifier), cancellationToken) is { } holder && holder.Id != exceptPackId
            ? DunsIdentifierScheme.SameIdTaken(IdentifierForms.Short(identifier), Text(holder, "batterySerialNumber") ?? holder.Id)
            : null;

    /// <summary>
    /// <see cref="SameIdTakenAsync(string, string?, CancellationToken)"/> for a sender: one who may not see the other
    /// battery is told that the ID is taken and not whose serial number it is (FU5); <c>Hidden</c> is true for that
    /// answer, which needs no more words. Only the team creates batteries, so this is asked for the team and for the
    /// team's demo sender (a demo token or account).
    /// </summary>
    /// <param name="clusterIsDemoOrNone">The app's rule for a cluster (<c>DemoBoundary.ClusterIsDemoOrNoneAsync</c>); without it a battery of a cluster counts as outside the demo, which only says less.</param>
    public async Task<(string Message, bool Hidden)?> SameIdTakenAsync(string identifier, string? exceptPackId, ChangeSender sender, Func<string?, Task<bool>>? clusterIsDemoOrNone = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (await store.FindPackByItemIgnoringDashesAsync(IdentifierForms.Short(identifier), cancellationToken) is not { } holder || holder.Id == exceptPackId)
        {
            return null;
        }

        return await MaySeeAsync(sender, holder, clusterIsDemoOrNone, cancellationToken)
            ? (DunsIdentifierScheme.SameIdTaken(IdentifierForms.Short(identifier), Text(holder, "batterySerialNumber") ?? holder.Id), false)
            : (DunsIdentifierScheme.TakenByAnother(IdentifierForms.Short(identifier)), true);
    }

    /// <summary>
    /// Whether the sender may see this battery: the team sees every battery, a demo sender only those inside the demo
    /// (<see cref="BatteryPassWeb.Dpp.Access.DemoScope.Inside"/>: a demo-ID battery on real product data is real to it).
    /// Anyone else is not asked (only the team creates batteries) and sees none.
    /// </summary>
    private async Task<bool> MaySeeAsync(ChangeSender sender, BatteryPack holder, Func<string?, Task<bool>>? clusterIsDemoOrNone, CancellationToken cancellationToken)
    {
        if (sender.Kind != SenderKind.Team)
        {
            return false;
        }

        if (!sender.DemoOnly)
        {
            return true;
        }

        var batch = await store.GetAsync<ProductionBatch>(holder.BatchId, cancellationToken);
        var model = batch is null ? null : await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken);
        var economicOperator = await store.GetAsync<EconomicOperator>(holder.OperatorId, cancellationToken);
        var clusterIsDemo = clusterIsDemoOrNone is null ? holder.ClusterId is null : await clusterIsDemoOrNone(holder.ClusterId);
        return BatteryPassWeb.Dpp.Access.DemoScope.Inside(holder, batch, model, economicOperator, clusterIsDemo);
    }

    /// <summary>A draft gives its ID back (swapped, or the draft removed): it is available again.</summary>
    public Task GiveBackAsync(string packId, CancellationToken cancellationToken = default) =>
        store.ReleasedIds.UpdateManyAsync(
            Builders<ReleasedBatteryId>.Filter.Eq(item => item.PackId, packId) & Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, ReleasedIdStatuses.Used),
            Builders<ReleasedBatteryId>.Update.Set(item => item.Status, ReleasedIdStatuses.Available).Set(item => item.PackId, null),
            cancellationToken: cancellationToken);

    /// <summary>The battery's passport is published: its ID is fixed for life.</summary>
    public Task MarkPublishedAsync(string packId, CancellationToken cancellationToken = default) =>
        store.ReleasedIds.UpdateManyAsync(
            Builders<ReleasedBatteryId>.Filter.Eq(item => item.PackId, packId) & Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, ReleasedIdStatuses.Used),
            Builders<ReleasedBatteryId>.Update.Set(item => item.Status, ReleasedIdStatuses.Published),
            cancellationToken: cancellationToken);

    /// <summary>Voids one available ID, for good; null when done, else why not.</summary>
    public async Task<string?> VoidAsync(string who, string serialNumber, string? reason, CancellationToken cancellationToken = default)
    {
        if (Reason(reason) is not { } why)
        {
            return "give a reason, such as a damaged label";
        }

        var item = await GetAsync(serialNumber, cancellationToken);
        if (item is null)
        {
            return "that ID isn't released";
        }

        if (item.Status != ReleasedIdStatuses.Available)
        {
            return $"only an available ID can be voided; this one is {ReleasedIdStatuses.Words(item.Status).ToLowerInvariant()}";
        }

        var voided = await VoidWhereAsync(who, why, Builders<ReleasedBatteryId>.Filter.Eq(released => released.Id, item.Id), cancellationToken);
        if (voided == 0)
        {
            return "it was just taken by a battery";
        }

        await LogVoidAsync(who, why, item.ReleaseId, $"Voided battery ID {item.SerialNumber} ({item.Reference}): {why}", cancellationToken);
        return null;
    }

    /// <summary>Voids every still available ID of one release; the count voided.</summary>
    public async Task<(long Voided, string? Problem)> VoidUnusedAsync(string who, string releaseId, string? reason, CancellationToken cancellationToken = default)
    {
        if (Reason(reason) is not { } why)
        {
            return (0, "give a reason, such as an order cancelled");
        }

        var first = await store.ReleasedIds.Find(item => item.ReleaseId == releaseId).FirstOrDefaultAsync(cancellationToken);
        if (first is null)
        {
            return (0, "that release doesn't exist");
        }

        var voided = await VoidWhereAsync(who, why, Builders<ReleasedBatteryId>.Filter.Eq(item => item.ReleaseId, releaseId), cancellationToken);
        if (voided > 0)
        {
            await LogVoidAsync(who, why, releaseId, $"Voided the {Words((int)voided, "unused battery ID", "unused battery IDs")} of release {first.Reference}: {why}", cancellationToken);
        }

        return (voided, voided == 0 ? "the release has no available IDs left" : null);
    }

    /// <summary>What stands in the export where a test ID's QR code would be (decision 96).</summary>
    public const string NoTestLabel = "TEST, not for a real battery";

    /// <summary>What stands there for a voided ID, which is never used again.</summary>
    public const string VoidedNoCode = "Voided, no QR code";

    /// <summary>
    /// Whether an ID is for trying things out: a test ID, or one marked TEST. It gets no label and no QR code picture, so
    /// that no test code ends up on a real pack (decision 96).
    /// </summary>
    public static bool IsForTests(ReleasedBatteryId item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return IsForTests(item.IsDemo, item.Identifier);
    }

    private static bool IsForTests(bool isDemo, string identifier) => isDemo || IdentifierForms.IsTest(identifier);

    /// <summary>
    /// The ID of the model a label and the export name for a released ID: its release's. For a real ID released for any
    /// model, the one real model whose serial number format (decision 81) fits its serial number; null, for any model,
    /// when none does or several do. A test ID is free of the formats (decision 96).
    /// </summary>
    public static string? ModelIdOf(ReleasedBatteryId item, IReadOnlyList<BatteryModel> models)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(models);
        if (item.ModelId is not null || IsForTests(item))
        {
            return item.ModelId;
        }

        // A model without a format accepts any serial number, so it tells nothing about this one.
        var fitting = models.Where(model => !model.IsDemo && !string.IsNullOrEmpty(model.SerialFormat) && SerialFormats.Fits(model.SerialFormat, item.SerialNumber))
            .Take(2)
            .ToArray();
        return fitting.Length == 1 ? fitting[0].Id : null;
    }

    /// <summary>Draws the export's QR code pictures; it holds nothing, so one serves every export.</summary>
    private static readonly PassportQrCodeService QrCodes = new();

    /// <summary>
    /// The list as an Excel file (text cells, the release time as a date): one row per ID, for label printers and mail
    /// merge. Each row ends with the app's QR code of exactly its "QR code address", as a picture; a test ID's row says
    /// <see cref="NoTestLabel"/> there instead, and a voided ID's <see cref="VoidedNoCode"/> (decision 96). The "Model"
    /// column is <see cref="ModelIdOf"/>'s, which needs <paramref name="models"/> to read the serial number formats. A
    /// "QR code address" that is a web address is a link to itself.
    /// </summary>
    public static byte[] Export(IReadOnlyList<ReleasedBatteryId> items, IReadOnlyDictionary<string, string> modelNames, IReadOnlyList<BatteryModel>? models = null) =>
        XlsxWriter.Write(
            "Battery IDs",
            ["Serial number", "Battery ID", "QR code address", "Model", "Reference", "Released by", "Released (UTC)", "Status", "QR code"],
            items.Select(item => (IReadOnlyList<object?>)
            [
                item.SerialNumber,
                IdentifierForms.Display(item.Identifier),
                Documents.DppLinks.WholeAddress(item.Identifier) is null ? item.Identifier : new XlsxLink(item.Identifier, item.Identifier) as object, // a urn test ID opens nothing
                ModelIdOf(item, models ?? []) is { } modelId ? modelNames.GetValueOrDefault(modelId, modelId) : "Any model",
                item.Reference,
                item.ReleasedBy,
                item.ReleasedAtUtc, // a real date cell
                ReleasedIdStatuses.Words(item.Status),
                QrCell(item),
            ]).ToArray());

    /// <summary>The export's last cell: the QR code picture of the row's address, or why the ID gets none.</summary>
    private static object QrCell(ReleasedBatteryId item)
    {
        if (IsForTests(item))
        {
            return NoTestLabel;
        }

        return item.Status == ReleasedIdStatuses.Voided
            ? VoidedNoCode
            : new XlsxPicture(QrCodes.GeneratePng(item.Identifier), $"QR code of {item.SerialNumber}");
    }

    /// <summary>A range's serial numbers, or its problem: same letters, same digit count, and the count matches.</summary>
    public static IReadOnlyList<string> Expand(IdRange range, ICollection<IdProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(problems);
        var start = range.Start?.Trim() ?? string.Empty;
        var end = range.End?.Trim() ?? string.Empty;
        var label = $"{(start.Length > 0 ? start : "?")} to {(end.Length > 0 ? end : "?")}";
        if (start.Length == 0 || end.Length == 0 || !int.TryParse(range.Quantity?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity < 1)
        {
            problems.Add(new IdProblem(label, "a range needs a start, an end and a quantity"));
            return [];
        }

        var first = Numbered().Match(start);
        var last = Numbered().Match(end);
        if (!first.Success || !last.Success)
        {
            problems.Add(new IdProblem(label, "a range's start and end end in a number"));
            return [];
        }

        var prefix = first.Groups["prefix"].Value;
        var width = first.Groups["number"].Value.Length;
        if (last.Groups["prefix"].Value != prefix || last.Groups["number"].Value.Length != width)
        {
            problems.Add(new IdProblem(label, "the start and end must have the same letters before the number, and as many digits"));
            return [];
        }

        if (!long.TryParse(first.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var from)
            || !long.TryParse(last.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var to))
        {
            problems.Add(new IdProblem(label, "the number is too long"));
            return [];
        }

        if (to < from)
        {
            problems.Add(new IdProblem(label, "the end comes before the start"));
            return [];
        }

        var count = to - from + 1;
        if (count != quantity)
        {
            problems.Add(new IdProblem(label, $"that is {count.ToString(CultureInfo.InvariantCulture)} IDs, not {quantity.ToString(CultureInfo.InvariantCulture)}"));
            return [];
        }

        if (count > MaxPerRelease)
        {
            problems.Add(new IdProblem(label, $"a release holds at most {MaxPerRelease} IDs"));
            return [];
        }

        return Enumerable.Range(0, (int)count).Select(step => prefix + (from + step).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0')).ToArray();
    }

    private async Task<long> VoidWhereAsync(string who, string why, FilterDefinition<ReleasedBatteryId> which, CancellationToken cancellationToken)
    {
        var result = await store.ReleasedIds.UpdateManyAsync(
            which & Builders<ReleasedBatteryId>.Filter.Eq(item => item.Status, ReleasedIdStatuses.Available),
            Builders<ReleasedBatteryId>.Update
                .Set(item => item.Status, ReleasedIdStatuses.Voided)
                .Set(item => item.VoidReason, why)
                .Set(item => item.VoidedBy, who)
                .Set(item => item.VoidedAtUtc, clock.GetUtcNow().UtcDateTime),
            cancellationToken: cancellationToken);
        return result.ModifiedCount;
    }

    private Task LogVoidAsync(string who, string why, string releaseId, string line, CancellationToken cancellationToken) =>
        audit.AppendApplicationAuditEventAsync(
            VoidedEvent,
            who,
            "Team",
            "battery-ids",
            line,
            new BsonDocument { ["releaseId"] = releaseId, ["reason"] = why },
            entityType: "dpp-battery-ids",
            entityId: releaseId,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Every battery's serial number and battery ID, by their letters and digits, naming the battery: one query, only the
    /// fields needed (S1 round three).
    /// </summary>
    private async Task<Dictionary<string, string>> BatteriesByKeyAsync(CancellationToken cancellationToken)
    {
        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pack in await store.ListBatteryNamesAsync(cancellationToken))
        {
            var name = pack.SerialNumber ?? pack.PackId;
            if (pack.SerialNumber is { } serial && IdentifierForms.Clean(serial) is { Length: > 0 } serialKey)
            {
                byKey.TryAdd(serialKey, name);
            }

            var itemKey = pack.ItemKey ?? (pack.Identifier is { } identifier && IdentifierForms.Short(identifier) != identifier ? IdentifierForms.ItemKey(identifier) : null);
            if (itemKey is { Length: > 0 })
            {
                byKey.TryAdd(itemKey, name); // by its letters and digits too, as the keys are
            }
        }

        return byKey;
    }

    private static string? Text(BatteryPack pack, string key) =>
        pack.Values.GetValueOrDefault(key)?.Value is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>", which is the same serial number" when the two differ in their letters' case; nothing when only in their dashes, as before.</summary>
    private static string SameSerialWords(string one, string other) =>
        string.Equals(one.Replace("-", string.Empty, StringComparison.Ordinal), other.Replace("-", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal) ? string.Empty : ", which is the same serial number";

    private static string? Reason(string? reason) => reason?.Trim() is { Length: > 0 and <= MaxReason } why ? why : null;

    private static string Span(IReadOnlyList<ReleasedBatteryId> records) =>
        records.Count == 1 ? records[0].SerialNumber : $"{records[0].SerialNumber} … {records[^1].SerialNumber}";

    private static string Words(int count, string one, string many) => $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";

    private static ReleaseResult Refused(string problem) => new(0, null, [], problem);

    [GeneratedRegex("^(?<prefix>.*?)(?<number>[0-9]+)$")]
    private static partial Regex Numbered();
}
