// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Store;

/// <summary>
/// What one run of <see cref="SoftwareVersionStep"/> changed: versions made, batteries given one, models whose
/// Performance values went; values that differ from the version's and so stay on their model; the models the run
/// couldn't finish, by name. All zero and empty once the step is done.
/// </summary>
public sealed record SoftwareVersionStepResult(int Versions, int Batteries, int Models, int Differing = 0, IReadOnlyList<string>? Failed = null)
{
    // Author: Kassem Al-Harakeh.
    public IReadOnlyList<string> FailedModels => Failed ?? [];

    public bool Changed => Versions + Batteries + Models > 0;

    /// <summary>
    /// True when the run writes its audit line: it changed something or couldn't finish a model. Values left on their
    /// model are counted in that line; a later start that only finds them again logs its warnings and writes no line.
    /// </summary>
    public bool Notable => Changed || FailedModels.Count > 0;
}

/// <summary>
/// The one-off step of package SV1 (decision 10): every model that still holds Performance and durability values, or
/// has batteries without a software version, gets version 01.32.07 holding a copy of those values exactly as stored; each
/// of its batteries without a version is given it; then the model's Performance values are removed. It runs at every
/// start with the other start-up steps (<see cref="DppStore.EnsureIndexesAsync"/>), before the app takes requests or
/// runs its hourly check, and changes nothing once done. A value leaves a model only when its version holds the same
/// value: one the version lacks is copied first, and one the version holds otherwise (a version made by hand after a
/// failed start, say) stays on the model, with a warning. Each model is done on its own: one that fails is named and
/// the next start tries it again, while the others go on. One audit line says what a run did.
/// </summary>
public sealed class SoftwareVersionStep(IMongoDatabase database, ApplicationAuditService audit, TimeProvider clock, ILogger? logger = null)
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>The version every existing battery runs (decision 1: ACO 01.32.07, as in every sample export).</summary>
    public const string Number = "01.32.07";

    public const string Who = "one-off step (software versions)";

    public const string Note = "Given when the software versions came (one-off step)";

    public const string AuditEvent = "dpp.software-versions-moved";

    /// <summary>The version's id under a model: the same on every run, so two starts at once can't make two.</summary>
    public static string IdFor(string modelId) => $"version-{modelId}-{Number}";

    public static string Message(int versions, int batteries, int models) => Message(new SoftwareVersionStepResult(versions, batteries, models));

    public static string Message(SoftwareVersionStepResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var text = $"One-off step for software versions: {result.Versions} models got version {Number} holding their Performance values, {result.Batteries} batteries were given it, and {result.Models} models no longer hold Performance values";
        if (result.Differing > 0)
        {
            text += $"; {(result.Differing == 1 ? "1 value differs" : $"{result.Differing} values differ")} from the version's, left on the model";
        }

        if (result.FailedModels.Count > 0)
        {
            text += $"; not finished for {(result.FailedModels.Count == 1 ? "model" : "models")} {string.Join(", ", result.FailedModels)} (the next start tries again)";
        }

        return text;
    }

    private static readonly HashSet<string> VersionProperties =
        SourceValues.VersionAttributes.Select(attribute => attribute.Property).ToHashSet(StringComparer.Ordinal);

    public async Task<SoftwareVersionStepResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var models = database.GetCollection<BsonDocument>(DppStore.Models);
        var batchesByModel = (await database.GetCollection<BsonDocument>(DppStore.Batches)
                .Find(FilterDefinition<BsonDocument>.Empty)
                .Project(Builders<BsonDocument>.Projection.Include("_id").Include("ModelId"))
                .ToListAsync(cancellationToken))
            .GroupBy(batch => batch.GetValue("ModelId", BsonNull.Value).IsString ? batch["ModelId"].AsString : string.Empty)
            .ToDictionary(group => group.Key, group => group.Select(batch => batch["_id"].AsString).ToArray(), StringComparer.Ordinal);

        int made = 0, given = 0, cleared = 0, differing = 0;
        var failed = new List<string>();
        var all = (await models.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(model => NameOf(model), StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var model in all)
        {
            try
            {
                var done = await RunOneAsync(model, batchesByModel, cancellationToken);
                made += done.Made;
                given += done.Given;
                cleared += done.Cleared ? 1 : 0;
                differing += done.Differing;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed.Add(NameOf(model));
                logger?.LogError(exception, "The one-off step for software versions couldn't finish model {Model}; the next start tries again.", NameOf(model));
            }
        }

        var result = new SoftwareVersionStepResult(made, given, cleared, differing, failed);
        if (result.Notable)
        {
            await audit.AppendApplicationAuditEventAsync(
                AuditEvent,
                Who,
                "system",
                "one-off",
                Message(result),
                new BsonDocument
                {
                    ["versions"] = made,
                    ["batteries"] = given,
                    ["models"] = cleared,
                    ["differing"] = differing,
                    ["failed"] = new BsonArray(failed),
                    ["number"] = Number,
                },
                cancellationToken: CancellationToken.None);
            logger?.LogInformation("{Step}", Message(result));
        }

        return result;
    }

    private static string NameOf(BsonDocument model) =>
        model.GetValue("Name", BsonNull.Value) is { IsString: true } name && name.AsString.Length > 0 ? name.AsString : model["_id"].ToString()!;

    /// <summary>One model: its version, its batteries, then the values the version holds alike.</summary>
    private async Task<(int Made, int Given, bool Cleared, int Differing)> RunOneAsync(BsonDocument model, IReadOnlyDictionary<string, string[]> batchesByModel, CancellationToken cancellationToken)
    {
        var models = database.GetCollection<BsonDocument>(DppStore.Models);
        var versions = database.GetCollection<BsonDocument>(DppStore.SoftwareVersions);
        var packs = database.GetCollection<BatteryPack>(DppStore.Packs);
        var modelId = model["_id"].AsString;
        var moving = (model.GetValue("Values", new BsonDocument()) as BsonDocument ?? new BsonDocument())
            .Where(element => VersionProperties.Contains(element.Name))
            .ToArray();
        var batchIds = batchesByModel.GetValueOrDefault(modelId) ?? [];
        var withoutVersion = Builders<BatteryPack>.Filter.In(pack => pack.BatchId, batchIds) & Builders<BatteryPack>.Filter.Eq(pack => pack.SoftwareVersionId, null);
        var version = await versions.Find(Builders<BsonDocument>.Filter.Eq("ModelId", modelId) & Builders<BsonDocument>.Filter.Eq("Number", Number)).FirstOrDefaultAsync(cancellationToken);
        if (moving.Length == 0 && (batchIds.Length == 0 || !await packs.Find(withoutVersion).AnyAsync(cancellationToken)))
        {
            return (0, 0, false, 0); // done, or a model made after the versions came
        }

        // 1. The version, holding the model's values as stored (copied element by element, so nothing is re-written).
        var made = 0;
        if (version is null)
        {
            var document = new SoftwareVersion
            {
                Id = IdFor(modelId),
                ModelId = modelId,
                Number = Number,
                IsDemo = model.GetValue("IsDemo", false).ToBoolean(),
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                CreatedBy = Who,
            }.ToBsonDocument();
            document["Values"] = new BsonDocument(moving.AsEnumerable());
            try
            {
                await versions.InsertOneAsync(document, cancellationToken: cancellationToken);
                made = 1;
                version = document;
            }
            catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
            {
                version = await versions.Find(Builders<BsonDocument>.Filter.Eq("ModelId", modelId) & Builders<BsonDocument>.Filter.Eq("Number", Number)).FirstAsync(cancellationToken);
            }
        }

        // A version that lacks a value gets it; one it holds alike may leave the model; one it holds otherwise stays on both.
        var held = version.GetValue("Values", new BsonDocument()) as BsonDocument ?? new BsonDocument();
        var lacking = moving.Where(element => !held.Contains(element.Name)).ToArray();
        var differ = moving.Where(element => held.Contains(element.Name) && held[element.Name] != element.Value).ToArray();
        if (lacking.Length > 0)
        {
            await versions.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", version["_id"]),
                Builders<BsonDocument>.Update.Combine(lacking.Select(element => Builders<BsonDocument>.Update.Set($"Values.{element.Name}", element.Value))),
                cancellationToken: cancellationToken);
        }

        foreach (var element in differ)
        {
            logger?.LogWarning(
                "Model {Model} holds {Property} otherwise than its software version {Number}; the one-off step leaves the model's value where it is. Compare the two and remove the model's value by hand.",
                NameOf(model),
                element.Name,
                Number);
        }

        // 2. Every battery of the model without a version runs it, with a line in its software history.
        var given = 0;
        if (batchIds.Length > 0)
        {
            var line = new SoftwareChange { AtUtc = clock.GetUtcNow().UtcDateTime, To = Number, Changed = true, Who = Who, WhoAs = "system", Note = Note };
            var update = await packs.UpdateManyAsync(
                withoutVersion,
                Builders<BatteryPack>.Update.Set(pack => pack.SoftwareVersionId, version["_id"].AsString).Push(pack => pack.SoftwareHistory, line),
                cancellationToken: cancellationToken);
            given = (int)update.ModifiedCount;
        }

        // 3. Only now the model's Performance values go, each one its version holds alike.
        var removing = moving.Where(element => !differ.Contains(element)).ToArray();
        if (removing.Length > 0)
        {
            await models.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", modelId),
                Builders<BsonDocument>.Update.Combine(removing.Select(element => Builders<BsonDocument>.Update.Unset($"Values.{element.Name}"))),
                cancellationToken: cancellationToken);
        }

        return (made, given, removing.Length > 0, differ.Length);
    }
}
