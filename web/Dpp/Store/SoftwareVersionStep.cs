using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Store;

/// <summary>What one run of <see cref="SoftwareVersionStep"/> changed; all zero once the step is done.</summary>
public sealed record SoftwareVersionStepResult(int Versions, int Batteries, int Models)
{
    public bool Changed => Versions + Batteries + Models > 0;
}

/// <summary>
/// The one-off step of package SV1 (decision 10): every model that still holds Performance and durability values, or
/// has batteries without a software version, gets version 01.32.07 holding a copy of those values exactly as stored; each
/// of its batteries without a version is given it; then the model's Performance values are removed. It runs at every
/// start with the other start-up steps (<see cref="DppStore.EnsureIndexesAsync"/>), before the app takes requests or
/// runs its hourly check, and changes nothing once done. A start that stops half way is finished by the next one: a
/// value is removed from a model only once its version holds it. One audit line says what a run changed.
/// </summary>
public sealed class SoftwareVersionStep(IMongoDatabase database, ApplicationAuditService audit, TimeProvider clock, ILogger? logger = null)
{
    /// <summary>The version every existing battery runs (decision 1: ACO 01.32.07, as in every sample export).</summary>
    public const string Number = "01.32.07";

    public const string Who = "one-off step (software versions)";

    public const string Note = "Given when the software versions came (one-off step)";

    public const string AuditEvent = "dpp.software-versions-moved";

    /// <summary>The version's id under a model: the same on every run, so two starts at once can't make two.</summary>
    public static string IdFor(string modelId) => $"version-{modelId}-{Number}";

    public static string Message(int versions, int batteries, int models) =>
        $"One-off step for software versions: {versions} models got version {Number} holding their Performance values, {batteries} batteries were given it, and {models} models no longer hold Performance values";

    private static readonly HashSet<string> VersionProperties =
        SourceValues.VersionAttributes.Select(attribute => attribute.Property).ToHashSet(StringComparer.Ordinal);

    public async Task<SoftwareVersionStepResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var models = database.GetCollection<BsonDocument>(DppStore.Models);
        var versions = database.GetCollection<BsonDocument>(DppStore.SoftwareVersions);
        var packs = database.GetCollection<BatteryPack>(DppStore.Packs);
        var batchesByModel = (await database.GetCollection<BsonDocument>(DppStore.Batches)
                .Find(FilterDefinition<BsonDocument>.Empty)
                .Project(Builders<BsonDocument>.Projection.Include("_id").Include("ModelId"))
                .ToListAsync(cancellationToken))
            .GroupBy(batch => batch.GetValue("ModelId", BsonNull.Value).IsString ? batch["ModelId"].AsString : string.Empty)
            .ToDictionary(group => group.Key, group => group.Select(batch => batch["_id"].AsString).ToArray(), StringComparer.Ordinal);

        int made = 0, given = 0, cleared = 0;
        foreach (var model in await models.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(cancellationToken))
        {
            var modelId = model["_id"].AsString;
            var moving = (model.GetValue("Values", new BsonDocument()) as BsonDocument ?? new BsonDocument())
                .Where(element => VersionProperties.Contains(element.Name))
                .ToArray();
            var batchIds = batchesByModel.GetValueOrDefault(modelId) ?? [];
            var withoutVersion = Builders<BatteryPack>.Filter.In(pack => pack.BatchId, batchIds) & Builders<BatteryPack>.Filter.Eq(pack => pack.SoftwareVersionId, null);
            if (moving.Length == 0 && (batchIds.Length == 0 || !await packs.Find(withoutVersion).AnyAsync(cancellationToken)))
            {
                continue; // done, or a model made after the versions came
            }

            // 1. The version, holding the model's values as stored (copied element by element, so nothing is re-written).
            var version = await versions.Find(Builders<BsonDocument>.Filter.Eq("ModelId", modelId) & Builders<BsonDocument>.Filter.Eq("Number", Number)).FirstOrDefaultAsync(cancellationToken);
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
                    made++;
                    version = document;
                }
                catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
                {
                    version = await versions.Find(Builders<BsonDocument>.Filter.Eq("ModelId", modelId) & Builders<BsonDocument>.Filter.Eq("Number", Number)).FirstAsync(cancellationToken);
                }
            }

            // A version made by a start that stopped half way gets what it lacks; a value it holds already stays its own.
            var held = version.GetValue("Values", new BsonDocument()) as BsonDocument ?? new BsonDocument();
            var lacking = moving.Where(element => !held.Contains(element.Name)).ToArray();
            if (lacking.Length > 0)
            {
                await versions.UpdateOneAsync(
                    Builders<BsonDocument>.Filter.Eq("_id", version["_id"]),
                    Builders<BsonDocument>.Update.Combine(lacking.Select(element => Builders<BsonDocument>.Update.Set($"Values.{element.Name}", element.Value))),
                    cancellationToken: cancellationToken);
            }

            // 2. Every battery of the model without a version runs it, with a line in its software history.
            if (batchIds.Length > 0)
            {
                var line = new SoftwareChange { AtUtc = clock.GetUtcNow().UtcDateTime, To = Number, Changed = true, Who = Who, WhoAs = "system", Note = Note };
                var update = await packs.UpdateManyAsync(
                    withoutVersion,
                    Builders<BatteryPack>.Update.Set(pack => pack.SoftwareVersionId, version["_id"].AsString).Push(pack => pack.SoftwareHistory, line),
                    cancellationToken: cancellationToken);
                given += (int)update.ModifiedCount;
            }

            // 3. Only now the model's Performance values go: its version holds every one of them.
            if (moving.Length > 0)
            {
                await models.UpdateOneAsync(
                    Builders<BsonDocument>.Filter.Eq("_id", modelId),
                    Builders<BsonDocument>.Update.Combine(moving.Select(element => Builders<BsonDocument>.Update.Unset($"Values.{element.Name}"))),
                    cancellationToken: cancellationToken);
                cleared++;
            }
        }

        var result = new SoftwareVersionStepResult(made, given, cleared);
        if (result.Changed)
        {
            await audit.AppendApplicationAuditEventAsync(
                AuditEvent,
                Who,
                "system",
                "one-off",
                Message(made, given, cleared),
                new BsonDocument { ["versions"] = made, ["batteries"] = given, ["models"] = cleared, ["number"] = Number },
                cancellationToken: CancellationToken.None);
            logger?.LogInformation("{Step}", Message(made, given, cleared));
        }

        return result;
    }
}
