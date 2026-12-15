// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using MongoDB.Bson;
using MongoDB.Driver;
using Microsoft.AspNetCore.Http;

namespace BatteryPassWeb.Services;

public enum ExternalTokenAccessMode
{
    /* Battery Pass - Kassem Al-Harakeh */
    Read,
    ReadWrite,
    Sign,
    Lifecycle
}

public enum ExternalTokenRequirement
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    Read,
    Write,
    Sign
}

public sealed class ExternalApiTokenValidationResult
{
    // Battery Pass · Kassem Al-Harakeh
    public bool Success { get; init; }
    public int StatusCode { get; init; } = StatusCodes.Status401Unauthorized;
    public string Message { get; init; } = "Unauthorized";
    public ExternalApiTokenContext? Context { get; init; }
}

public sealed class ExternalApiTokenContext
{
    // Designed and written by Kassem Al-Harakeh.
    public string TokenId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public ExternalTokenAccessMode AccessMode { get; init; } = ExternalTokenAccessMode.Read;
    public bool GlobalAccess { get; init; }
    public bool AllowUnassigned { get; init; }
    public bool IsActive { get; init; }
    public IReadOnlyList<string> ClusterIds { get; init; } = [];
    public bool IsSample { get; init; }

    /// <summary>A demo token: marked, or for demo clusters only. It reaches only demo batteries (finding R03).</summary>
    public bool IsDemo { get; init; }
}

