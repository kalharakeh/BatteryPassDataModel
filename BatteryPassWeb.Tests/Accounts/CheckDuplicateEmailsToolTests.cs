using BatteryPassWeb.Tests.Dpp;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 138, point 5 (package CL): the check for the live-update guide, run before the update. It lists the addresses
/// two or more accounts share (capitals and outer spaces aside) and changes nothing.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class CheckDuplicateEmailsToolTests(MongoFixture mongo)
{
    private static Dictionary<string, string?> Settings(IMongoDatabase database)
    {
        var server = database.Client.Settings.Server;
        return new(StringComparer.OrdinalIgnoreCase)
        {
            ["MONGODB_URI"] = $"mongodb://{server.Host}:{server.Port}",
            ["MONGODB_DB"] = database.DatabaseNamespace.DatabaseName,
        };
    }

    private static async Task<string> StateAsync(IMongoDatabase database)
    {
        var users = await database.GetCollection<BsonDocument>("users").Find(Builders<BsonDocument>.Filter.Empty).SortBy(user => user["_id"]).ToListAsync();
        var indexes = await (await database.GetCollection<BsonDocument>("users").Indexes.ListAsync()).ToListAsync();
        var collections = await (await database.ListCollectionNamesAsync()).ToListAsync();
        return string.Join("\n", users.Select(user => user.ToJson()).Concat(indexes.Select(index => index.ToJson())).Concat(collections.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task TheCheck_ShouldListEachSharedAddress_AndChangeNothing()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await rig.Database.GetCollection<BsonDocument>("users").InsertOneAsync(new BsonDocument
        {
            ["email"] = "Team@Example.test",
            ["name"] = "Old team twin",
            ["passwordHash"] = "$2a$04$not-a-real-hash-but-secret-all-the-same",
        });
        var before = await StateAsync(rig.Database);
        var output = new StringWriter();

        var exit = await CheckDuplicateEmails.App.RunAsync(Settings(rig.Database), output);

        Assert.Equal(CheckDuplicateEmails.App.Found, exit);
        var text = output.ToString();
        Assert.Contains("team@example.test: 2 accounts (Team@Example.test, team@example.test)", text, StringComparison.Ordinal);
        Assert.Contains("1 address", text, StringComparison.Ordinal);
        Assert.DoesNotContain("$2a$", text, StringComparison.Ordinal);
        Assert.DoesNotContain("north.user", text, StringComparison.Ordinal);
        Assert.Equal(before, await StateAsync(rig.Database));
    }

    [Fact]
    public async Task TheCheck_ShouldSaySo_WhenEveryAddressIsAnAccountsOwn()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        var output = new StringWriter();

        var exit = await CheckDuplicateEmails.App.RunAsync(Settings(rig.Database), output);

        Assert.Equal(CheckDuplicateEmails.App.None, exit);
        Assert.Contains(CheckDuplicateEmails.App.NoneWords, output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheCheck_ShouldStop_WithoutTheDatabaseSettings()
    {
        var output = new StringWriter();

        var exit = await CheckDuplicateEmails.App.RunAsync(new Dictionary<string, string?>(), output);

        Assert.Equal(CheckDuplicateEmails.App.Refused, exit);
        Assert.Contains("MONGODB_URI", output.ToString(), StringComparison.Ordinal);
    }
}
