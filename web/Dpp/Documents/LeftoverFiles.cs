// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Documents;

/// <summary>A stored file that nothing points to any more.</summary>
public sealed record LeftoverFile(string FileId, string FileName, long Length, DateTime UploadedAtUtc);

/// <summary>A document record whose record (a model, batch, site, operator, battery or software version) is gone.</summary>
public sealed record OwnerlessDocument(string DocumentId, string OwnerKind, string OwnerId, string FileName, long Length, DateTime UploadedAtUtc);

/// <summary>What the leftover files report found, and how many files are stored in all.</summary>
public sealed record LeftoverFilesReport(IReadOnlyList<LeftoverFile> Files, IReadOnlyList<OwnerlessDocument> Records, long StoredFiles);

/// <summary>
/// The leftover files report (decision 138, point 5): stored files that no document record, family or model picture,
/// passport version or battery points to, and document records whose record is gone. It only reads; nothing is deleted.
/// A file uploaded a moment ago may not be linked yet, so the date says how old each one is.
/// </summary>
public static class LeftoverFiles
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>The collection each kind of document owner lives in.</summary>
    private static readonly IReadOnlyDictionary<TargetKind, string> Owners = new Dictionary<TargetKind, string>
    {
        [TargetKind.Model] = DppStore.Models,
        [TargetKind.Site] = DppStore.Sites,
        [TargetKind.Batch] = DppStore.Batches,
        [TargetKind.Operator] = DppStore.Operators,
        [TargetKind.Pack] = DppStore.Packs,
        [TargetKind.Version] = DppStore.SoftwareVersions,
    };

    /// <summary>Records that may name a stored file anywhere in them: checked only for files nothing else uses.</summary>
    private static readonly string[] Mentions = [DppStore.Versions, DppStore.Packs, DppStore.RemovedPassports];

    public static async Task<LeftoverFilesReport> FindAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        var files = await database.GetCollection<BsonDocument>($"{DocumentStore.Bucket}.files")
            .Find(FilterDefinition<BsonDocument>.Empty)
            .Project(Builders<BsonDocument>.Projection.Include("filename").Include("length").Include("uploadDate"))
            .ToListAsync(cancellationToken);
        var records = await database.GetCollection<BsonDocument>(DocumentStore.Records)
            .Find(FilterDefinition<BsonDocument>.Empty)
            .ToListAsync(cancellationToken);

        var used = new HashSet<string>(records.Select(record => Text(record, nameof(DppDocument.FileId))), StringComparer.Ordinal);
        foreach (var collection in new[] { DppStore.Families, DppStore.Models })
        {
            foreach (var record in await database.GetCollection<BsonDocument>(collection)
                .Find(Builders<BsonDocument>.Filter.Type(nameof(BatteryFamily.PictureFileId), BsonType.String))
                .Project(Builders<BsonDocument>.Projection.Include(nameof(BatteryFamily.PictureFileId)))
                .ToListAsync(cancellationToken))
            {
                used.Add(Text(record, nameof(BatteryFamily.PictureFileId)));
            }
        }

        var candidates = files.Where(file => !used.Contains(file["_id"].ToString()!)).ToList();
        if (candidates.Count > 0)
        {
            // A passport version or a battery that names a file in any field keeps it (none does today; this is the safe side).
            foreach (var collection in Mentions)
            {
                using var cursor = await database.GetCollection<BsonDocument>(collection).FindAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: cancellationToken);
                while (candidates.Count > 0 && await cursor.MoveNextAsync(cancellationToken))
                {
                    foreach (var text in cursor.Current.Select(document => document.ToJson()))
                    {
                        candidates.RemoveAll(file => text.Contains(file["_id"].ToString()!, StringComparison.Ordinal));
                    }
                }
            }
        }

        var leftovers = candidates
            .Select(file => new LeftoverFile(
                file["_id"].ToString()!,
                Text(file, "filename"),
                file.GetValue("length", 0).ToInt64(),
                file.GetValue("uploadDate", BsonNull.Value) is { IsValidDateTime: true } date ? date.ToUniversalTime() : DateTime.MinValue))
            .OrderBy(file => file.UploadedAtUtc)
            .ToArray();

        var ownerless = new List<OwnerlessDocument>();
        foreach (var group in records.GroupBy(record => Text(record, nameof(DppDocument.OwnerKind))))
        {
            if (!Enum.TryParse<TargetKind>(group.Key, out var kind) || !Owners.TryGetValue(kind, out var collection))
            {
                continue;
            }

            var ownerIds = group.Select(record => Text(record, nameof(DppDocument.OwnerId))).Distinct(StringComparer.Ordinal).ToArray();
            var found = (await database.GetCollection<BsonDocument>(collection)
                    .Find(Builders<BsonDocument>.Filter.In("_id", ownerIds))
                    .Project(Builders<BsonDocument>.Projection.Include("_id"))
                    .ToListAsync(cancellationToken))
                .Select(owner => owner["_id"].ToString()!)
                .ToHashSet(StringComparer.Ordinal);
            ownerless.AddRange(group
                .Where(record => !found.Contains(Text(record, nameof(DppDocument.OwnerId))))
                .Select(record => new OwnerlessDocument(
                    record["_id"].ToString()!,
                    KindWords(kind),
                    Text(record, nameof(DppDocument.OwnerId)),
                    Text(record, nameof(DppDocument.FileName)),
                    record.GetValue(nameof(DppDocument.Length), 0).ToInt64(),
                    record.GetValue(nameof(DppDocument.UploadedAtUtc), BsonNull.Value) is { IsValidDateTime: true } date ? date.ToUniversalTime() : DateTime.MinValue)));
        }

        return new LeftoverFilesReport(leftovers, ownerless.OrderBy(record => record.UploadedAtUtc).ToArray(), files.Count);
    }

    private static string KindWords(TargetKind kind) => kind switch
    {
        TargetKind.Pack => "battery",
        TargetKind.Version => "software version",
        TargetKind.Operator => "economic operator",
        TargetKind.Site => "manufacturing site",
        _ => kind.ToString().ToLowerInvariant(),
    };

    private static string Text(BsonDocument document, string field) => document.GetValue(field, BsonNull.Value) switch
    {
        { IsString: true } text => text.AsString,
        { IsBsonNull: true } => string.Empty,
        var other => other.ToString() ?? string.Empty,
    };
}
