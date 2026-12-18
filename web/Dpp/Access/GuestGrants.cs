// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Access;

/// <summary>
/// One guest access (R13, decision 77): a person outside a customer may read named batteries of that customer until an end
/// date, as the customer's users do. Not a membership: a guest joins no customer and gets no role.
/// </summary>
[BsonIgnoreExtraElements]
public sealed class GuestGrant
{
    // Designed and written by Kassem Al-Harakeh.
    [BsonId]
    public string Id { get; init; } = $"guest-{ObjectId.GenerateNewId()}";

    /// <summary>The customer whose batteries are shared, as stored for a cluster (lower case).</summary>
    public required string ClusterId { get; init; }

    /// <summary>The guest's e-mail address, as stored for an account (lower case).</summary>
    public required string Email { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>The named batteries (their pack IDs); a battery that leaves the customer drops out at once.</summary>
    public List<string> PackIds { get; set; } = [];

    /// <summary>The last day of access, "yyyy-MM-dd"; access stops at midnight after it in Stockholm (<see cref="GuestAccess.IsOpen"/>).</summary>
    public required string EndDate { get; set; }

    public string GrantedBy { get; init; } = string.Empty;

    public DateTime GrantedAt { get; set; }

    public DateTime? ChangedAt { get; set; }

    public string? ChangedBy { get; set; }

    /// <summary>When the admin or the team ended it early; null while it runs or once it simply expired.</summary>
    public DateTime? EndedAt { get; set; }

    public string? EndedBy { get; set; }

    /// <summary>When the app first noticed the end date had passed (the audit line is written then, once).</summary>
    public DateTime? ExpiryNoticedAt { get; set; }

    /// <summary>Given by a demo account: cleared with the demo data (finding R03).</summary>
    public bool IsDemo { get; init; }

    /// <summary>The grant made the guest's account (and sent G5's invitation); false for an existing account.</summary>
    public bool MadeAccount { get; init; }

    /// <summary>
    /// True until it ends early or its expiry is noticed (review N3): the database holds one such grant per person and
    /// customer (<see cref="GuestGrants.OpenIndex"/>).
    /// </summary>
    public bool Running { get; set; } = true;

    [BsonIgnore]
    public DateOnly End => DateOnly.ParseExact(EndDate, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>
/// The guest grants (R13): stored in their own collection, read on every request by <see cref="DppReaders"/>. Ending,
/// expiring and a battery leaving the customer all count at once; nothing runs in the background.
/// </summary>
public sealed class GuestGrants(MongoContext context, DppStore store, ApplicationAuditService audit, TimeProvider clock)
{
    // Designed and written by Kassem Al-Harakeh.
    public const string Collection = "guestGrants";

    public const string GrantedEvent = "guest.access.granted";
    public const string ChangedEvent = "guest.access.changed";
    public const string EndedEvent = "guest.access.ended";
    public const string ExpiredEvent = "guest.access.expired";

    public const string InvitedWords = "Invited, not logged in yet";

    /// <summary>The unique index that keeps one running grant per person and customer (review N3).</summary>
    public const string OpenIndex = "guest_one_open_grant";

    /// <summary>
    /// The grants' indexes (review S3), made at every start with the store's (<see cref="DppStore.EnsureIndexesAsync"/>): the
    /// per-request lookup by address, the customer's list, the hand-over's pull by battery, and one open grant per person
    /// and customer.
    /// </summary>
    public static Task EnsureIndexesAsync(IMongoDatabase database, CancellationToken cancellationToken = default) =>
        database.GetCollection<GuestGrant>(Collection).Indexes.CreateManyAsync(
        [
            new CreateIndexModel<GuestGrant>(Builders<GuestGrant>.IndexKeys.Ascending(grant => grant.Email).Ascending(grant => grant.EndedAt), new CreateIndexOptions { Name = "guest_by_email" }),
            new CreateIndexModel<GuestGrant>(Builders<GuestGrant>.IndexKeys.Ascending(grant => grant.ClusterId), new CreateIndexOptions { Name = "guest_by_customer" }),
            new CreateIndexModel<GuestGrant>(Builders<GuestGrant>.IndexKeys.Ascending(grant => grant.PackIds), new CreateIndexOptions { Name = "guest_by_battery" }),
            new CreateIndexModel<GuestGrant>(
                Builders<GuestGrant>.IndexKeys.Ascending(grant => grant.Email).Ascending(grant => grant.ClusterId),
                new CreateIndexOptions<GuestGrant> { Name = OpenIndex, Unique = true, PartialFilterExpression = Builders<GuestGrant>.Filter.Eq(grant => grant.Running, true) }),
        ], cancellationToken);

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    private IMongoCollection<GuestGrant>? Grants => context.Database?.GetCollection<GuestGrant>(Collection);

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Open: not ended early, and its end date not passed.</summary>
    public bool IsOpen(GuestGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        return grant.EndedAt is null && GuestAccess.IsOpen(grant.End, clock.GetUtcNow());
    }

    /// <summary>
    /// What the person's open grants reach, checked now: each named battery still in the grant's customer. Null when
    /// nothing. A grant found past its end date is noted as expired (once).
    /// </summary>
    public async Task<GuestReach?> ReachForAsync(string email, CancellationToken cancellationToken = default)
    {
        if (Grants is not { } grants || string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        // Review S3: only grants whose last day hasn't passed ("yyyy-MM-dd" sorts as a date), and any past one not yet
        // noticed, so that its expiry is still logged once; each is noticed here and then left out.
        var normalized = ClusterRepository.NormalizeEmail(email);
        var filter = Builders<GuestGrant>.Filter;
        var found = await grants.Find(filter.And(
                filter.Eq(grant => grant.Email, normalized),
                filter.Eq(grant => grant.EndedAt, null),
                filter.Or(filter.Gte(grant => grant.EndDate, TodayText()), filter.Eq(grant => grant.ExpiryNoticedAt, null))))
            .ToListAsync(cancellationToken);
        var packs = new Dictionary<string, string>(StringComparer.Ordinal);
        var batches = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var models = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var grant in found)
        {
            if (!IsOpen(grant))
            {
                await NoticeExpiredAsync(grant, cancellationToken);
                continue;
            }

            foreach (var packId in grant.PackIds)
            {
                // Checked here too, not only when the battery moves: a battery outside the grant's customer is never reached.
                if (await store.GetAsync<BatteryPack>(packId, cancellationToken) is not { ClusterId: { } cluster } pack
                    || ClusterRepository.NormalizeClusterId(cluster) != grant.ClusterId)
                {
                    continue;
                }

                packs[packId] = grant.ClusterId;
                Add(batches, pack.BatchId, grant.ClusterId);
                if (await store.GetAsync<ProductionBatch>(pack.BatchId, cancellationToken) is { } batch)
                {
                    Add(models, batch.ModelId, grant.ClusterId);
                }
            }
        }

        return packs.Count == 0
            ? null
            : new GuestReach(
                packs,
                batches.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<string>)pair.Value, StringComparer.Ordinal),
                models.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<string>)pair.Value, StringComparer.Ordinal));

