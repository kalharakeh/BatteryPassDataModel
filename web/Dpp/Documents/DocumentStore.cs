// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Cryptography;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Services;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace BatteryPassWeb.Dpp.Documents;

/// <summary>One uploaded file for a restricted document attribute of a model, batch or pack (design 4.1).</summary>
public sealed class DppDocument
{
    // Original work of Kassem Al-Harakeh.
    [BsonId]
    public required string Id { get; init; }

    [BsonRepresentation(BsonType.String)]
    public required TargetKind OwnerKind { get; init; }

    public required string OwnerId { get; init; }

    /// <summary>The attribute's v2.0.1 property name, e.g. dismantlingInformation.</summary>
    public required string Property { get; init; }

    public required string FileName { get; init; }

    /// <summary>The type found in the file's own bytes, never the one the uploader claimed.</summary>
    public required string ContentType { get; init; }

    public required long Length { get; init; }

    /// <summary>Lowercase hex SHA-256 of the content.</summary>
    public required string Sha256 { get; init; }

    /// <summary>The GridFS file id.</summary>
    public required string FileId { get; init; }

    public required string Title { get; init; }

    public string? Language { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime UploadedAtUtc { get; init; }

    public required string UploadedBy { get; init; }

    /// <summary>A copy of a demo file made by "Copy as real product data" (decision 70); old records aren't examples.</summary>
    public bool IsExample { get; init; }
}

/// <summary>
/// Keeps uploaded files in GridFS and their records in a collection. A document's bytes are stored once (package DD):
/// records with the same file (same SHA-256 and length) share one stored file, and a stored file is deleted only when
/// no record points to it any more. Pictures have no record and keep a file of their own.
/// </summary>
public sealed class DocumentStore
{
    // Author: Kassem Al-Harakeh.
    public const string Records = "dpp_documents";
    public const string Bucket = "dpp_files";

    /// <summary>
    /// One at a time in this process: storing a document with a shared file, and deleting a record with a file that may
    /// be shared, so that a delete never removes a file another record has just started to use. The gate holds within
    /// one app; the runbook has one app write to a database. Two loads at the same moment may still store the same file
    /// twice; that only costs space.
    /// </summary>
    private static readonly SemaphoreSlim FileGate = new(1, 1);

    private readonly IMongoDatabase? _database;

    public DocumentStore(MongoContext mongoContext)
    {
        ArgumentNullException.ThrowIfNull(mongoContext);
        _database = mongoContext.Database;
    }

    public async Task EnsureIndexesAsync(CancellationToken cancellationToken = default)
    {
        if (_database is null)
        {
            return;
        }

        await Collection().Indexes.CreateOneAsync(
            new CreateIndexModel<DppDocument>(
                Builders<DppDocument>.IndexKeys.Ascending(d => d.OwnerKind).Ascending(d => d.OwnerId).Ascending(d => d.Property),
                new CreateIndexOptions { Name = "owner_property" }),
            cancellationToken: cancellationToken);

        // Finding a stored file with the same bytes (package DD). Not unique: old records keep a file each.
        await Collection().Indexes.CreateOneAsync(
            new CreateIndexModel<DppDocument>(
                Builders<DppDocument>.IndexKeys.Ascending(d => d.Sha256).Ascending(d => d.Length),
                new CreateIndexOptions { Name = "sha256_length" }),
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Stores the bytes as a new file of their own and returns its GridFS id: for a picture, which has no record. A
    /// document is stored with <see cref="InsertWithFileAsync"/>, which shares the bytes.
    /// </summary>
    public async Task<string> UploadFileAsync(string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        var id = await Files().UploadFromBytesAsync(fileName, content, cancellationToken: cancellationToken);
        return id.ToString();
    }

    /// <summary>
    /// Stores a document's record with its file (package DD). When another record already has the same bytes (same
    /// SHA-256 and length) and its stored file is still there, the new record uses that file; otherwise the bytes are
    /// uploaded. <paramref name="recordFor"/> makes the record for a GridFS file id, with the content's SHA-256 and length.
    /// </summary>
    public async Task<DppDocument> InsertWithFileAsync(Func<string, DppDocument> recordFor, string fileName, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordFor);
        ArgumentNullException.ThrowIfNull(content);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(content));
        var length = content.LongLength;
        await FileGate.WaitAsync(cancellationToken);
        try
        {
            var fileId = await SharedFileAsync(sha256, length, cancellationToken) ?? await UploadFileAsync(fileName, content, cancellationToken);
            var document = recordFor(fileId);
            if (document.FileId != fileId || document.Sha256 != sha256 || document.Length != length)
            {
                throw new InvalidOperationException("A document's record must carry its file's id, SHA-256 and length.");
            }

            await InsertAsync(document, cancellationToken);
            return document;
        }
        finally
        {
            FileGate.Release();
        }
    }

