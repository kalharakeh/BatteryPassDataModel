using BatteryPassWeb.Configuration;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Accounts;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Platform;

/// <summary>
/// Decision 78: on a database with no team account at all, FIRST_TEAM_ACCOUNT_EMAIL makes one team account for that
/// address, with no usable password and one audit entry; a temporary password then lets the person in. With a team account, or
/// an empty setting, nothing happens. Two instances starting together make one account.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class FirstTeamAccountTests(MongoFixture mongo)
{
    private const string Address = "first.person@example.test";

    private static FirstTeamAccount StartUp(MongoContext context) => new(context, new ApplicationAuditService(context));

    private static IMongoCollection<BsonDocument> Users(MongoContext context) => context.Database!.GetCollection<BsonDocument>("users");

    private static Task<List<BsonDocument>> Audit(MongoContext context) =>
        context.Database!.GetCollection<BsonDocument>("applicationAuditEvents").Find(Builders<BsonDocument>.Filter.Empty).ToListAsync();

    private static async Task<long> UserCount(MongoContext context) =>
        await Users(context).CountDocumentsAsync(Builders<BsonDocument>.Filter.Empty);

    private static AuthService AuthOn(MongoContext context) =>
        new(context, Options.Create(new BatteryPassOptions()));

    [Fact]
    public async Task EmptyDatabase_ShouldGetOneTeamAccountWithNoPassword_AndOneAuditEntry()
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync($"  {Address.ToUpperInvariant()} ");

        Assert.Equal(FirstTeamAccountOutcome.Created, result.Outcome);
        var users = await Users(context).Find(Builders<BsonDocument>.Filter.Empty).ToListAsync();
        var user = Assert.Single(users);
        Assert.Equal(Address, user["email"].AsString);
        Assert.Equal([AccessControlService.RoleAdmin], user["roles"].AsBsonArray.Select(role => role.AsString));
        Assert.False(user.Contains("passwordHash"));
        var audit = Assert.Single(await Audit(context));
        Assert.Equal("account.firstTeamAccountCreated", audit["eventType"].AsString);
        Assert.Equal(Address, audit["entityId"].AsString);
        Assert.DoesNotContain("hash", audit.ToJson(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheNewAccount_ShouldHaveNoPasswordThatWorks_AndATemporaryOneShouldLetThemIn()
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);
        var auth = AuthOn(context);

        foreach (var guess in new[] { "password", "an empty hash must not match", "x" })
        {
            Assert.Equal(LoginAuthenticationStatus.Invalid, (await auth.AuthenticateLoginAsync(Address, guess)).Status);
        }

        var temporary = (await auth.IssueTemporaryPasswordAsync(Address, null))!.Password;

        Assert.NotEmpty(temporary);
        var signIn = await auth.AuthenticateLoginAsync(Address, temporary);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, signIn.Status);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("normalUser", "admin")]
    public async Task ATeamAccount_ShouldMakeTheSettingDoNothing(params string[] roles)
    {
        var context = mongo.NewContext();
        await Users(context).InsertOneAsync(new BsonDocument { ["email"] = "team@example.test", ["name"] = "Team", ["roles"] = new BsonArray(roles) });

        var result = await StartUp(context).RunAsync(Address);

        Assert.Equal(FirstTeamAccountOutcome.TeamAccountExists, result.Outcome);
        Assert.Equal(1, await UserCount(context));
        Assert.Empty(await Audit(context));
    }

    /// <summary>Records that look like the team but that the app never lets act as the team (round two, point 3).</summary>
    private static BsonDocument Record(string what) => what switch
    {
        "role in other capitals" => new BsonDocument { ["roles"] = new BsonArray { "Admin" } },
        "role in capitals" => new BsonDocument { ["roles"] = new BsonArray { "ADMIN" } },
        "a demo account" => new BsonDocument { ["roles"] = new BsonArray { "admin" }, ["isDemo"] = true },
        "roles not a list" => new BsonDocument { ["roles"] = "admin" },
        "no roles" => new BsonDocument(),
        "the team" => new BsonDocument { ["roles"] = new BsonArray { "admin" } },
        "the team, with another role" => new BsonDocument { ["roles"] = new BsonArray { "normalUser", "admin" } },
        _ => throw new ArgumentOutOfRangeException(nameof(what)),
    };

    [Theory]
    [InlineData("role in other capitals")]
    [InlineData("role in capitals")]
    [InlineData("a demo account")]
    [InlineData("roles not a list")]
    [InlineData("no roles")]
    public async Task ARecordTheAppDoesNotTreatAsTheTeam_ShouldNotStopTheFirstAccount(string what)
    {
        var context = mongo.NewContext();
        var record = Record(what);
        record["email"] = "lookalike@example.test";
        record["name"] = what;
        await Users(context).InsertOneAsync(record);

        var result = await StartUp(context).RunAsync(Address);

        Assert.Equal(FirstTeamAccountOutcome.Created, result.Outcome);
        Assert.Equal(2, await UserCount(context));
    }

    [Theory]
    [InlineData("role in other capitals")]
    [InlineData("role in capitals")]
    [InlineData("a demo account")]
    [InlineData("roles not a list")]
    [InlineData("no roles")]
    [InlineData("the team")]
    [InlineData("the team, with another role")]
    public async Task WhatCountsAsTheTeam_ShouldBeWhatSignInGives(string what)
    {
        var context = mongo.NewContext();
        var record = Record(what);
        record["email"] = "someone@example.test";
        record["name"] = what;
        record["passwordHash"] = BCrypt.Net.BCrypt.HashPassword("the-password-of-1");
        await Users(context).InsertOneAsync(record);

        var signIn = await AuthOn(context).AuthenticateLoginAsync("someone@example.test", "the-password-of-1");

        Assert.Equal(LoginAuthenticationStatus.Authenticated, signIn.Status);
        Assert.Equal(signIn.Principal!.IsInRole(AccessControlService.RoleAdmin), FirstTeamAccount.IsTeamAccount(record));
        Assert.Equal(what.StartsWith("the team", StringComparison.Ordinal), FirstTeamAccount.IsTeamAccount(record));
    }

    [Theory]
    [InlineData("someone@[127.0.0.1]")]
    [InlineData("some(comment)one@example.test")]
    [InlineData("a@b@example.test")]
    [InlineData("someone@")]
    public async Task AnAddressTheAppRefuses_ShouldMakeNoAccount_AndTheLogShouldSayWhy(string setting)
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync(setting);

        Assert.Equal(FirstTeamAccountOutcome.NotAnAddress, result.Outcome);
        Assert.Equal(0, await UserCount(context));
        Assert.Contains(EmailAddressRule.Words, result.LogLine, StringComparison.Ordinal);
        Assert.DoesNotContain(setting, result.LogLine, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("first.person@example.test")]
    [InlineData("First.Person@Example.Test")]
    [InlineData("someone@[127.0.0.1]")]
    [InlineData("a@b")]
    [InlineData("o'brien@example.test")]
    [InlineData("x@y@z")]
    [InlineData("name <x@y.z>")]
    public async Task TheSettingsAddress_ShouldBeTakenExactlyWhenTheAddressRuleTakesIt(string setting)
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync(setting);

        Assert.Equal(EmailAddressRule.Problem(setting) is null, result.Outcome == FirstTeamAccountOutcome.Created);
    }

    [Theory]
    [InlineData(Address)]
    [InlineData("someone.new@example.test")]
    public async Task TheFirstAccount_NoLongerOnTheTeam_ShouldBeSaidAsItIs_AndNotGivenTheTeamBack(string setting)
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);
        await Users(context).UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", FirstTeamAccount.AccountId),
            Builders<BsonDocument>.Update.Set("roles", new BsonArray { AccessControlService.RoleNormalUser }));

        var result = await StartUp(context).RunAsync(setting);

        Assert.Equal(FirstTeamAccountOutcome.FirstAccountNoLongerOnTheTeam, result.Outcome);
        Assert.Equal(Address, result.Email);
        Assert.Contains("no longer on the team", result.LogLine, StringComparison.Ordinal);
        Assert.Contains(FirstTeamAccount.AccountId, result.LogLine, StringComparison.Ordinal);
        var user = Assert.Single(await Users(context).Find(Builders<BsonDocument>.Filter.Empty).ToListAsync());
        Assert.Equal([AccessControlService.RoleNormalUser], user["roles"].AsBsonArray.Select(role => role.AsString));
        Assert.Single(await Audit(context));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not an address")]
    [InlineData("two@example.test, three@example.test")]
    [InlineData("Name <someone@example.test>")]
    public async Task AnEmptyOrUnusableSetting_ShouldCreateNothing(string? setting)
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync(setting);

        Assert.True(result.Outcome is FirstTeamAccountOutcome.NotSet or FirstTeamAccountOutcome.NotAnAddress);
        Assert.Equal(0, await UserCount(context));
        Assert.Empty(await Audit(context));
    }

    [Fact]
    public async Task AnotherStart_ShouldDoNothingMore_WhateverTheSettingStillHolds()
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);

        var again = await StartUp(context).RunAsync(Address);
        var other = await StartUp(context).RunAsync("someone.else@example.test");

        Assert.Equal(FirstTeamAccountOutcome.TeamAccountExists, again.Outcome);
        Assert.Equal(FirstTeamAccountOutcome.TeamAccountExists, other.Outcome);
        Assert.Equal(1, await UserCount(context));
        Assert.Single(await Audit(context));
    }

    [Fact]
    public async Task AnAccountThatIsNotOnTheTeam_ShouldKeepItsAccess_WhenItsAddressIsTheSetting()
    {
        var context = mongo.NewContext();
        await Users(context).InsertOneAsync(new BsonDocument
        {
            ["email"] = Address, ["name"] = "Member", ["roles"] = new BsonArray { AccessControlService.RoleNormalUser }, ["passwordHash"] = "kept",
        });

        var result = await StartUp(context).RunAsync(Address.ToUpperInvariant());

        Assert.Equal(FirstTeamAccountOutcome.AddressInUse, result.Outcome);
        var user = Assert.Single(await Users(context).Find(Builders<BsonDocument>.Filter.Empty).ToListAsync());
        Assert.Equal([AccessControlService.RoleNormalUser], user["roles"].AsBsonArray.Select(role => role.AsString));
        Assert.Equal("kept", user["passwordHash"].AsString);
        Assert.Empty(await Audit(context));
    }

    [Fact]
    public async Task InstancesStartingAtTheSameMoment_ShouldMakeOneAccountAndOneAuditEntry()
    {
        for (var round = 0; round < 5; round++)
        {
            var context = mongo.NewContext();
            var instances = Enumerable.Range(0, 8).Select(_ => StartUp(context)).ToList();
            var gate = new TaskCompletionSource();

            var runs = instances.Select(async instance =>
            {
                await gate.Task;
                return await instance.RunAsync(Address);
            }).ToList();
            gate.SetResult();
            var results = await Task.WhenAll(runs);

            Assert.Equal(1, results.Count(result => result.Outcome == FirstTeamAccountOutcome.Created));
            Assert.All(
                results.Where(result => result.Outcome != FirstTeamAccountOutcome.Created),
                result => Assert.Equal(FirstTeamAccountOutcome.TeamAccountExists, result.Outcome));
            Assert.Equal(1, await UserCount(context));
            Assert.Single(await Audit(context));
        }
    }

    [Fact]
    public void TheLogLines_ShouldNameTheAddressOnly_AndSayNothingWhenThereIsNothingToSay()
    {
        var created = new FirstTeamAccountResult(FirstTeamAccountOutcome.Created, Address).LogLine;
        var ignored = new FirstTeamAccountResult(FirstTeamAccountOutcome.TeamAccountExists, Address).LogLine;

        Assert.Equal($"The first team account was created for {Address}, with no password: set FIRST_TEAM_ACCOUNT_PASSWORD and TEAM_ACCOUNT_RECOVERY=true, then start the app again (the app sends no e-mail).", created);
        Assert.Equal("FIRST_TEAM_ACCOUNT_EMAIL is ignored: a team account exists.", ignored);
        Assert.Null(new FirstTeamAccountResult(FirstTeamAccountOutcome.NotSet, string.Empty).LogLine);
        Assert.NotNull(new FirstTeamAccountResult(FirstTeamAccountOutcome.NotAnAddress, string.Empty).LogLine);
        Assert.Contains("Use another address, or have that account deleted first.", new FirstTeamAccountResult(FirstTeamAccountOutcome.AddressInUse, Address).LogLine, StringComparison.Ordinal);
    }

    [Fact]
    public void ProgramCs_ShouldRunTheStepAtStartUp_FromTheSetting()
    {
        var program = File.ReadAllText(DppTestFiles.RepoFile("web", "Program.cs"));

        Assert.Contains("FirstTeamAccount.Setting", program, StringComparison.Ordinal);
        Assert.Contains("Environment.GetEnvironmentVariable(FirstTeamAccount.PasswordSetting)", program, StringComparison.Ordinal);
        Assert.Contains("ParseFeatureFlag(Environment.GetEnvironmentVariable(FirstTeamAccount.RecoverySetting))", program, StringComparison.Ordinal);
        Assert.Contains("firstTeamAccount.Warning", program, StringComparison.Ordinal);
        Assert.Contains("AddSingleton<FirstTeamAccount>", program, StringComparison.Ordinal);
        Assert.Contains(".RunAsync(", program[program.IndexOf("GetRequiredService<FirstTeamAccount>()", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    private const string Given = "the-first-temporary-password-1";

    private static FirstTeamAccount StartUp(MongoContext context, MutableTimeProvider clock) =>
        new(context, new ApplicationAuditService(context), new AuthService(context, Options.Create(new BatteryPassOptions()), clock: clock));

    private static async Task<List<BsonDocument>> PasswordAudit(MongoContext context) =>
        (await Audit(context)).Where(line => line["eventType"].AsString == FirstTeamAccount.PasswordSetEvent).ToList();

    private static async Task AssertNeverStoredOrSaidAsync(MongoContext context, FirstTeamAccountResult result, string password)
    {
        Assert.DoesNotContain(password, result.LogLine ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(password, result.Warning ?? string.Empty, StringComparison.Ordinal);
        foreach (var name in await (await context.Database!.ListCollectionNamesAsync()).ToListAsync())
        {
            foreach (var document in await context.Database.GetCollection<BsonDocument>(name).Find(Builders<BsonDocument>.Filter.Empty).ToListAsync())
            {
                Assert.DoesNotContain(password, document.ToJson(), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task AnEmptyDatabase_WithThePassword_ShouldGetTheAccountWithThatTemporaryPassword_ForSevenDays()
    {
        var context = mongo.NewContext();
        var clock = new MutableTimeProvider(DateTimeOffset.UtcNow);

        var result = await StartUp(context, clock).RunAsync(Address, " " + Given + " ", recovery: false);

        Assert.Equal(FirstTeamAccountOutcome.Created, result.Outcome);
        Assert.Equal(FirstTeamPasswordOutcome.Set, result.Password);
        Assert.Contains("Remove FIRST_TEAM_ACCOUNT_PASSWORD now.", result.LogLine, StringComparison.Ordinal);
        Assert.Null(result.Warning);
        var auth = new AuthService(context, Options.Create(new BatteryPassOptions()), clock: clock);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await auth.AuthenticateLoginAsync(Address, Given)).Status);
        var line = Assert.Single(await PasswordAudit(context));
        Assert.Equal("Temporary password set at start (first team account).", line["message"].AsString);
        await AssertNeverStoredOrSaidAsync(context, result, Given);

        clock.Now = clock.Now.AddDays(AuthService.TemporaryPasswordDays).AddMinutes(1);
        Assert.Equal(LoginAuthenticationStatus.Invalid, (await auth.AuthenticateLoginAsync(Address, Given)).Status);
    }

    [Fact]
    public async Task AShortPassword_ShouldMakeTheAccountWithoutOne_AndSaySo()
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync(Address, "too-short", recovery: false);

        Assert.Equal(FirstTeamAccountOutcome.Created, result.Outcome);
        Assert.Equal(FirstTeamPasswordOutcome.TooShort, result.Password);
        Assert.Empty(await PasswordAudit(context));
        Assert.Equal(0, await context.Database!.GetCollection<BsonDocument>("passwordResetRequests").CountDocumentsAsync(Builders<BsonDocument>.Filter.Empty));
        Assert.DoesNotContain("too-short", result.LogLine, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePassword_ShouldDoNothing_WhenATeamAccountExists_WithoutRecovery()
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);

        var result = await StartUp(context).RunAsync(Address, Given, recovery: false);

        Assert.Equal(FirstTeamAccountOutcome.TeamAccountExists, result.Outcome);
        Assert.Equal(FirstTeamPasswordOutcome.None, result.Password);
        Assert.Empty(await PasswordAudit(context));
    }

    [Fact]
    public async Task Recovery_ShouldSetThePasswordOnTheExistingTeamAccount_AndTheOldOneShouldStopWorking()
    {
        var context = mongo.NewContext();
        await Users(context).InsertOneAsync(new BsonDocument
        {
            ["email"] = Address, ["name"] = "Lone Admin", ["roles"] = new BsonArray { AccessControlService.RoleAdmin },
            ["passwordHash"] = BCrypt.Net.BCrypt.HashPassword("the-forgotten-password-1", 4),
        });

        var result = await StartUp(context).RunAsync(Address.ToUpperInvariant(), Given, recovery: true);

        Assert.Equal(FirstTeamAccountOutcome.Recovery, result.Outcome);
        Assert.Equal(FirstTeamPasswordOutcome.Set, result.Password);
        var auth = AuthOn(context);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await auth.AuthenticateLoginAsync(Address, Given)).Status);
        Assert.Equal(LoginAuthenticationStatus.Invalid, (await auth.AuthenticateLoginAsync(Address, "the-forgotten-password-1")).Status);
        var line = Assert.Single(await PasswordAudit(context));
        Assert.Equal("Temporary password set at start (recovery).", line["message"].AsString);
        Assert.Equal(Address, line["entityId"].AsString);
        Assert.Equal("TEAM_ACCOUNT_RECOVERY is set: remove the recovery settings (TEAM_ACCOUNT_RECOVERY and FIRST_TEAM_ACCOUNT_PASSWORD) from the environment properties now.", result.Warning);
        await AssertNeverStoredOrSaidAsync(context, result, Given);

        Assert.True(await auth.ConsumeTemporaryPasswordAsync(Address, Given, "my-very-own-password-1"));
        Assert.Equal(LoginAuthenticationStatus.Authenticated, (await auth.AuthenticateLoginAsync(Address, "my-very-own-password-1")).Status);
    }

    [Fact]
    public async Task Recovery_ShouldSetEachValueOnce_SoARestartDoesNotResetAgain()
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);
        var first = await StartUp(context).RunAsync(Address, Given, recovery: true);
        var auth = AuthOn(context);
        Assert.True(await auth.ConsumeTemporaryPasswordAsync(Address, Given, "my-very-own-password-1"));

        var restart = await StartUp(context).RunAsync(Address, Given, recovery: true); // the settings were left in

        Assert.Equal(FirstTeamPasswordOutcome.Set, first.Password);
        Assert.Equal(FirstTeamPasswordOutcome.AlreadySet, restart.Password);
        Assert.NotNull(restart.Warning); // still warned at every start
        Assert.Equal(LoginAuthenticationStatus.Authenticated, (await auth.AuthenticateLoginAsync(Address, "my-very-own-password-1")).Status);
        Assert.Single(await PasswordAudit(context));

        var another = await StartUp(context).RunAsync(Address, "another-recovery-password-1", recovery: true); // a new value works again
        Assert.Equal(FirstTeamPasswordOutcome.Set, another.Password);
        Assert.Equal(LoginAuthenticationStatus.RequiresTemporaryPasswordChange, (await auth.AuthenticateLoginAsync(Address, "another-recovery-password-1")).Status);
        Assert.Equal(2, (await PasswordAudit(context)).Count);
        await AssertNeverStoredOrSaidAsync(context, another, "another-recovery-password-1");
    }

    [Theory]
    [InlineData("member")] // not on the team
    [InlineData("demo team")] // a demo account never acts as the team
    [InlineData("none")] // no account at all
    public async Task Recovery_ShouldRefuseAnyAccountThatIsNotATeamAccount(string what)
    {
        var context = mongo.NewContext();
        if (what != "none")
        {
            await Users(context).InsertOneAsync(new BsonDocument
            {
                ["email"] = Address, ["name"] = what, ["passwordHash"] = "kept",
                ["roles"] = new BsonArray { what == "member" ? AccessControlService.RoleNormalUser : AccessControlService.RoleAdmin },
                [ClusterRepository.DemoMark] = what == "demo team",
            });
        }

        var result = await StartUp(context).RunAsync(Address, Given, recovery: true);

        Assert.Equal(what == "none" ? FirstTeamAccountOutcome.RecoveryNoSuchAccount : FirstTeamAccountOutcome.RecoveryNotATeamAccount, result.Outcome);
        Assert.Equal(FirstTeamPasswordOutcome.None, result.Password);
        Assert.Empty(await Audit(context));
        Assert.Equal(0, await context.Database!.GetCollection<BsonDocument>("passwordResetRequests").CountDocumentsAsync(Builders<BsonDocument>.Filter.Empty));
        if (what != "none")
        {
            Assert.Equal("kept", (await Users(context).Find(Builders<BsonDocument>.Filter.Empty).SingleAsync())["passwordHash"].AsString);
        }
    }

    [Theory]
    [InlineData(null, FirstTeamPasswordOutcome.Missing)]
    [InlineData("short", FirstTeamPasswordOutcome.TooShort)]
    public async Task Recovery_WithoutAUsablePassword_ShouldChangeNothing(string? password, FirstTeamPasswordOutcome outcome)
    {
        var context = mongo.NewContext();
        await StartUp(context).RunAsync(Address);

        var result = await StartUp(context).RunAsync(Address, password, recovery: true);

        Assert.Equal(outcome, result.Password);
        Assert.StartsWith("Recovery did nothing", result.LogLine, StringComparison.Ordinal);
        Assert.Empty(await PasswordAudit(context));
    }

    [Fact]
    public async Task APasswordWithoutTheAddress_ShouldBeIgnored_AndSaidSo()
    {
        var context = mongo.NewContext();

        var result = await StartUp(context).RunAsync(null, Given, recovery: true);

        Assert.Equal(FirstTeamAccountOutcome.NotSet, result.Outcome);
        Assert.Equal("FIRST_TEAM_ACCOUNT_PASSWORD is ignored without FIRST_TEAM_ACCOUNT_EMAIL.", result.LogLine);
        Assert.NotNull(result.Warning);
        Assert.Equal(0, await UserCount(context));
    }

    [Fact]
    public void TheDoc_ShouldSayHowToGetInWithoutEmail()
    {
        var doc = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs")))!, "docs", "passwords-without-e-mail.md"));

        Assert.Contains("FIRST_TEAM_ACCOUNT_PASSWORD", doc, StringComparison.Ordinal);
        Assert.Contains("TEAM_ACCOUNT_RECOVERY", doc, StringComparison.Ordinal);
        Assert.Contains("environment properties", doc, StringComparison.Ordinal);
    }
}