public sealed class ExternalApiRepository
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    private readonly MongoContext _mongoContext;
    private readonly ExternalApiSecurityService _securityService;

    private readonly BatteryPassWeb.Dpp.Demo.DemoDataSwitch _demoData;

    public ExternalApiRepository(MongoContext mongoContext, ExternalApiSecurityService securityService, BatteryPassWeb.Dpp.Demo.DemoDataSwitch? demoData = null)
    {
        _mongoContext = mongoContext;
        _securityService = securityService;
        _demoData = demoData ?? BatteryPassWeb.Dpp.Demo.DemoDataSwitch.On;
    }

    public bool IsAvailable => _mongoContext.Database != null;

    public async Task EnsureIndexesAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return;
        }

        var tokens = _mongoContext.Database.GetCollection<BsonDocument>("apiTokens");
        var tokenIndexes = new[]
        {
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("tokenId"), new CreateIndexOptions { Unique = true }),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("isActive")),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("clusterIds")),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("autoClusterId").Ascending("accessMode"))
        };
        await tokens.Indexes.CreateManyAsync(tokenIndexes, cancellationToken);

        var collectionNames = await _mongoContext.Database.ListCollectionNames().ToListAsync(cancellationToken);
        if (collectionNames.Contains("batterySecrets", StringComparer.OrdinalIgnoreCase))
        {
            await _mongoContext.Database.DropCollectionAsync("batterySecrets", cancellationToken);
        }

        await tokens.UpdateManyAsync(
            Builders<BsonDocument>.Filter.Exists("encryptedToken"),
            Builders<BsonDocument>.Update.Unset("encryptedToken"),
            cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<BsonDocument>> ListTokensAsync(CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return [];
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .Find(Builders<BsonDocument>.Filter.Empty)
            .SortByDescending(document => document["updatedAt"])
            .ToListAsync(cancellationToken);
    }

    public async Task<BsonDocument?> GetTokenByIdAsync(string tokenId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(tokenId))
        {
            return null;
        }

        return await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .Find(Builders<BsonDocument>.Filter.Eq("tokenId", tokenId.Trim()))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<(BsonDocument Document, string PlainToken)> CreateTokenAsync(
        string name,
        ExternalTokenAccessMode accessMode,
        IEnumerable<string> clusterIds,
        bool allowUnassigned,
        bool globalAccess,
        string actor,
        bool isSample = false,
        string? fixedToken = null,
        string? fixedTokenId = null,
        string? autoClusterId = null,
        bool isDemo = false,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            throw new InvalidOperationException("Database is not connected.");
        }

        var now = DateTime.UtcNow.ToString("O");
        var token = string.IsNullOrWhiteSpace(fixedToken) ? _securityService.CreateToken() : fixedToken.Trim();
        var tokenId = string.IsNullOrWhiteSpace(fixedTokenId) ? Guid.NewGuid().ToString("N") : fixedTokenId.Trim();
        var normalizedClusters = clusterIds
            .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
            .Select(ClusterRepository.NormalizeClusterId) // finding W13: written in one form
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var document = new BsonDocument
        {
            ["tokenId"] = tokenId,
            ["name"] = string.IsNullOrWhiteSpace(name) ? tokenId : name.Trim(),
            ["accessMode"] = AccessModeValue(accessMode),
            ["clusterIds"] = new BsonArray(normalizedClusters),
            ["allowUnassigned"] = allowUnassigned,
            ["globalAccess"] = globalAccess,
            ["isActive"] = true,
            ["tokenHash"] = _securityService.HashSecret(token),
            ["isSample"] = isSample,
            ["createdBy"] = actor,
            ["updatedBy"] = actor,
            ["createdAt"] = now,
            ["updatedAt"] = now,
            ["lastUsedAt"] = BsonNull.Value,
            // The demo mark goes in the token's own write (finding R03, point 5).
            [ClusterRepository.DemoMark] = isDemo
        };

        if (!string.IsNullOrWhiteSpace(autoClusterId))
        {
            document["autoClusterId"] = autoClusterId.Trim();
        }

        await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens").InsertOneAsync(document, cancellationToken: cancellationToken);
        return (document, token);
    }

    public async Task UpsertFixedTokenAsync(
        string tokenId,
        string token,
        string name,
        ExternalTokenAccessMode accessMode,
        IEnumerable<string> clusterIds,
        bool allowUnassigned,
        bool globalAccess,
        string actor,
        bool isSample = false,
        CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            throw new InvalidOperationException("Database is not connected.");
        }

        if (string.IsNullOrWhiteSpace(tokenId) || string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Fixed token ID and value are required.");
        }

        var now = DateTime.UtcNow.ToString("O");
        var normalizedTokenId = tokenId.Trim();
        var normalizedToken = token.Trim();
        var normalizedClusters = clusterIds
            .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
            .Select(ClusterRepository.NormalizeClusterId) // finding W13: written in one form
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var update = Builders<BsonDocument>.Update
            .Set("name", string.IsNullOrWhiteSpace(name) ? normalizedTokenId : name.Trim())
            .Set("accessMode", AccessModeValue(accessMode))
            .Set("clusterIds", new BsonArray(normalizedClusters))
            .Set("allowUnassigned", allowUnassigned)
            .Set("globalAccess", globalAccess)
            .Set("isActive", true)
            .Set("tokenHash", _securityService.HashSecret(normalizedToken))
            .Unset("encryptedToken")
            .Set("isSample", isSample)
            .Set("updatedBy", actor)
            .Set("updatedAt", now)
            .Set("lastUsedAt", BsonNull.Value)
            .SetOnInsert("tokenId", normalizedTokenId)
            .SetOnInsert("createdBy", actor)
            .SetOnInsert("createdAt", now);

        await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("tokenId", normalizedTokenId),
                update,
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
    }

    public async Task<bool> SetTokenActiveAsync(string tokenId, bool isActive, string actor, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(tokenId))
        {
            return false;
        }

        var update = Builders<BsonDocument>.Update
            .Set("isActive", isActive)
            .Set("updatedBy", actor)
            .Set("updatedAt", DateTime.UtcNow.ToString("O"));

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("tokenId", tokenId.Trim()), update, cancellationToken: cancellationToken);
        return result.MatchedCount > 0;
    }

    public async Task<bool> DeleteTokenAsync(string tokenId, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(tokenId))
        {
            return false;
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("tokenId", tokenId.Trim()), cancellationToken);
        return result.DeletedCount > 0;
    }

    /// <summary>
    /// A cluster is deleted (finding W8): its tokens stop at once. A token for this cluster alone is deleted (switching it
    /// off would let it come back if the ID is used again); one that has other clusters too only loses this one. A token for
    /// all batteries has no cluster list and is left. Returns how many of each.
    /// </summary>
    public async Task<(int Revoked, int Narrowed)> RevokeClusterAsync(string clusterId, string actor, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(clusterId))
        {
            return (0, 0);
        }

        var key = ClusterRepository.NormalizeClusterId(clusterId);
        var tokens = _mongoContext.Database.GetCollection<BsonDocument>("apiTokens");
        var revoked = 0;
        var narrowed = 0;
        foreach (var token in await tokens.Find(Builders<BsonDocument>.Filter.Empty).ToListAsync(cancellationToken))
        {
            if (token.GetValue("globalAccess", false).ToBoolean()
                || token.GetValue("clusterIds", new BsonArray()) is not BsonArray listed
                || !listed.Any(entry => string.Equals(ClusterRepository.NormalizeClusterId(entry.ToString() ?? string.Empty), key, StringComparison.Ordinal)))
            {
                continue;
            }

            var remaining = listed
                .Select(entry => entry.ToString() ?? string.Empty)
                .Where(entry => !string.IsNullOrWhiteSpace(entry) && !string.Equals(ClusterRepository.NormalizeClusterId(entry), key, StringComparison.Ordinal))
                .ToList();
            if (remaining.Count == 0)
            {
                revoked += (await tokens.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", token["_id"]), cancellationToken)).DeletedCount > 0 ? 1 : 0;
                continue;
            }

            await tokens.UpdateOneAsync(
                Builders<BsonDocument>.Filter.Eq("_id", token["_id"]),
                Builders<BsonDocument>.Update
                    .Set("clusterIds", new BsonArray(remaining))
                    .Set("updatedBy", actor)
                    .Set("updatedAt", DateTime.UtcNow.ToString("O")),
                cancellationToken: cancellationToken);
            narrowed++;
        }

        return (revoked, narrowed);
    }

    public async Task<long> DeleteTokensAsync(IEnumerable<string> tokenIds, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return 0;
        }

        var normalizedTokenIds = tokenIds
            .Where(tokenId => !string.IsNullOrWhiteSpace(tokenId))
            .Select(tokenId => tokenId.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalizedTokenIds.Count == 0)
        {
            return 0;
        }

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .DeleteManyAsync(Builders<BsonDocument>.Filter.In("tokenId", normalizedTokenIds), cancellationToken);
        return result.DeletedCount;
    }

    public async Task<string?> RegenerateTokenAsync(string tokenId, string actor, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null || string.IsNullOrWhiteSpace(tokenId))
        {
            return null;
        }

        var newToken = _securityService.CreateToken();
        var update = Builders<BsonDocument>.Update
            .Set("tokenHash", _securityService.HashSecret(newToken))
            .Unset("encryptedToken")
            .Set("updatedBy", actor)
            .Set("updatedAt", DateTime.UtcNow.ToString("O"))
            .Set("lastUsedAt", BsonNull.Value);

        var result = await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("tokenId", tokenId.Trim()), update, cancellationToken: cancellationToken);

        return result.MatchedCount > 0 ? newToken : null;
    }

    public Task<ExternalApiTokenValidationResult> ValidateTokenAsync(string rawToken, bool requireWrite, CancellationToken cancellationToken = default)
    {
        return ValidateTokenAsync(
            rawToken,
            requireWrite ? ExternalTokenRequirement.Write : ExternalTokenRequirement.Read,
            cancellationToken);
    }

    public async Task<ExternalApiTokenValidationResult> ValidateTokenAsync(string rawToken, ExternalTokenRequirement requirement, CancellationToken cancellationToken = default)
    {
        if (_mongoContext.Database == null)
        {
            return new ExternalApiTokenValidationResult
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable,
                Message = "Database is not connected."
            };
        }

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return new ExternalApiTokenValidationResult
            {
                StatusCode = StatusCodes.Status401Unauthorized,
                Message = "Token is required."
            };
        }

        var tokenDocuments = await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .Find(Builders<BsonDocument>.Filter.Eq("isActive", true))
            .ToListAsync(cancellationToken);

        foreach (var document in tokenDocuments)
        {
            var hash = BsonHelpers.GetString(document, "tokenHash");
            if (!_securityService.VerifySecret(rawToken, hash))
            {
                continue;
            }

            var context = ToTokenContext(document);

            // H1 round two: a token reaches only clusters that exist. One look-up of the token's clusters per request (by the
            // unique cluster ID index), the same one that tells whether they are all demo clusters. A token whose every
            // cluster is gone answers as an unknown token; a token for all batteries has no list and isn't looked at.
            var clusters = await ExistingClustersAsync(context.ClusterIds, cancellationToken);
            if (context.ClusterIds.Count > 0)
            {
                var existing = context.ClusterIds.Where(clusterId => clusters.ContainsKey(ClusterRepository.NormalizeClusterId(clusterId))).ToList();
                if (existing.Count == 0)
                {
                    return new ExternalApiTokenValidationResult
                    {
                        Success = false,
                        StatusCode = StatusCodes.Status401Unauthorized,
                        Message = "Token is invalid."
                    };
                }

                context = ToTokenContext(document, clusterIds: existing);
            }

            if (!context.IsDemo && context.ClusterIds.Count > 0 && context.ClusterIds.All(clusterId => clusters.GetValueOrDefault(ClusterRepository.NormalizeClusterId(clusterId))))
            {
                context = ToTokenContext(document, forDemoClustersOnly: true, clusterIds: context.ClusterIds);
            }

            if (context.IsDemo && !_demoData.Enabled)
            {
                return new ExternalApiTokenValidationResult
                {
                    Success = false,
                    StatusCode = StatusCodes.Status401Unauthorized,
                    Message = BatteryPassWeb.Dpp.Demo.DemoDataSwitch.TokenOff
                };
            }

            if (!HasRequiredAccess(context.AccessMode, requirement))
            {
                return new ExternalApiTokenValidationResult
                {
                    Success = false,
                    StatusCode = StatusCodes.Status403Forbidden,
                    Message = TokenRequirementMessage(requirement),
                    Context = context
                };
            }

            await TouchTokenUsageAsync(context.TokenId, cancellationToken);
            return new ExternalApiTokenValidationResult
            {
                Success = true,
                StatusCode = StatusCodes.Status200OK,
                Message = "Token accepted.",
                Context = context
            };
        }

        var tokenIdMatch = tokenDocuments.FirstOrDefault(document =>
            BsonHelpers.GetString(document, "tokenId").Equals(rawToken.Trim(), StringComparison.OrdinalIgnoreCase));
        if (tokenIdMatch != null)
        {
            return new ExternalApiTokenValidationResult
            {
                Success = false,
                StatusCode = StatusCodes.Status401Unauthorized,
                Message = "Token ID was provided instead of token value. Use the generated credential shown right after create/regenerate."
            };
        }

        return new ExternalApiTokenValidationResult
        {
            Success = false,
            StatusCode = StatusCodes.Status401Unauthorized,
            Message = "Token is invalid."
        };
    }

    // A token counts as demo when it is marked or when every cluster it is for is a demo cluster (finding R03, point 5):
    // so a token the team or the start-up made for a demo cluster, or one regenerated from it, stays inside the demo.

    /// <summary>The token's clusters that exist, by their lower-case ID, each with whether it is a demo cluster.</summary>
    private async Task<IReadOnlyDictionary<string, bool>> ExistingClustersAsync(IReadOnlyCollection<string> clusterIds, CancellationToken cancellationToken)
    {
        if (clusterIds.Count == 0 || _mongoContext.Database == null)
        {
            return new Dictionary<string, bool>(StringComparer.Ordinal);
        }

        var keys = clusterIds.Select(ClusterRepository.NormalizeClusterId).Distinct(StringComparer.Ordinal).ToArray();
        return (await _mongoContext.Database.GetCollection<BsonDocument>("clusters")
                .Find(Builders<BsonDocument>.Filter.In("clusterId", keys))
                .ToListAsync(cancellationToken))
            .GroupBy(cluster => ClusterRepository.NormalizeClusterId(BsonHelpers.GetString(cluster, "clusterId")), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Any(ClusterRepository.IsDemo), StringComparer.Ordinal);
    }

    private static ExternalApiTokenContext ToTokenContext(BsonDocument tokenDocument, bool forDemoClustersOnly = false, IReadOnlyList<string>? clusterIds = null)
    {
        var accessMode = AccessModeFromValue(BsonHelpers.GetString(tokenDocument, "accessMode"));

        var clusters = clusterIds is not null ? clusterIds.ToList() : tokenDocument.GetValue("clusterIds", new BsonArray()) is BsonArray clusterArray
            ? clusterArray
                .Select(item => item.ToString())
                .Where(clusterId => !string.IsNullOrWhiteSpace(clusterId))
                .Select(clusterId => clusterId!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
            : [];

        return new ExternalApiTokenContext
        {
            TokenId = BsonHelpers.GetString(tokenDocument, "tokenId"),
            Name = BsonHelpers.GetString(tokenDocument, "name"),
            AccessMode = accessMode,
            GlobalAccess = tokenDocument.GetValue("globalAccess", false).ToBoolean(),
            AllowUnassigned = tokenDocument.GetValue("allowUnassigned", false).ToBoolean(),
            IsActive = tokenDocument.GetValue("isActive", false).ToBoolean(),
            ClusterIds = clusters,
            IsSample = tokenDocument.GetValue("isSample", false).ToBoolean(),
            IsDemo = forDemoClustersOnly || tokenDocument.GetValue(BatteryPassWeb.Dpp.Demo.DemoDataService.AccountMark, false).ToBoolean()
        };
    }

    private static string AccessModeValue(ExternalTokenAccessMode accessMode)
    {
        return accessMode switch
        {
            ExternalTokenAccessMode.Lifecycle => "readWriteSign",
            ExternalTokenAccessMode.Sign => "sign",
            ExternalTokenAccessMode.ReadWrite => "readWrite",
            _ => "read"
        };
    }

    private static ExternalTokenAccessMode AccessModeFromValue(string accessMode)
    {
        if (accessMode.Equals("sign", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalTokenAccessMode.Sign;
        }

        if (accessMode.Equals("readWriteSign", StringComparison.OrdinalIgnoreCase)
            || accessMode.Equals("lifecycle", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalTokenAccessMode.Lifecycle;
        }

        return accessMode.Equals("readWrite", StringComparison.OrdinalIgnoreCase)
            ? ExternalTokenAccessMode.ReadWrite
            : ExternalTokenAccessMode.Read;
    }

    private static bool HasRequiredAccess(ExternalTokenAccessMode accessMode, ExternalTokenRequirement requirement)
    {
        return requirement switch
        {
            ExternalTokenRequirement.Sign => accessMode is ExternalTokenAccessMode.Sign or ExternalTokenAccessMode.Lifecycle,
            ExternalTokenRequirement.Write => accessMode is ExternalTokenAccessMode.ReadWrite or ExternalTokenAccessMode.Lifecycle,
            _ => true
        };
    }

    private static string TokenRequirementMessage(ExternalTokenRequirement requirement)
    {
        return requirement switch
        {
            ExternalTokenRequirement.Sign => "Token does not have sign access.",
            ExternalTokenRequirement.Write => "Token does not have write access.",
            _ => "Token does not have read access."
        };
    }

    private async Task TouchTokenUsageAsync(string tokenId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tokenId) || _mongoContext.Database == null)
        {
            return;
        }

        var update = Builders<BsonDocument>.Update
            .Set("lastUsedAt", DateTime.UtcNow.ToString("O"))
            .Set("updatedAt", DateTime.UtcNow.ToString("O"));

        await _mongoContext.Database.GetCollection<BsonDocument>("apiTokens")
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("tokenId", tokenId.Trim()), update, cancellationToken: cancellationToken);
    }
}
