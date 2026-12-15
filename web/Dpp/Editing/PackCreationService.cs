// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>
/// A new pack: its batch (which gives model and site), operator, cluster and the values the team enters (#11 required;
/// #13, #17, #19 optional), and its software version (package SV1): one of the model's, required unless the model has
/// exactly one.
/// </summary>
public sealed record NewPack(
    string BatchId,
    string OperatorId,
    string? ClusterId,
    IReadOnlyDictionary<string, JsonNode?> Values,
    string Source = "form",
    string? PredecessorPackId = null,
    bool IsDemo = false,
    bool FromPool = false,
    string? SoftwareVersionId = null);

/// <summary>The created pack, or the problem that stopped it; <see cref="Keys"/> says what happened to each value.</summary>
public sealed record PackCreationResult(BatteryPack? Pack, IReadOnlyList<KeyResult> Keys, string? Problem);

/// <summary>
/// Creates a draft pack (design 7.1): the team only, all values accepted or nothing saved. The app issues #6, sets
/// #22 to "original" and points #92 at the pack's accident page; everything else goes through the save pipeline's checks.
/// </summary>
public sealed class PackCreationService(
    DppStore store,
    DemoBoundary demo,
    SavePipeline pipeline,
    IIdentifierScheme identifiers,
    DppLinks links,
    ApplicationAuditService audit,
    TimeProvider clock,
    BatteryIdPool? pool = null,
    Forms.AttributeForms? forms = null,
    SoftwareVersionsSwitch? softwareVersions = null)
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>Why a picked battery ID can't be used: someone took or voided it first, or it is for another model.</summary>
    public const string NotAvailable = "that serial number isn't an available released battery ID for this battery's model; pick one released on the Battery IDs page";

    /// <summary>Finding R08: a removed passport's battery ID is never used again.</summary>
    public const string RemovedId = "that battery ID belonged to a battery whose passport was removed after it was recycled or exported, so it can't be used again";

    public const string AuditEventType = "dpp.pack-created";

    /// <summary>Decision 127: whether the software versions are shown; on when the services are built without the setting.</summary>
    public SoftwareVersionsSwitch SoftwareVersions => softwareVersions ?? SoftwareVersionsSwitch.On;

    /// <summary>
    /// The third party service provider (#13) a new battery gets when none is given (the owner, 7 Dec 2026: always
    /// Scania Industrial Batteries, so nobody has to type it). A battery's new linked passport carries its first one's.
    /// </summary>
    public const string DefaultServiceProvider = "Scania Industrial Batteries";

    /// <summary>#13's key.</summary>
    public const string ServiceProviderKey = "thirdPartyServiceProvider";

    /// <summary>Package SV1: the battery's software version isn't one of its model's.</summary>
    public static string NotTheModelsVersion(string modelName) => $"that software version isn't one of model {modelName}'s";

    /// <summary>Package SV1: no version was chosen and the model has none, or more than one to choose from.</summary>
    public static string VersionRequired(string modelName, IReadOnlyList<SoftwareVersion> versions) => versions.Count == 0
        ? $"model {modelName} has no software version yet; add one on the model's page first"
        : $"choose the battery's software version: model {modelName} has {string.Join(", ", versions.Select(version => version.Number))}";

    /// <summary>The history line of a battery's first version (package SV1).</summary>
    public const string VersionSetAtCreation = "Set when the battery was created";

    /// <summary>The start of the refusal when the serial number can't make a battery ID (6d).</summary>
    public const string CantGetId = "the battery can't get its battery ID";

    public async Task<PackCreationResult> CreateAsync(ChangeSender sender, NewPack request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(request);

        if (sender.Kind != SenderKind.Team)
        {
            return Failed("only the team creates packs");
        }

        if (!links.IsConfigured)
        {
            return Failed(DppLinks.NotConfigured);
        }

        // To a demo sender, real product data is as unknown: the same answer, before anything else is looked at (finding R03).
        if (await store.GetAsync<ProductionBatch>(request.BatchId, cancellationToken) is not { } requestedBatch
            || (sender.DemoOnly && !(requestedBatch.IsDemo && (await store.GetAsync<BatteryModel>(requestedBatch.ModelId, cancellationToken))?.IsDemo == true)))
        {
            return Failed($"batch {request.BatchId} not found");
        }

        if (await store.GetAsync<EconomicOperator>(request.OperatorId, cancellationToken) is not { } requestedOperator
            || (sender.DemoOnly && !requestedOperator.IsDemo))
        {
            return Failed($"economic operator {request.OperatorId} not found");
        }

        var evaluation = pipeline.Evaluate(sender, TargetKind.Pack, request.ClusterId, request.Values);
        if (evaluation.Results.Any(result => result.Outcome == KeyOutcome.Rejected))
        {
            return new PackCreationResult(null, evaluation.Results, "some values were rejected; nothing was saved");
        }

        if (!evaluation.Accepted.ContainsKey("batterySerialNumber"))
        {
            return new PackCreationResult(null, evaluation.Results, "the battery serial number (#11) is required");
        }

        // A demo sender takes only a demo ID: any other serial number gets the answer an unknown one gets, before the check
        // below could say that a real battery has it (finding R03).
        if (sender.DemoOnly && request.PredecessorPackId is null && !request.IsDemo
            && !(request.FromPool && pool is not null && await pool.GetAsync(evaluation.Accepted["batterySerialNumber"].GetValue<string>(), cancellationToken) is { IsDemo: true }))
        {
            return Failed(NotAvailable);
        }

        // A battery's new linked passport keeps its serial number (design 7.5 and 8.2): its earlier passports may share it,
        // all of them, not only the one it replaces (redesign R6: a battery placed on the market twice).
        if (await store.SerialNumberTakenAsync(
            evaluation.Accepted["batterySerialNumber"].GetValue<string>(),
            request.PredecessorPackId is null ? [] : await store.ChainPackIdsAsync(request.PredecessorPackId, cancellationToken),
            cancellationToken))
        {
            var keys = evaluation.Results
                .Select(result => result.Key == "batterySerialNumber" ? result with { Outcome = KeyOutcome.Rejected, Message = SavePipeline.SerialNumberTaken } : result)
                .ToArray();
            return new PackCreationResult(null, keys, "some values were rejected; nothing was saved");
        }

        var batch = (await store.GetAsync<ProductionBatch>(request.BatchId, cancellationToken))!;
        var model = await store.GetAsync<BatteryModel>(batch.ModelId, cancellationToken);
        var economicOperator = (await store.GetAsync<EconomicOperator>(request.OperatorId, cancellationToken))!;
        var onDemoData = model is not null && DemoDataRule.UsesDemoData(batch, model, economicOperator);

        // Package SV1: the battery runs one software version of its model, chosen now (required), or the model's only one.
        var versions = model is null ? [] : await store.ListSoftwareVersionsAsync(model.Id, cancellationToken);
        var version = request.SoftwareVersionId is { Length: > 0 } wantedVersion
            ? versions.FirstOrDefault(item => item.Id == wantedVersion)
            : versions.Count == 1 ? versions[0] : null;
        if (SoftwareVersions.IsOff && model is not null)
        {
            // Decision 127: with the versions hidden nobody chooses one; the battery gets its model's, made if needed.
            version ??= versions.FirstOrDefault() ?? await ModelSoftwareVersion.EnsureAsync(store, forms, model, sender.Who, clock.GetUtcNow().UtcDateTime, cancellationToken);
        }

        if (version is null)
        {
            return Failed(request.SoftwareVersionId is { Length: > 0 } ? NotTheModelsVersion(model?.Name ?? batch.ModelId) : VersionRequired(model?.Name ?? batch.ModelId, versions));
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var pack = new BatteryPack
        {
            Id = $"pack-{Guid.NewGuid():N}",
            BatchId = request.BatchId,
            OperatorId = request.OperatorId,
            ClusterId = string.IsNullOrWhiteSpace(request.ClusterId) ? null : ClusterRepository.NormalizeClusterId(request.ClusterId), // finding W13
            SuccessorOf = request.PredecessorPackId,
            IsDemo = request.IsDemo, // a demo battery's ID is marked TEST
            SoftwareVersionId = version.Id,
        };
        pack.SoftwareHistory.Add(new SoftwareChange { AtUtc = now, To = version.Number, Changed = true, Who = sender.Who, WhoAs = sender.Kind.ToString(), Note = VersionSetAtCreation });
        pack.Values["batteryStatus"] = Stored(new JsonObject { ["batteryStatusValues"] = "original" }, now, "system", sender.Who);
        pack.Values["informationOnAccidents"] = Stored(links.AccidentPageLink(pack.Id), now, "system", sender.Who);
        foreach (var (key, value) in evaluation.Accepted)
        {
            pack.Values[key] = Stored(value, now, request.Source, sender.Who);
        }

        if (request.PredecessorPackId is null && !pack.Values.ContainsKey(ServiceProviderKey))
        {
            pack.Values[ServiceProviderKey] = Stored(JsonValue.Create(DefaultServiceProvider), now, "system", sender.Who);
        }

        // #6 (step 6d): a battery takes a released ID, picked in one step so that no one else can; a battery's new passport
        // continues its first one's (-R1, -R2, …), and a battery made without the pool (tests, scripts) makes its own.
        if (request.FromPool && request.PredecessorPackId is null && pool is not null)
        {
            // Never a real released ID while the ID settings are missing: the battery would keep a test ID (6d-2b).
            if (pool.MissingSettings is { Count: > 0 } missing && await pool.GetAsync(evaluation.Accepted["batterySerialNumber"].GetValue<string>(), cancellationToken) is { IsDemo: false })
            {
                return Failed(IdentifierForms.SettingsMissing(missing));
            }

            // A real released ID is refused on demo product data before it is picked, so it stays available (U16).
            if (onDemoData && !pack.IsDemo && await pool.GetAsync(evaluation.Accepted["batterySerialNumber"].GetValue<string>(), cancellationToken) is { IsDemo: false })
            {
                return Failed(DemoDataRule.MessageFor(batch, model, economicOperator));
            }

            // A removed passport's ID never comes back (finding R08): asked before the ID is picked, so nothing is left "used".
            var asked = evaluation.Accepted["batterySerialNumber"].GetValue<string>();
            if (await store.FindRemovedAsync(asked, cancellationToken) is not null
                || (await pool.GetAsync(asked, cancellationToken) is { } released && await store.IsIdRemovedAsync(released.Identifier, cancellationToken)))
            {
                return Failed(RemovedId);
            }

            // A real ID released before FU5 whose key starts with TEST: refused as a new serial number of that kind is.
            if (await pool.GetAsync(asked, cancellationToken) is { IsDemo: false } testKeyed && IdentifierForms.Clean(testKeyed.SerialNumber).StartsWith(IdentifierForms.TestMarker, StringComparison.Ordinal))
            {
                return Failed(DunsIdentifierScheme.StartsWithTest);
            }

            // The one rule (S1 round two): no other battery has the same ID apart from capitals and dashes. Asked before
            // the ID is picked, so it stays available.
            if (await pool.GetAsync(asked, cancellationToken) is { } releasedId && await pool.SameIdTakenAsync(releasedId.Identifier, null, sender, id => demo.ClusterIsDemoOrNoneAsync(id, cancellationToken), cancellationToken) is { } taken)
            {
                return Failed(releasedId.Status == ReleasedIdStatuses.Available && !taken.Hidden ? $"{taken.Message}. {BatteryIdPool.VoidTheTakenId}" : taken.Message); // only an available ID can be voided, and only by one who sees the other battery
            }

            // The serial number fits its model's format (decision 81): asked before the ID is picked, so it stays
            // available. Test IDs are free of the format, and so is a battery's new passport (the branch below).
            if (model?.SerialFormat is { Length: > 0 } format && await pool.GetAsync(asked, cancellationToken) is { IsDemo: false } wanted
                && !SerialFormats.Fits(format, wanted.SerialNumber))
            {
                return Failed(SerialFormats.Misfit(wanted.SerialNumber, model.Name, format));
            }

            if (await pool.PickAsync(evaluation.Accepted["batterySerialNumber"].GetValue<string>(), pack.Id, batch.ModelId, cancellationToken) is not { } picked)
            {
                return Failed(NotAvailable);
            }

            pack.IsDemo |= picked.IsDemo; // a demo ID makes a demo battery, which clearing the demo data removes
            pack.Values["batterySerialNumber"] = Stored(JsonValue.Create(picked.SerialNumber), now, request.Source, sender.Who);
            pack.Values["uniqueProductIdentifier"] = Stored(JsonValue.Create(picked.Identifier), now, "system", sender.Who);
        }
        else
        {
            var made = await identifiers.NewPackIdentifierAsync(pack, cancellationToken);
            if (made.Identifier is not { } identifier)
            {
                return Failed($"{CantGetId}: {made.Problem}");
            }

            if (onDemoData && !pack.IsDemo && !IdentifierForms.IsTest(identifier))
            {
                return Failed(DemoDataRule.MessageFor(batch, model, economicOperator));
            }

            // A battery made without the pool is held to its model's format too (decision 81); a test ID isn't, nor a
            // battery's new passport, which keeps the serial number it has.
            if (request.PredecessorPackId is null && !IdentifierForms.IsTest(identifier) && model?.SerialFormat is { Length: > 0 } format
                && evaluation.Accepted["batterySerialNumber"].GetValue<string>() is var typed && !SerialFormats.Fits(format, typed))
            {
                return Failed(SerialFormats.Misfit(typed, model.Name, format));
            }

            pack.Values["uniqueProductIdentifier"] = Stored(JsonValue.Create(identifier), now, "system", sender.Who);
        }

        // A removed passport's battery ID is never used again (finding R08). A picked released ID stays used: it was the
        // removed battery's.
        if (await store.IsIdRemovedAsync(pack.Values["uniqueProductIdentifier"].Value?.GetValue<string>(), cancellationToken))
        {
            return Failed(RemovedId);
        }

        // A demo sender makes only demo batteries: a real ID is refused before the battery is stored, and a picked
        // released ID is available again (finding R03).
        if (!DemoScope.Reaches(sender, DemoScope.Inside(pack, batch, model, economicOperator, await demo.ClusterIsDemoOrNoneAsync(pack.ClusterId, cancellationToken))))
        {
            if (request.FromPool && request.PredecessorPackId is null && pool is not null)
            {
                await pool.GiveBackAsync(pack.Id, CancellationToken.None);
            }

            return Failed(DemoScope.RealBattery);
        }

        // A real battery doesn't go into a demo customer (round two D); the picked ID is available again.
        if (pack.ClusterId is { Length: > 0 } && DemoDataRule.HasRealId(pack) && await demo.ClusterIsDemoOrNoneAsync(pack.ClusterId, cancellationToken))
        {
            if (request.FromPool && request.PredecessorPackId is null && pool is not null)
            {
                await pool.GiveBackAsync(pack.Id, CancellationToken.None);
            }

            return Failed(DemoDataRule.DemoCustomer);
        }

        try
        {
            await store.InsertAsync(pack, cancellationToken);
        }
        catch (MongoDB.Driver.MongoWriteException exception) when (DppStore.IsDuplicateItem(exception))
        {
            // Another battery took the same ID, apart from capitals and dashes, at the same moment: the database refused
            // this one (S1 round two). The picked ID is available again; nothing was stored.
            if (pool is not null && request.FromPool)
            {
                await pool.GiveBackAsync(pack.Id, CancellationToken.None);
            }

            var identifier = pack.Values["uniqueProductIdentifier"].Value!.GetValue<string>();
            return Failed(pool is not null && await pool.SameIdTakenAsync(identifier, pack.Id, sender, id => demo.ClusterIsDemoOrNoneAsync(id, CancellationToken.None), CancellationToken.None) is { } taken
                ? taken.Message
                : DunsIdentifierScheme.SameIdTaken(IdentifierForms.Short(identifier), "another battery"));
        }
        catch when (pool is not null && request.FromPool)
        {
            await pool.GiveBackAsync(pack.Id, CancellationToken.None); // the ID is available again
            throw;
        }

        await audit.AppendApplicationAuditEventAsync(
            AuditEventType,
            sender.Who,
            sender.Kind.ToString(),
            request.Source,
            $"Draft pack {pack.Id} created",
            entityType: "dpp-pack",
            entityId: pack.Id,
            cancellationToken: cancellationToken);
        return new PackCreationResult(pack, evaluation.Results, null);

        static PackCreationResult Failed(string problem) => new(null, [], problem);
    }

    private static AttributeValue Stored(JsonNode value, DateTime generatedAtUtc, string source, string who) =>
        new() { Value = value, GeneratedAtUtc = generatedAtUtc, Source = source, Who = who };
}