        static void Add(Dictionary<string, HashSet<string>> map, string key, string cluster)
        {
            if (!map.TryGetValue(key, out var set))
            {
                map[key] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            set.Add(cluster);
        }
    }

    /// <summary>The grants on these customers (every customer for null: the team), newest first, whatever their state.</summary>
    public async Task<IReadOnlyList<GuestGrant>> ListAsync(IReadOnlySet<string>? clusterIds, CancellationToken cancellationToken = default)
    {
        if (Grants is not { } grants)
        {
            return [];
        }

        var filter = clusterIds is null
            ? Builders<GuestGrant>.Filter.Empty
            : Builders<GuestGrant>.Filter.In(grant => grant.ClusterId, clusterIds.Select(ClusterRepository.NormalizeClusterId).ToArray());
        var list = await grants.Find(filter).SortByDescending(grant => grant.GrantedAt).ToListAsync(cancellationToken);
        foreach (var grant in list.Where(grant => grant.EndedAt is null && grant.ExpiryNoticedAt is null && !IsOpen(grant)))
        {
            await NoticeExpiredAsync(grant, cancellationToken);
        }

        return list;
    }

    public async Task<GuestGrant?> GetAsync(string? id, CancellationToken cancellationToken = default) =>
        Grants is not { } grants || string.IsNullOrWhiteSpace(id) ? null : await grants.Find(grant => grant.Id == id).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The person's open grant on this customer, if any.</summary>
    public async Task<GuestGrant?> OpenForAsync(string email, string clusterId, CancellationToken cancellationToken = default)
    {
        if (Grants is not { } grants)
        {
            return null;
        }

        var normalizedEmail = ClusterRepository.NormalizeEmail(email);
        var normalizedCluster = ClusterRepository.NormalizeClusterId(clusterId);
        var found = await grants.Find(grant => grant.Email == normalizedEmail && grant.ClusterId == normalizedCluster && grant.EndedAt == null).ToListAsync(cancellationToken);
        return found.FirstOrDefault(IsOpen);
    }

    /// <summary>
    /// Stores a new grant, with its audit line. False when the person already has a running grant on the customer: the
    /// database keeps one (review N3). An earlier one past its last day is noticed as expired first, so it doesn't count.
    /// </summary>
    public async Task<bool> AddAsync(GuestGrant grant, string who, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (Grants is not { } grants)
        {
            return false;
        }

        var email = grant.Email;
        var cluster = grant.ClusterId;
        foreach (var running in await grants.Find(stored => stored.Email == email && stored.ClusterId == cluster && stored.Running).ToListAsync(cancellationToken))
        {
            if (!IsOpen(running))
            {
                await NoticeExpiredAsync(running, cancellationToken);
            }
        }

        grant.GrantedAt = clock.GetUtcNow().UtcDateTime;
        grant.Running = true;
        try
        {
            await grants.InsertOneAsync(grant, cancellationToken: cancellationToken);
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }

        await LogAsync(GrantedEvent, who, grant, $"Guest access given to {grant.Email}: {Count(grant.PackIds.Count)} until {Day(grant.End)}.", cancellationToken);
        return true;
    }