    /// <summary>
    /// Stores a record on a file another record already has (a batch that starts from an earlier one): the bytes aren't
    /// stored again. False, and nothing stored, when no record has that file any more.
    /// </summary>
    public async Task<bool> InsertSharingFileAsync(DppDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        await FileGate.WaitAsync(cancellationToken);
        try
        {
            if (!await Collection().Find(d => d.FileId == document.FileId).AnyAsync(cancellationToken))
            {
                return false;
            }

            await InsertAsync(document, cancellationToken);
            return true;
        }
        finally
        {
            FileGate.Release();
        }
    }

    /// <summary>The stored file of a record with these bytes, when it is still there with this length; null otherwise.</summary>
    private async Task<string?> SharedFileAsync(string sha256, long length, CancellationToken cancellationToken)
    {
        var fileIds = await Collection()
            .Find(d => d.Sha256 == sha256 && d.Length == length)
            .Project(d => d.FileId)
            .ToListAsync(cancellationToken);
        foreach (var fileId in fileIds.Distinct(StringComparer.Ordinal))
        {
            if (!ObjectId.TryParse(fileId, out var id))
            {
                continue;
            }

            using var found = await Files().FindAsync(Builders<GridFSFileInfo>.Filter.Eq("_id", id), cancellationToken: cancellationToken);
            if ((await found.FirstOrDefaultAsync(cancellationToken))?.Length == length)
            {
                return fileId;
            }
        }

        return null;
    }

    public Task InsertAsync(DppDocument document, CancellationToken cancellationToken = default) =>
        Collection().InsertOneAsync(document, cancellationToken: cancellationToken);

