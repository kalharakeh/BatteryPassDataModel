using BatteryPassWeb.Controllers;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// Decision 138, point 5 (package CL): one account per e-mail address. At start the app makes a unique index on
/// <c>users.email</c> that ignores capitals, as the app compares addresses. A database that already holds two accounts
/// with one address keeps working: the app warns once, naming the addresses, and makes no index.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class UniqueEmailTests(MongoFixture mongo)
{
    private static Task StartAsync(AccountRig rig) =>
        new ExternalApiInitializer(rig.Services.GetRequiredService<ExternalApiRepository>(), rig.Clusters).InitializeAsync();

    private static async Task<BsonDocument?> EmailIndexAsync(AccountRig rig) =>
        (await (await rig.Database.GetCollection<BsonDocument>("users").Indexes.ListAsync()).ToListAsync())
            .SingleOrDefault(index => index["name"] == ClusterRepository.UniqueEmailIndex);

    private static Task<long> AccountsCalledAsync(AccountRig rig, string email) =>
        rig.Database.GetCollection<BsonDocument>("users").CountDocumentsAsync(
            Builders<BsonDocument>.Filter.Eq("email", ClusterRepository.NormalizeEmail(email)),
            new CountOptions { Collation = ClusterRepository.IgnoreCase });

    /// <summary>A second account with <paramref name="email"/>, as an older version could have left it.</summary>
    private static Task TwinAsync(AccountRig rig, string email) =>
        rig.Database.GetCollection<BsonDocument>("users").InsertOneAsync(new BsonDocument
        {
            ["email"] = email,
            ["name"] = "Twin",
            ["roles"] = new BsonArray { AccessControlService.RoleNormalUser },
            ["passwordHash"] = BCrypt.Net.BCrypt.HashPassword("the-twins-own-password-1", 4),
        });

    [Fact]
    public async Task TheStart_ShouldMakeAUniqueEmailIndexThatIgnoresCapitals_OnACleanDatabase()
    {
        using var rig = await AccountRig.StartAsync(mongo);

        await StartAsync(rig);

        var index = await EmailIndexAsync(rig);
        Assert.NotNull(index);
        Assert.True(index["unique"].AsBoolean);
        Assert.Equal(new BsonDocument("email", 1), index["key"].AsBsonDocument);
        Assert.Equal(("en", 2), (index["collation"]["locale"].AsString, index["collation"]["strength"].ToInt32()));
    }

    [Fact]
    public async Task ASecondAccountWithTheSameAddressInOtherCapitals_ShouldBeRefusedByTheDatabase()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await StartAsync(rig);

        var refused = await Assert.ThrowsAsync<MongoWriteException>(() => TwinAsync(rig, "North.User@EXAMPLE.test"));

        Assert.Equal(ServerErrorCategory.DuplicateKey, refused.WriteError.Category);
        Assert.Equal(1, await AccountsCalledAsync(rig, AccountRig.NorthUser));
    }

    [Fact]
    public async Task AccountsWithoutAnAddress_ShouldNotCountAsTheSameAddress()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await StartAsync(rig);
        var users = rig.Database.GetCollection<BsonDocument>("users");

        await users.InsertOneAsync(new BsonDocument { ["name"] = "No address one" });
        await users.InsertOneAsync(new BsonDocument { ["name"] = "No address two" });

        Assert.Equal(2, await users.CountDocumentsAsync(Builders<BsonDocument>.Filter.Exists("email", false)));
    }

    [Fact]
    public async Task TheTeamsAddUser_ShouldRefuseAnAddressThatHasAnAccountInOtherCapitals_WithAPlainMessage()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await StartAsync(rig);

        var page = AccountRig.Form(rig.TeamMember(), ("name", "Someone"), ("email", "NORTH.USER@example.test"), ("systemRole", "member"));
        await page.SaveUser(CancellationToken.None);

        Assert.Equal(AdminController.AlreadyHasAnAccount, page.TempData["ErrorMessage"]);
        Assert.Equal(1, await AccountsCalledAsync(rig, AccountRig.NorthUser));
    }

    [Fact]
    public async Task ChangingAnAddress_ToAnotherAccountsAddressInOtherCapitals_ShouldBeRefused_AndChangeNothing()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await StartAsync(rig);

        var changed = await rig.Clusters.UpdateUserEmailAsync(AccountRig.NorthUser, "South.User@Example.TEST");

        Assert.False(changed);
        Assert.Equal((1L, 1L), (await AccountsCalledAsync(rig, AccountRig.NorthUser), await AccountsCalledAsync(rig, AccountRig.SouthUser)));
        Assert.Equal(["north"], await rig.ClustersOfAsync(AccountRig.NorthUser));
    }

    [Fact]
    public async Task TheStart_ShouldWarnOnceNamingTheAddresses_AndMakeNoIndex_WhenTwoAccountsShareOne()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await TwinAsync(rig, "North.User@Example.test");
        await TwinAsync(rig, " south.user@example.test ");
        var logger = new ListLogger();
        var clusters = new ClusterRepository(rig.Services.GetRequiredService<MongoContext>(), logger);
        var initializer = new ExternalApiInitializer(rig.Services.GetRequiredService<ExternalApiRepository>(), clusters);

        await initializer.InitializeAsync();
        await initializer.InitializeAsync();

        Assert.Null(await EmailIndexAsync(rig));
        var warning = Assert.Single(logger.Lines);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("north.user@example.test (2 accounts)", warning.Text, StringComparison.Ordinal);
        Assert.Contains("south.user@example.test (2 accounts)", warning.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("$2", warning.Text, StringComparison.Ordinal); // no password hash
        Assert.DoesNotContain("north.admin", warning.Text, StringComparison.Ordinal);
        // Each account still signs in as it did.
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
        Assert.True(await rig.SignsInAsync("North.User@Example.test", "the-twins-own-password-1"));
    }

    [Fact]
    public async Task TheStart_ShouldGoOn_WhenTheDatabaseRefusesTheIndex_WithItsOwnWarning()
    {
        // CL review: an index of the same name made otherwise makes the database refuse ours; the app starts all the same.
        using var rig = await AccountRig.StartAsync(mongo);
        await rig.Database.GetCollection<BsonDocument>("users").Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("name"),
            new CreateIndexOptions { Name = ClusterRepository.UniqueEmailIndex }));
        var logger = new ListLogger();
        var clusters = new ClusterRepository(rig.Services.GetRequiredService<MongoContext>(), logger);

        await new ExternalApiInitializer(rig.Services.GetRequiredService<ExternalApiRepository>(), clusters).InitializeAsync();

        var warning = Assert.Single(logger.Lines);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains(ClusterRepository.UniqueIndexRefusedWarning, warning.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(ClusterRepository.DuplicateEmailsWarning, warning.Text, StringComparison.Ordinal);
        Assert.Equal("name", (await EmailIndexAsync(rig))!["key"].AsBsonDocument.Names.Single()); // ours was not made
        Assert.True(await rig.SignsInAsync(AccountRig.NorthUser, AccountRig.Password));
    }

    [Fact]
    public async Task TheWarningAndTheTool_ShouldNeverSendSomeoneToTheUsersPageToDeleteATwin()
    {
        // CL review: the Users page deletes and moves by address, ignoring capitals, so it would take the kept account's access too.
        using var rig = await AccountRig.StartAsync(mongo);
        await TwinAsync(rig, "North.User@Example.test");
        var logger = new ListLogger();

        await new ClusterRepository(rig.Services.GetRequiredService<MongoContext>(), logger).EnsureUniqueEmailsAsync();

        var text = Assert.Single(logger.Lines).Text;
        Assert.Contains("Don't delete either account on the Users page", text, StringComparison.Ordinal);
        Assert.Contains("by account id", text, StringComparison.Ordinal);
        Assert.DoesNotContain("delete the extra", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FindDuplicateEmails_ShouldListEachSharedAddressWithHowItIsStored()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        await TwinAsync(rig, "North.User@Example.test");

        var duplicates = await ClusterRepository.FindDuplicateEmailsAsync(rig.Database);

        var duplicate = Assert.Single(duplicates);
        Assert.Equal(AccountRig.NorthUser, duplicate.Address);
        Assert.Equal(["North.User@Example.test", AccountRig.NorthUser], duplicate.AsStored.Order(StringComparer.Ordinal));
    }

    private sealed class ListLogger : ILogger<ClusterRepository>
    {
        public List<(LogLevel Level, string Text)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception) + exception));
    }
}