    /// <summary>A new end date and batteries for an open grant; false when it is no longer open.</summary>
    public async Task<bool> ChangeAsync(GuestGrant grant, DateOnly endDate, IReadOnlyList<string> packIds, string who, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (Grants is not { } grants || !IsOpen(grant))
        {
            return false;
        }

        // Review N2: the write itself refuses a grant ended, noticed as expired or past its last day meanwhile.
        var now = clock.GetUtcNow().UtcDateTime;
        var today = TodayText();
        var changed = await grants.UpdateOneAsync(
            Builders<GuestGrant>.Filter.And(
                Builders<GuestGrant>.Filter.Eq(stored => stored.Id, grant.Id),
                Builders<GuestGrant>.Filter.Eq(stored => stored.EndedAt, null),
                Builders<GuestGrant>.Filter.Eq(stored => stored.ExpiryNoticedAt, null),
                Builders<GuestGrant>.Filter.Eq(stored => stored.Running, true),
                Builders<GuestGrant>.Filter.Gte(stored => stored.EndDate, today)),
            Builders<GuestGrant>.Update
                .Set(stored => stored.EndDate, endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Set(stored => stored.PackIds, packIds.ToList())
                .Set(stored => stored.ChangedAt, now)
                .Set(stored => stored.ChangedBy, who),
            cancellationToken: cancellationToken);
        if (changed.MatchedCount == 0)
        {
            return false;
        }

        grant.EndDate = endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        grant.PackIds = packIds.ToList();
        await LogAsync(ChangedEvent, who, grant, $"Guest access of {grant.Email} changed: {Count(packIds.Count)} until {Day(endDate)}.", cancellationToken);
        return true;
    }

    /// <summary>Ends an open grant now; false when it had already ended.</summary>
    public async Task<bool> EndAsync(GuestGrant grant, string who, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (Grants is not { } grants || !IsOpen(grant))
        {
            return false;
        }

        var ended = await grants.UpdateOneAsync(
            stored => stored.Id == grant.Id && stored.EndedAt == null,
            Builders<GuestGrant>.Update.Set(stored => stored.EndedAt, clock.GetUtcNow().UtcDateTime).Set(stored => stored.EndedBy, who).Set(stored => stored.Running, false),
            cancellationToken: cancellationToken);
        if (ended.ModifiedCount == 0)
        {
            return false;
        }

        await LogAsync(EndedEvent, who, grant, $"Guest access of {grant.Email} ended early.", cancellationToken);
        return true;
    }

    /// <summary>The grant's state on the users page: "Active until …", "Invited, not logged in yet" or "Ended on …".</summary>
    public string StateWords(GuestGrant grant, BsonDocument? account)
    {
        ArgumentNullException.ThrowIfNull(grant);
        if (grant.EndedAt is { } ended)
        {
            return $"Ended on {Day(GuestAccess.Today(new DateTimeOffset(DateTime.SpecifyKind(ended, DateTimeKind.Utc))))}";
        }

        if (!IsOpen(grant))
        {
            return $"Ended on {Day(grant.End)}";
        }

        return Invitations.IsOpen(account) ? InvitedWords : $"Active until {Day(grant.End)}";
    }

    public static string Day(DateOnly date) => date.ToString("d MMM yyyy", English);

    private string TodayText() => GuestAccess.Today(clock.GetUtcNow()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Count(int batteries) => batteries == 1 ? "1 battery" : $"{batteries} batteries";

    /// <summary>The expiry's audit line, written by whichever read first finds the end date passed (once, even with reads at the same time).</summary>
    private async Task NoticeExpiredAsync(GuestGrant grant, CancellationToken cancellationToken)
    {
        if (Grants is not { } grants || grant.ExpiryNoticedAt is not null)
        {
            return;
        }

        var noticed = await grants.UpdateOneAsync(
            stored => stored.Id == grant.Id && stored.EndedAt == null && stored.ExpiryNoticedAt == null,
            Builders<GuestGrant>.Update.Set(stored => stored.ExpiryNoticedAt, clock.GetUtcNow().UtcDateTime).Set(stored => stored.Running, false),
            cancellationToken: cancellationToken);
        if (noticed.ModifiedCount == 1)
        {
            grant.ExpiryNoticedAt = clock.GetUtcNow().UtcDateTime;
            await LogAsync(ExpiredEvent, "system", grant, $"Guest access of {grant.Email} ended on {Day(grant.End)}.", cancellationToken);
        }
    }

    private Task LogAsync(string eventType, string who, GuestGrant grant, string message, CancellationToken cancellationToken) =>
        audit.AppendApplicationAuditEventAsync(
            eventType,
            who,
            who == "system" ? "system" : "guestAccess",
            "guest-access",
            message,
            new BsonDocument
            {
                ["grantId"] = grant.Id,
                ["email"] = grant.Email,
                ["clusterId"] = grant.ClusterId,
                ["packIds"] = new BsonArray(grant.PackIds),
                ["endDate"] = grant.EndDate,
            },
            "guestAccess",
            grant.Id,
            cancellationToken: cancellationToken);
}
