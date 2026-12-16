// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Services;

public sealed class ClusterRepository
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    private readonly MongoContext _mongoContext;
    private readonly ILogger<ClusterRepository>? _logger;

    /// <summary>
    /// Compares addresses without regard to capitals (finding U28): new writers store them in lower case, but an older
    /// one may not have, and no index forces it.
    /// </summary>
    /// <summary>The cluster a cluster admin made the account in (finding R19); the team's accounts have none.</summary>
    public const string CreatedInClusterField = "createdInCluster";

    /// <summary>
    /// The customers that ever gave the account guest access (R13, review B1): ties to those customers, never removed, so
    /// that only an admin of every one of them may change the account's name or password (<see cref="AccessControlService.ClusterAdminMayChangeNameAndPassword"/>).
    /// </summary>
    public const string GuestOfField = "guestOfClusters";

    /// <summary>The customers whose guest the account is or was (<see cref="GuestOfField"/>).</summary>
    public static IReadOnlyList<string> GuestOf(BsonDocument? user) =>
        user?.GetValue(GuestOfField, new BsonArray()) is BsonArray clusters
            ? clusters.Where(cluster => cluster.IsString).Select(cluster => cluster.AsString).ToList()
            : [];

    /// <summary>The demo data's mark on accounts, clusters, memberships and tokens (decision 32).</summary>
    public const string DemoMark = "isDemo";

    /// <summary>Whether a record carries the demo data's mark.</summary>
    public static bool IsDemo(BsonDocument? record) =>
        record?.GetValue(DemoMark, false) is { IsBoolean: true, AsBoolean: true };

    /// <summary>The clusters the demo data made (finding R03).</summary>
    public async Task<IReadOnlySet<string>> DemoClusterIdsAsync(CancellationToken cancellationToken = default) =>
        _mongoContext.Database == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : (await _mongoContext.Database.GetCollection<BsonDocument>("clusters")
                .Find(Builders<BsonDocument>.Filter.Eq(DemoMark, true))
                .ToListAsync(cancellationToken))
                .Select(cluster => NormalizeClusterId(BsonHelpers.GetString(cluster, "clusterId")))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static readonly Collation IgnoreCase = new("en", strength: CollationStrength.Secondary);

    public ClusterRepository(MongoContext mongoContext, ILogger<ClusterRepository>? logger = null)
    {
        _mongoContext = mongoContext;
        _logger = logger;
    }

    /// <summary>An address as the app writes it: no outer spaces, lower case.</summary>
    public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// The account with this address whatever its capitals and outer spaces (finding U28): the address exactly as typed
    /// first (so two old accounts that differ only in capitals each still sign in as before), then in lower case, as the
    /// app stores it, then one stored with other capitals. Every account look-up goes through here, sign-in included.
    /// </summary>
    public static async Task<BsonDocument?> FindUserAsync(IMongoDatabase database, string? email, CancellationToken cancellationToken = default)
    {
        var typed = (email ?? string.Empty).Trim();
        var normalizedEmail = NormalizeEmail(email);
        if (normalizedEmail.Length == 0)
        {
            return null;
        }

        var users = database.GetCollection<BsonDocument>("users");
        if (typed != normalizedEmail
            && await users.Find(Builders<BsonDocument>.Filter.Eq("email", typed)).FirstOrDefaultAsync(cancellationToken) is { } asTyped)
        {
            return asTyped;
        }

        return await users.Find(Builders<BsonDocument>.Filter.Eq("email", normalizedEmail)).FirstOrDefaultAsync(cancellationToken)
            ?? await users.Find(Builders<BsonDocument>.Filter.Eq("email", normalizedEmail), new FindOptions { Collation = IgnoreCase })
                .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The memberships of this address, whatever the capitals they were stored with (finding U28).</summary>
    public static FilterDefinition<BsonDocument> MembershipsOf(string? email) =>
        Builders<BsonDocument>.Filter.Eq("email", NormalizeEmail(email));

    public async Task EnsureIndexesAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("clusters").Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("clusterId"),
                new CreateIndexOptions { Unique = true }),
            cancellationToken: cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships").Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                Builders<BsonDocument>.IndexKeys.Ascending("email").Ascending("clusterId"),
                new CreateIndexOptions { Unique = true }),
            cancellationToken: cancellationToken);
        await SignInAttempts.EnsureIndexesAsync(_mongoContext.Database, cancellationToken);
    }

    /// <summary>The unique index on <c>users.email</c> that ignores capitals (decision 138, point 5).</summary>
    public const string UniqueEmailIndex = "email_unique_ignoring_capitals";

    /// <summary>The start of the warning when two or more accounts share an address; the addresses follow.</summary>
    public const string DuplicateEmailsWarning = "Two or more accounts share an e-mail address, so the app can't make addresses unique yet";

    /// <summary>What to do about a shared address, in the warning and in tools/CheckDuplicateEmails (CL review): never the Users page.</summary>
    public const string DuplicateEmailsAdvice = "Each account still signs in as before. Don't delete either account on the Users page and don't change either address: both steps work by address, so they would also remove or move the other account's access. Tell the manager, who will give a backed-up step that works by account id";

    /// <summary>The start's warning when the database refuses the index for another reason than shared addresses.</summary>
    public const string UniqueIndexRefusedWarning = "The database refused the unique index on account addresses, so addresses aren't unique yet";

    /// <summary>An address that two or more accounts share, in the app's form, with each account's address as stored.</summary>
    public sealed record DuplicateEmail(string Address, IReadOnlyList<string> AsStored);

    /// <summary>
    /// One account per address (decision 138, point 5): a unique index on <c>users.email</c> that ignores capitals, as the
    /// app compares addresses. Accounts without an address don't count. When the database already holds two accounts with
    /// one address (capitals and outer spaces aside), nothing changes: the app logs one warning that names the addresses
    /// (no passwords, no tokens), makes no index, and each account still signs in as before. Made once, at start
    /// (<see cref="ExternalApiInitializer"/>). Returns whether the index is in place.
    /// </summary>
    public async Task<bool> EnsureUniqueEmailsAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database is not { } database)
        {
            return false;
        }

        if (await FindDuplicateEmailsAsync(database, cancellationToken) is { Count: > 0 } duplicates)
        {
            _logger?.LogWarning(
                "{Warning}: {Addresses}. {Advice}. tools/CheckDuplicateEmails lists them.",
                DuplicateEmailsWarning,
                string.Join(", ", duplicates.Select(duplicate => $"{duplicate.Address} ({duplicate.AsStored.Count} accounts)")),
                DuplicateEmailsAdvice);
            return false;
        }

        try
        {
            await database.GetCollection<BsonDocument>("users").Indexes.CreateOneAsync(
                new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("email"),
                    new CreateIndexOptions<BsonDocument>
                    {
                        Name = UniqueEmailIndex,
                        Unique = true,
                        Collation = IgnoreCase,
                        PartialFilterExpression = Builders<BsonDocument>.Filter.Type("email", BsonType.String),
                    }),
                cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoCommandException exception)
        {
            // An account made between the look and the index, or an index of the same name made otherwise: the app starts all the same.
            _logger?.LogWarning("{Warning} ({Reason}). The app goes on and each account still signs in; tell the manager. tools/CheckDuplicateEmails lists any shared address.", UniqueIndexRefusedWarning, exception.CodeName);
            return false;
        }
    }

    /// <summary>
    /// The addresses two or more accounts share, capitals and outer spaces aside (the app's own comparison, U28), each with
    /// the accounts' addresses as stored. Only reads. Used by the start and by tools/CheckDuplicateEmails.
    /// </summary>
    public static async Task<IReadOnlyList<DuplicateEmail>> FindDuplicateEmailsAsync(IMongoDatabase database, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        var groups = await database.GetCollection<BsonDocument>("users")
            .Aggregate(new AggregateOptions { Collation = IgnoreCase })
            .Match(Builders<BsonDocument>.Filter.Type("email", BsonType.String))
            .Group(new BsonDocument
            {
                ["_id"] = new BsonDocument("$trim", new BsonDocument("input", "$email")),
                ["count"] = new BsonDocument("$sum", 1),
                ["emails"] = new BsonDocument("$push", "$email"),
            })
            .Match(Builders<BsonDocument>.Filter.Gt("count", 1))
            .ToListAsync(cancellationToken);
        return groups
            .Select(group => new DuplicateEmail(
                NormalizeEmail(group["_id"].AsString),
                group["emails"].AsBsonArray.Select(email => email.AsString).Order(StringComparer.Ordinal).ToArray()))
            .OrderBy(duplicate => duplicate.Address, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Whether a write was refused because another account has the address (the unique index above).</summary>
    public static bool IsAddressTaken(MongoWriteException exception) =>
        exception.WriteError?.Category == ServerErrorCategory.DuplicateKey;

    public async Task<IReadOnlyList<BsonDocument>> ListClustersAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return [];
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("clusters")
            .Find(Builders<BsonDocument>.Filter.Empty)
            .SortBy(cluster => cluster["name"])
            .ToListAsync(cancellationToken);
    }

    public async Task<BsonDocument?> GetClusterByIdAsync(string clusterId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return null;
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("clusters")
            .Find(Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BsonDocument>> ListClusterMembershipsAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return [];
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships")
            .Find(Builders<BsonDocument>.Filter.Empty)
            .SortBy(membership => membership["email"])
            .ThenBy(membership => membership["clusterId"])
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BsonDocument>> GetClusterMembershipsForUserAsync(string email, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return [];
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships")
            .Find(MembershipsOf(email), new FindOptions { Collation = IgnoreCase })
            .SortBy(membership => membership["clusterId"])
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BsonDocument>> ListUsersAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return [];
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("users")
            .Find(Builders<BsonDocument>.Filter.Empty)
            .Project(Builders<BsonDocument>.Projection.Exclude("passwordHash"))
            .SortBy(user => user["email"])
            .ToListAsync(cancellationToken);
    }

    public async Task<BsonDocument?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        return await FindUserAsync(_mongoContext.Database, email, cancellationToken);
    }

    public async Task<long> CountMembershipsByClusterAsync(string clusterId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return 0;
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships")
            .CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)), cancellationToken: cancellationToken);
    }

    /// <returns>False, and nothing written, when another account has the address in other capitals (the unique index).</returns>
    public async Task<bool> UpsertUserAsync(
        string email,
        string name,
        IReadOnlyList<string> roles,
        string? passwordHash = null,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow.ToString("O");
        var normalizedRoles = roles
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalizedRoles.Count == 0)
        {
            normalizedRoles.Add(AccessControlService.RoleNormalUser);
        }

        var updates = new List<UpdateDefinition<BsonDocument>>
        {
            Builders<BsonDocument>.Update.SetOnInsert("email", normalizedEmail),
            Builders<BsonDocument>.Update.Set("name", string.IsNullOrWhiteSpace(name) ? normalizedEmail : name.Trim()),
            Builders<BsonDocument>.Update.Set("roles", new BsonArray(normalizedRoles)),
            Builders<BsonDocument>.Update.Set("updatedAt", now),
            Builders<BsonDocument>.Update.SetOnInsert("createdAt", now)
        };

        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            updates.Add(Builders<BsonDocument>.Update.Set("passwordHash", passwordHash));
            updates.Add(Invitations.Close()); // a password set for the account ends its open invitation (G5a)
        }

        // An account stored with capitals is updated where it is, so no second one is made (finding U28).
        try
        {
            await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
                await UserFilterAsync(normalizedEmail, cancellationToken),
                Builders<BsonDocument>.Update.Combine(updates),
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
        }
        catch (MongoWriteException exception) when (IsAddressTaken(exception))
        {
            return false; // another account was made with this address a moment ago
        }

        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            await PasswordSetAsync(normalizedEmail, cancellationToken);
        }

        return true;
    }

    /// <summary>
    /// A new password clears the account's count of wrong passwords and its lock (finding W4), and closes every one-time
    /// password of the account that works or whose mail is waiting (G5 review): a password set in any way ends them.
    /// </summary>
    private async Task PasswordSetAsync(string email, CancellationToken cancellationToken)
    {
        if (_mongoContext.Database != null)
        {
            await AuthService.CloseOneTimePasswordsAsync(_mongoContext.Database, email, DateTime.UtcNow.ToString("O"), cancellationToken: cancellationToken);
            await AuthService.ClearSignInCountsAsync(_mongoContext.Database, email, cancellationToken);
        }
    }

    /// <summary>
    /// A cluster admin's new account: a member with this password, marked with the cluster it was made in, so that cluster's
    /// admins may later change its name and password (finding R19). Only ever inserts: an account that exists meanwhile is
    /// left as it is.
    /// </summary>
    /// <returns>Whether this call made the account (an invitation goes only to an account it made, G5a).</returns>
    public async Task<bool> CreateAccountInClusterAsync(string email, string name, string passwordHash, string clusterId, CancellationToken cancellationToken = default, bool isDemo = false)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId))
        {
            return false;
        }

        var normalizedEmail = NormalizeEmail(email);
        var now = DateTime.UtcNow.ToString("O");
        try
        {
            var result = await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("email", normalizedEmail),
                Builders<BsonDocument>.Update
                    .SetOnInsert("email", normalizedEmail)
                    .SetOnInsert("name", string.IsNullOrWhiteSpace(name) ? normalizedEmail : name.Trim())
                    .SetOnInsert("roles", new BsonArray { AccessControlService.RoleNormalUser })
                    .SetOnInsert("passwordHash", passwordHash)
                    .SetOnInsert(CreatedInClusterField, NormalizeClusterId(clusterId))
                    .SetOnInsert(DemoMark, isDemo)
                    .SetOnInsert("createdAt", now)
                    .SetOnInsert("updatedAt", now),
                new UpdateOptions { IsUpsert = true, Collation = IgnoreCase },
                cancellationToken);
            return result.UpsertedId is not null;
        }
        catch (MongoWriteException exception) when (IsAddressTaken(exception))
        {
            return false; // made a moment ago by someone else: it only joins, as an existing account does
        }
    }

    /// <summary>
    /// A guest's new account (R13): no customer and no role, tied to the granting customer (<see cref="GuestOfField"/>). Marked
    /// as made in that customer only when its admin made it; an account the team's grant made carries no mark (R19), as the
    /// team's other accounts. Only ever inserts.
    /// </summary>
    /// <returns>Whether this call made the account.</returns>
    public async Task<bool> CreateGuestAccountAsync(string email, string name, string clusterId, bool madeByTheCustomersAdmin, bool isDemo, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId))
        {
            return false;
        }

        var normalizedEmail = NormalizeEmail(email);
        var now = DateTime.UtcNow.ToString("O");
        var update = Builders<BsonDocument>.Update
            .SetOnInsert("email", normalizedEmail)
            .SetOnInsert("name", string.IsNullOrWhiteSpace(name) ? normalizedEmail : name.Trim())
            .SetOnInsert("roles", new BsonArray { AccessControlService.RoleNormalUser })
            .SetOnInsert("passwordHash", string.Empty)
            .SetOnInsert(GuestOfField, new BsonArray { NormalizeClusterId(clusterId) })
            .SetOnInsert(DemoMark, isDemo)
            .SetOnInsert("createdAt", now)
            .SetOnInsert("updatedAt", now);
        if (madeByTheCustomersAdmin)
        {
            update = update.SetOnInsert(CreatedInClusterField, NormalizeClusterId(clusterId));
        }

        try
        {
            var result = await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("email", normalizedEmail), update, new UpdateOptions { IsUpsert = true, Collation = IgnoreCase }, cancellationToken);
            return result.UpsertedId is not null;
        }
        catch (MongoWriteException exception) when (IsAddressTaken(exception))
        {
            return false; // made a moment ago by someone else
        }
    }

    /// <summary>Ties an existing account to a customer that gives it guest access (<see cref="GuestOfField"/>), before the grant is stored.</summary>
    public async Task MarkGuestOfAsync(string email, string clusterId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId))
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            await UserFilterAsync(email, cancellationToken),
            Builders<BsonDocument>.Update.AddToSet(GuestOfField, NormalizeClusterId(clusterId)),
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// A cluster admin's name or password change, written only while the rule of finding R19 still holds for the stored
    /// account: it carries the mark of one of <paramref name="administeredClusterIds"/> and has no role across the app.
    /// The update's own filter says so, so a save in flight when the team gives the account a role changes nothing.
    /// <paramref name="removePassword"/> removes the account's own password before a temporary one is set (decision 144).
    /// Returns whether it was written.
    /// </summary>
    public async Task<bool> ChangeIfAClusterAdminMayAsync(
        string email,
        IReadOnlySet<string> administeredClusterIds,
        string? name,
        string? passwordHash,
        CancellationToken cancellationToken = default,
        bool removePassword = false)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || administeredClusterIds.Count == 0
            || (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(passwordHash) && !removePassword))
        {
            return false;
        }

        var notAppWide = new BsonArray { AccessControlService.RoleNormalUser, "viewer", AccessControlService.RoleClusterAdmin };
        var filter = Builders<BsonDocument>.Filter.And(
            await UserFilterAsync(email, cancellationToken),
            Builders<BsonDocument>.Filter.In(CreatedInClusterField, administeredClusterIds.Select(NormalizeClusterId)),
            new BsonDocumentFilterDefinition<BsonDocument>(new BsonDocument(
                "roles", new BsonDocument("$not", new BsonDocument("$elemMatch", new BsonDocument("$nin", notAppWide))))),
            // Review B1: a guest of a customer the admin doesn't run is tied to it, open grant or ended.
            new BsonDocumentFilterDefinition<BsonDocument>(new BsonDocument(
                GuestOfField, new BsonDocument("$not", new BsonDocument("$elemMatch", new BsonDocument("$nin", new BsonArray(administeredClusterIds.Select(NormalizeClusterId))))))));
        var updates = new List<UpdateDefinition<BsonDocument>> { Builders<BsonDocument>.Update.Set("updatedAt", DateTime.UtcNow.ToString("O")) };
        if (!string.IsNullOrWhiteSpace(name))
        {
            updates.Add(Builders<BsonDocument>.Update.Set("name", name.Trim()));
        }

        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            updates.Add(Builders<BsonDocument>.Update.Set("passwordHash", passwordHash));
            updates.Add(Invitations.Close()); // a password set for the account ends its open invitation (G5a)
        }
        else if (removePassword)
        {
            updates.Add(Builders<BsonDocument>.Update.Set("passwordHash", string.Empty));
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            filter, Builders<BsonDocument>.Update.Combine(updates), cancellationToken: cancellationToken);
        if (result.MatchedCount > 0 && (!string.IsNullOrWhiteSpace(passwordHash) || removePassword))
        {
            await PasswordSetAsync(email, cancellationToken);
        }

        return result.MatchedCount > 0;
    }

    public async Task UpdateUserProfileAsync(
        string email,
        string name,
        string? passwordHash = null,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var updates = new List<UpdateDefinition<BsonDocument>>
        {
            Builders<BsonDocument>.Update.Set("name", string.IsNullOrWhiteSpace(name) ? normalizedEmail : name.Trim()),
            Builders<BsonDocument>.Update.Set("updatedAt", DateTime.UtcNow.ToString("O"))
        };
        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            updates.Add(Builders<BsonDocument>.Update.Set("passwordHash", passwordHash));
            updates.Add(Invitations.Close()); // a password set for the account ends its open invitation (G5a)
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            await UserFilterAsync(email, cancellationToken),
            Builders<BsonDocument>.Update.Combine(updates),
            cancellationToken: cancellationToken);
        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            await PasswordSetAsync(email, cancellationToken);
        }
    }

    /// <summary>The stored account by its id when it exists (whatever its capitals), else the lower-case address.</summary>
    private async Task<FilterDefinition<BsonDocument>> UserFilterAsync(string email, CancellationToken cancellationToken) =>
        await FindUserAsync(_mongoContext.Database!, email, cancellationToken) is { } user
            ? Builders<BsonDocument>.Filter.Eq("_id", user["_id"])
            : Builders<BsonDocument>.Filter.Eq("email", NormalizeEmail(email));

    /// <summary>
    /// Removes the account's own password before an admin sets a temporary one (decision 144): the old password stops
    /// working, every session signed in with it ends, older one-time passwords close and the account's locks clear. An open
    /// invitation stays open. Returns whether the account exists.
    /// </summary>
    public async Task<bool> RemovePasswordAsync(string email, CancellationToken cancellationToken = default)
    {
        // Kassem Al-Harakeh: the only reset is the one an admin makes.
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            await UserFilterAsync(email, cancellationToken),
            Builders<BsonDocument>.Update
                .Set("passwordHash", string.Empty)
                .Set("updatedAt", DateTime.UtcNow.ToString("O")),
            cancellationToken: cancellationToken);
        if (result.MatchedCount == 0)
        {
            return false;
        }

        await PasswordSetAsync(email, cancellationToken);
        return true;
    }

    public async Task SetPasswordHashAsync(string email, string passwordHash, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(passwordHash))
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            await UserFilterAsync(email, cancellationToken),
            Builders<BsonDocument>.Update.Combine(
                Builders<BsonDocument>.Update
                    .Set("passwordHash", passwordHash)
                    .Set("updatedAt", DateTime.UtcNow.ToString("O")),
                Invitations.Close()), // a password set for the account ends its open invitation (G5a)
            cancellationToken: cancellationToken);
        await PasswordSetAsync(email, cancellationToken);
    }

    /// <returns>
    /// False, and nothing changed, when another account has the new address, whatever its capitals: the unique index refuses
    /// it, or, on a database where duplicates kept the index away, the look-up before the write.
    /// </returns>
    public async Task<bool> UpdateUserEmailAsync(string currentEmail, string newEmail, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(currentEmail) || string.IsNullOrWhiteSpace(newEmail))
        {
            return false;
        }

        var current = currentEmail.Trim().ToLowerInvariant();
        var next = newEmail.Trim().ToLowerInvariant();
        if (current.Equals(next, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var account = await FindUserAsync(_mongoContext.Database, currentEmail, cancellationToken);
        if (await FindUserAsync(_mongoContext.Database, next, cancellationToken) is { } owner
            && (account is null || owner["_id"] != account["_id"]))
        {
            return false;
        }

        var now = DateTime.UtcNow.ToString("O");
        try
        {
            await _mongoContext.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
                await UserFilterAsync(currentEmail, cancellationToken),
                Builders<BsonDocument>.Update
                    .Set("email", next)
                    .Set("updatedAt", now),
                cancellationToken: cancellationToken);
        }
        catch (MongoWriteException exception) when (IsAddressTaken(exception))
        {
            return false;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships").UpdateManyAsync(
            MembershipsOf(current),
            Builders<BsonDocument>.Update
                .Set("email", next)
                .Set("updatedAt", now),
            new UpdateOptions { Collation = IgnoreCase },
            cancellationToken);
        return true;
    }

    public async Task UpsertClusterAsync(string clusterId, string name, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId) || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var normalizedClusterId = NormalizeClusterId(clusterId);
        var now = DateTime.UtcNow.ToString("O");
        await _mongoContext.Database.GetCollection<BsonDocument>("clusters").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("clusterId", normalizedClusterId),
            Builders<BsonDocument>.Update
                .Set("clusterId", normalizedClusterId)
                .Set("name", name)
                .Set("updatedAt", now)
                .SetOnInsert("createdAt", now),
            new UpdateOptions { IsUpsert = true },
            cancellationToken);
    }

    public async Task UpdateClusterNameAsync(string clusterId, string name, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId) || string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var normalizedClusterId = NormalizeClusterId(clusterId);
        var now = DateTime.UtcNow.ToString("O");
        await _mongoContext.Database.GetCollection<BsonDocument>("clusters").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("clusterId", normalizedClusterId),
            Builders<BsonDocument>.Update
                .Set("name", name)
                .Set("updatedAt", now),
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Records the cluster's written authorisation to update passport data (finding R20): the date it was given, who
    /// recorded it and when. False when there is no such cluster.
    /// </summary>
    public async Task<bool> SetWrittenAuthorisationAsync(string clusterId, DateOnly on, string by, DateTime atUtc, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return false;
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("clusters").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)),
            Builders<BsonDocument>.Update
                .Set(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.Field, new BsonDocument
                {
                    ["on"] = on.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    ["by"] = by,
                    ["at"] = atUtc,
                })
                .Unset(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.TakenAwayField)
                .Set("updatedAt", atUtc.ToString("O")),
            cancellationToken: cancellationToken);
        return result.MatchedCount > 0;
    }

    /// <summary>Takes the cluster's written authorisation away (finding R20). False when it had none.</summary>
    /// <param name="takenAwayBy">The team member who took it away: noted, so a demo seed doesn't put it back (round three).</param>
    public async Task<bool> RemoveWrittenAuthorisationAsync(string clusterId, DateTime atUtc, CancellationToken cancellationToken = default, string? takenAwayBy = null)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return false;
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("clusters").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)) & Builders<BsonDocument>.Filter.Exists(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.Field),
            takenAwayBy is null
                ? Builders<BsonDocument>.Update.Unset(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.Field).Set("updatedAt", atUtc.ToString("O"))
                : Builders<BsonDocument>.Update
                    .Unset(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.Field)
                    .Set(BatteryPassWeb.Dpp.Access.WrittenAuthorisation.TakenAwayField, new BsonDocument { ["by"] = takenAwayBy, ["at"] = atUtc })
                    .Set("updatedAt", atUtc.ToString("O")),
            cancellationToken: cancellationToken);
        return result.ModifiedCount > 0;
    }

    public async Task DeleteClusterAsync(string clusterId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("clusters")
            .DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)), cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships")
            .DeleteManyAsync(Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId)), cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>(BatteryPassWeb.Dpp.Access.GuestGrants.Collection) // R13: its guests' grants go with it
            .DeleteManyAsync(Builders<BsonDocument>.Filter.Eq("ClusterId", NormalizeClusterId(clusterId)), cancellationToken);
    }

    public async Task UpsertClusterMembershipAsync(string email, string clusterId, string role, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId))
        {
            return;
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var normalizedClusterId = NormalizeClusterId(clusterId);
        var normalizedRole = NormalizeClusterMembershipRole(role);
        var now = DateTime.UtcNow.ToString("O");
        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships").UpdateOneAsync(
            Builders<BsonDocument>.Filter.And(
                MembershipsOf(normalizedEmail),
                Builders<BsonDocument>.Filter.Eq("clusterId", normalizedClusterId)),
            Builders<BsonDocument>.Update
                .SetOnInsert("email", normalizedEmail)
                .SetOnInsert("clusterId", normalizedClusterId)
                .Set("role", normalizedRole)
                .Set("updatedAt", now)
                .SetOnInsert("createdAt", now),
            new UpdateOptions { IsUpsert = true, Collation = IgnoreCase },
            cancellationToken);
    }

    /// <summary>Deletes an account and every cluster membership it has (decision 30).</summary>
    public async Task DeleteUserAsync(string email, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships")
            .DeleteManyAsync(MembershipsOf(email), new DeleteOptions { Collation = IgnoreCase }, cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>("users")
            .DeleteOneAsync(await UserFilterAsync(email, cancellationToken), cancellationToken);
        await _mongoContext.Database.GetCollection<BsonDocument>(BatteryPassWeb.Dpp.Access.GuestGrants.Collection) // R13: a new account at the address starts without them
            .DeleteManyAsync(Builders<BsonDocument>.Filter.Eq("Email", NormalizeEmail(email)), cancellationToken);
    }

    /// <summary>"North User is no longer in Customer North.": what removing a membership did, by name (finding U29).</summary>
    public async Task<string> MembershipRemovedMessageAsync(string email, string clusterId, CancellationToken cancellationToken = default)
    {
        var user = await GetUserByEmailAsync(email, cancellationToken);
        var cluster = await GetClusterByIdAsync(clusterId, cancellationToken);
        var person = user is null ? string.Empty : BsonHelpers.GetString(user, "name");
        var clusterName = cluster is null ? string.Empty : BsonHelpers.GetString(cluster, "name");
        return $"{(string.IsNullOrWhiteSpace(person) ? NormalizeEmail(email) : person)} is no longer in {(string.IsNullOrWhiteSpace(clusterName) ? clusterId : clusterName)}.";
    }

    public async Task DeleteClusterMembershipAsync(string email, string clusterId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(clusterId))
        {
            return;
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("clusterMemberships").DeleteManyAsync(
            Builders<BsonDocument>.Filter.And(
                MembershipsOf(email),
                Builders<BsonDocument>.Filter.Eq("clusterId", NormalizeClusterId(clusterId))),
            new DeleteOptions { Collation = IgnoreCase },
            cancellationToken);
    }

    public static string NormalizeClusterId(string clusterId) =>
        clusterId.Trim().ToLowerInvariant();

    /// <summary>What a form says when a membership names a cluster that doesn't exist (finding W7).</summary>
    public const string NoSuchCluster = "No cluster has this ID.";

    /// <summary>Whether a cluster with this ID exists, whatever its capitals.</summary>
    public async Task<bool> ClusterExistsAsync(string? clusterId, CancellationToken cancellationToken = default) =>
        !string.IsNullOrWhiteSpace(clusterId) && await GetClusterByIdAsync(clusterId, cancellationToken) is not null;

    public const string OnlyTwoClusterRoles = "A person is a user or a cluster admin in a cluster.";

    /// <summary>Whether a form's membership role is one of the two a cluster has (finding S08).</summary>
    public static bool IsClusterMembershipRole(string? role) =>
        role?.Trim() is AccessControlService.RoleNormalUser or AccessControlService.RoleClusterAdmin;

    public static string NormalizeClusterMembershipRole(string role)
    {
        // A cluster has two roles (finding S08); anything else is stored, and read, as a plain user.
        return role.Trim() == AccessControlService.RoleClusterAdmin
            ? AccessControlService.RoleClusterAdmin
            : AccessControlService.RoleNormalUser;
    }
}