    public async Task<DppDocument?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        if (_database is null || string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return await Collection().Find(d => d.Id == id).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The documents of one attribute of one record, newest first.</summary>
    public async Task<IReadOnlyList<DppDocument>> ListAsync(TargetKind ownerKind, string ownerId, string property, CancellationToken cancellationToken = default)
    {
        if (_database is null)
        {
            return [];
        }

        return await Collection()
            .Find(d => d.OwnerKind == ownerKind && d.OwnerId == ownerId && d.Property == property)
            .SortByDescending(d => d.UploadedAtUtc)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Every document of one record, oldest first (decision 66 copies them).</summary>
    public async Task<IReadOnlyList<DppDocument>> ListOwnedAsync(TargetKind ownerKind, string ownerId, CancellationToken cancellationToken = default)
    {
        if (_database is null)
        {
            return [];
        }

        return await Collection().Find(d => d.OwnerKind == ownerKind && d.OwnerId == ownerId).SortBy(d => d.UploadedAtUtc).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Deletes these documents, and each stored file no other record uses; those already gone are fine (a removal's finish).
    /// </summary>
    public async Task DeleteManyAsync(IEnumerable<string> documentIds, CancellationToken cancellationToken = default)
    {
        if (_database is null)
        {
            return;
        }

        var ids = documentIds.ToArray();
        await DeleteRecordsAsync(await Collection().Find(d => ids.Contains(d.Id)).ToListAsync(cancellationToken), cancellationToken);
    }

    /// <summary>Deletes every document of a removed record, and each stored file no other record uses.</summary>
    public async Task DeleteOwnedAsync(TargetKind ownerKind, string ownerId, CancellationToken cancellationToken = default)
    {
        if (_database is null)
        {
            return;
        }

        await DeleteRecordsAsync(await Collection().Find(d => d.OwnerKind == ownerKind && d.OwnerId == ownerId).ToListAsync(cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Deletes one document: its record first, so no address opens it any more, then its stored file unless another
    /// record still uses it.
    /// </summary>
    public async Task DeleteAsync(DppDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_database is null)
        {
            return;
        }

        await DeleteRecordsAsync([document], cancellationToken);
    }

    /// <summary>
    /// Deletes a stored file that no document record uses (a picture's, or one a copy made); a file a record still uses
    /// stays, and a file that is already gone is fine.
    /// </summary>
    public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        await FileGate.WaitAsync(cancellationToken);
        try
        {
            await DeleteFileUnlessUsedAsync(fileId, cancellationToken);
        }
        finally
        {
            FileGate.Release();
        }
    }

    private async Task DeleteRecordsAsync(IReadOnlyList<DppDocument> documents, CancellationToken cancellationToken)
    {
        await FileGate.WaitAsync(cancellationToken);
        try
        {
            foreach (var document in documents)
            {
                await Collection().DeleteOneAsync(d => d.Id == document.Id, cancellationToken);
                await DeleteFileUnlessUsedAsync(document.FileId, cancellationToken);
            }
        }
        finally
        {
            FileGate.Release();
        }
    }

    /// <summary>Inside the gate: deletes the stored file only when no document record points to it.</summary>
    private async Task DeleteFileUnlessUsedAsync(string fileId, CancellationToken cancellationToken)
    {
        if (await Collection().Find(d => d.FileId == fileId).AnyAsync(cancellationToken))
        {
            return;
        }

        try
        {
            await Files().DeleteAsync(ObjectId.Parse(fileId), cancellationToken);
        }
        catch (GridFSFileNotFoundException)
        {
            // already gone
        }
    }

    public Task<byte[]> DownloadAsync(DppDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return DownloadFileAsync(document.FileId, cancellationToken);
    }

    /// <summary>A document's stored file as a seekable stream, read from the database as it is sent; the caller disposes it.</summary>
    public async Task<Stream> OpenDownloadStreamAsync(DppDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return await Files().OpenDownloadStreamAsync(ObjectId.Parse(document.FileId), new GridFSDownloadOptions { Seekable = true }, cancellationToken);
    }

    /// <summary>The bytes of a stored file by its id: a document's FileId, or a family picture.</summary>
    public Task<byte[]> DownloadFileAsync(string fileId, CancellationToken cancellationToken = default) =>
        Files().DownloadAsBytesAsync(ObjectId.Parse(fileId), cancellationToken: cancellationToken);

    /// <summary>The name a stored file was given when it was uploaded (a picture has no record of its own); null when it is gone.</summary>
    public async Task<string?> FileNameAsync(string fileId, CancellationToken cancellationToken = default)
    {
        if (_database is null || !ObjectId.TryParse(fileId, out var id))
        {
            return null;
        }

        using var found = await Files().FindAsync(Builders<GridFSFileInfo>.Filter.Eq("_id", id), cancellationToken: cancellationToken);
        return (await found.FirstOrDefaultAsync(cancellationToken))?.Filename;
    }

    private IMongoCollection<DppDocument> Collection() => RequireDatabase().GetCollection<DppDocument>(Records);

    private GridFSBucket Files() => new(RequireDatabase(), new GridFSBucketOptions { BucketName = Bucket });

    private IMongoDatabase RequireDatabase() =>
        _database ?? throw new InvalidOperationException("MongoDB is not configured (MONGODB_URI).");
}
