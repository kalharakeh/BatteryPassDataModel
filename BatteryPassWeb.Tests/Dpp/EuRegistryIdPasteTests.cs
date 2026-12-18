using System.Reflection;
using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Tests.Demo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using static BatteryPassWeb.Tests.Dpp.SmallLetterSerialTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package R4, row R4c (G42): the registry returns a URI per battery, only when the whole submission succeeds. The field
/// is "Registry ID (URI)" (at most 200 characters, a URI), and the team pastes the dashboard's export (UPI and URI per
/// line) to set them in one go: what matched is set and logged, the rest is listed with its reason and changes nothing.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuRegistryIdPasteTests(MongoFixture mongo)
{
    private static readonly string Today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private const string Who = "team@example.com";

    private static string Upi(BatteryPack pack) => Text(pack, "uniqueProductIdentifier")!;

    /// <summary>Two published real batteries, a trial battery with a test ID, a real draft and the demo batteries.</summary>
    private async Task<(DemoRig Rig, BatteryPack One, BatteryPack Two, BatteryPack Trial, string DemoUpi, string DraftUpi)> RigAsync()
    {
        var (rig, pool, c7) = await SeededAsync(mongo);
        var one = await PublishedAsync(rig, c7, "VPC8C05-00001");
        var two = await PublishedAsync(rig, c7, "VPC8C05-00002");
        var released = await pool.ReleaseAsync(DemoRig.Who, new ReleaseRequest("PO trial", null, [], "TRY-0001", IsDemo: true));
        Assert.True(released.Done, released.Problem);
        var created = await rig.Services.GetRequiredService<PackCreationService>().CreateAsync(ChangeSender.Team(DemoRig.Who), NewBattery(c7, "TRY-0001"));
        await ExampleValuesTests.ReplaceExamplesAsync(rig, created.Pack!.Id);
        Assert.NotNull((await rig.Services.GetRequiredService<PublicationService>().PublishAsync(ChangeSender.Team(DemoRig.Who), created.Pack.Id)).Version);
        var draftReleased = await pool.ReleaseAsync(DemoRig.Who, List("PO draft", "VPC8C05-00003"));
        Assert.True(draftReleased.Done, draftReleased.Problem);
        var draft = await rig.Services.GetRequiredService<PackCreationService>().CreateAsync(ChangeSender.Team(DemoRig.Who), NewBattery(c7, "VPC8C05-00003"));
        Assert.NotNull(draft.Pack);
        var rows = (await rig.Services.GetRequiredService<BatteryPages>().TeamListAsync(null)).Rows;
        var demo = rows.First(row => row.IsDemo && row.Active is not null);
        return (rig, one, two, (await rig.Store.GetAsync<BatteryPack>(created.Pack.Id))!, demo.Identifier, Text(draft.Pack!, "uniqueProductIdentifier")!);
    }

    // ---- the field and its words --------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://registry.example/ids/0001", true)]
    [InlineData("urn:eu:dpp:registry:0001", true)]
    [InlineData("did:web:registry.example:0001", false)]
    [InlineData("EU-REG-0001", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("/ids/0001", false)]
    [InlineData("C:\\ids\\0001", false)]
    [InlineData("https://registry.example/a b", false)]
    [InlineData("https://", false)]
    public void ARegistryId_ShouldBeAUri_WithAScheme(string text, bool expected) =>
        Assert.Equal(expected, RegistryIdPaste.IsRegistryId(text));

    [Fact]
    public void ARegistryId_ShouldBeAtMostTwoHundredCharacters()
    {
        var at200 = "https://registry.example/" + new string('a', 200 - "https://registry.example/".Length);

        Assert.Equal(200, at200.Length);
        Assert.True(RegistryIdPaste.IsRegistryId(at200));
        Assert.False(RegistryIdPaste.IsRegistryId(at200 + "a"));
    }

    [Fact]
    public void TheCard_ShouldCallTheFieldRegistryIdUri()
    {
        var card = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "_RegistryCard.cshtml"));

        Assert.Contains("<span>Registry ID (URI)</span>", card, StringComparison.Ordinal);
        Assert.DoesNotContain("<span>Registration ID</span>", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Registration ID <strong>", card, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "https://registry.example/ids/1", "Give the day it was registered: today or a day before.")]
    [InlineData("2026-11-02", "  ", RegistryIdPaste.TypeAnId)]
    [InlineData("2026-11-02", "EU-REG-0001", RegistryIdPaste.TypeAnId)]
    public async Task TheSingleForm_ShouldAskForADayAndAUri(string on, string id, string problem)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        Assert.Equal(problem, await BatteryTesting.Pages(rig).RecordRegistryAsync(Who, rig.PackId, on, id));
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Registry);
    }

    [Fact]
    public async Task TheSingleForm_ShouldRefuseAnIdOver200Characters()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        Assert.Equal(RegistryIdPaste.TypeAnId, await BatteryTesting.Pages(rig).RecordRegistryAsync(Who, rig.PackId, "2026-11-02", "https://registry.example/" + new string('a', 200)));
    }

    [Fact]
    public async Task ARecordFromBefore_WithAnIdThatIsNotAUri_ShouldStillShow_AndKeepItsId()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await rig.Store.SetRegistryAsync(rig.PackId, new RegistryRecord { RegisteredOn = "2026-11-02", RegistrationId = "EU-REG-0001", RecordedBy = Who, RecordedAtUtc = DateTime.UtcNow });

        var page = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;

        Assert.Equal("EU-REG-0001", page.Registry!.Record!.RegistrationId); // stored as before
        Assert.Equal(0, (await BatteryTesting.Pages(rig).TeamListAsync(null)).NotInTheRegistry);
    }

    // ---- reading the paste -------------------------------------------------------------------------------------

    [Fact]
    public void ThePaste_ShouldTakeTabSemicolonAndCommaLines_AndSkipAHeaderAndBlankLines()
    {
        const string A = "https://www.sib-scania-eubp.eu/25S/UN778474481-VPC8C05-00001";
        const string B = "https://www.sib-scania-eubp.eu/25S/UN778474481-VPC8C05-00002";
        const string C = "https://www.sib-scania-eubp.eu/25S/UN778474481-VPC8C05-00003";
        var text = "\uFEFFUPI,Registry ID\r\n"
            + $"{A},https://registry.example/ids/1\r\n"
            + "\r\n"
            + $"{B};https://registry.example/ids/2\n"
            + $"\"{C}\"\t\"https://registry.example/ids/3\"\textra\tcolumns\n";

        var lines = RegistryIdPaste.Parse(text);

        Assert.Equal(
            [(2, A, "https://registry.example/ids/1"), (4, B, "https://registry.example/ids/2"), (5, C, "https://registry.example/ids/3")],
            lines.Select(line => (line.Number, line.Upi!, line.RegistryId!)));
        Assert.All(lines, line => Assert.Null(line.Problem));
    }

    [Fact]
    public void ALineThatIsNotAUpiAndAUri_ShouldBeReportedWithItsLineNumber()
    {
        var lines = RegistryIdPaste.Parse("https://a.example/25S/UN778474481-X-1\nonly one part\nhttps://a.example/25S/UN778474481-X-2,not a uri\n");

        Assert.Equal([1, 2, 3], lines.Select(line => line.Number));
        Assert.Equal(RegistryIdPaste.NeedsTwoParts, lines[0].Problem); // a UPI alone
        Assert.Equal(RegistryIdPaste.NeedsTwoParts, lines[1].Problem);
        Assert.Equal(RegistryIdPaste.NotAUri, lines[2].Problem);
    }

    [Fact]
    public void AFirstLineWithAnItemAndAUri_ShouldBeABatterysLine_NotAHeader()
    {
        var lines = RegistryIdPaste.Parse("UN778474481-VPC8C05-00001,urn:eu:dpp:registry:0001\nUPI,Registry ID\n");

        Assert.Equal([1, 2], lines.Select(line => line.Number));
        Assert.Equal(("UN778474481-VPC8C05-00001", "urn:eu:dpp:registry:0001", null), (lines[0].Upi, lines[0].RegistryId, lines[0].Problem));
        Assert.NotNull(lines[1].Problem); // a header is only ever the first line
    }

    [Fact]
    public void AHeaderLine_ShouldBeSkippedOnlyAsTheFirstLine()
    {
        var lines = RegistryIdPaste.Parse("uniqueProductIdentifier;uniqueRegistryIdentifier\nUPI;URI\n");

        Assert.Single(lines); // the second "header" is a line that can't be read
        Assert.Equal(2, lines[0].Number);
        Assert.NotNull(lines[0].Problem);
    }

    // ---- setting the IDs -------------------------------------------------------------------------------------

    [Fact]
    public async Task AMixOfGoodAndBadLines_ShouldSetTheGoodOnes_AndListTheRestWithTheirReason()
    {
        var (rig, one, two, trial, demoUpi, draftUpi) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();
        var paste = string.Join('\n',
            "UPI,Registry ID",
            $"{Upi(one)},https://registry.example/ids/1",
            $"{Upi(two)};https://registry.example/ids/2",
            "https://www.sib-scania-eubp.eu/25S/UN778474481-NOSUCH-1\thttps://registry.example/ids/3",
            $"{Upi(trial)},https://registry.example/ids/4",
            $"{demoUpi},https://registry.example/ids/5",
            $"{draftUpi},https://registry.example/ids/6",
            $"{Upi(one)},https://registry.example/ids/7",
            "garbage");

        var result = await pages.RecordRegistryIdsAsync(Who, paste, Today);

        Assert.Null(result.Problem);
        Assert.Equal((2, 0, 6), (result.Set, result.Unchanged, result.NotChanged));
        var byLine = result.Lines.ToDictionary(line => line.Number);
        Assert.Equal(RegistryPasteOutcome.Set, byLine[2].Outcome);
        Assert.Equal(RegistryPasteOutcome.Set, byLine[3].Outcome);
        Assert.Equal("No battery has this UPI.", byLine[4].Message);
        Assert.Equal(BatteryPages.TestBatteryNotRegistered, byLine[5].Message);
        Assert.Equal(RegistryIdPaste.DemoBattery, byLine[6].Message);
        Assert.Equal(RegistryIdPaste.NoActivePassport, byLine[7].Message);
        Assert.StartsWith("Already recorded with another ID", byLine[8].Message, StringComparison.Ordinal); // set a line before, in this paste
        Assert.Equal(RegistryIdPaste.NeedsTwoParts, byLine[9].Message);
        Assert.Equal(RegistryPasteOutcome.NotChanged, byLine[9].Outcome);

        var first = (await rig.Store.GetAsync<BatteryPack>(one.Id))!.Registry!;
        Assert.Equal((Today, "https://registry.example/ids/1", Who), (first.RegisteredOn, first.RegistrationId, first.RecordedBy));
        Assert.Equal("https://registry.example/ids/2", (await rig.Store.GetAsync<BatteryPack>(two.Id))!.Registry!.RegistrationId);
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(trial.Id))!.Registry);
        Assert.All(await rig.Store.ListAsync<BatteryPack>(), pack => Assert.True(pack.Registry is null || pack.Id == one.Id || pack.Id == two.Id));
    }

    [Fact]
    public async Task EachIdSet_ShouldBeInTheAuditLog_WithTheBatteryAndTheId()
    {
        var (rig, one, two, _, _, _) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        await pages.RecordRegistryIdsAsync(Who, $"{Upi(one)},https://registry.example/ids/1\n{Upi(two)},https://registry.example/ids/2\n{Upi(two)},https://registry.example/ids/9", Today);

        var entries = await rig.Database.GetCollection<BsonDocument>("applicationAuditEvents")
            .Find(Builders<BsonDocument>.Filter.Eq("eventType", BatteryPages.RegistryRecordedEvent)).SortBy(entry => entry["_id"]).ToListAsync();
        Assert.Equal(2, entries.Count); // the refused third line left no entry
        Assert.Equal([one.Id, two.Id], entries.Select(entry => entry["entityId"].AsString));
        Assert.Contains("https://registry.example/ids/1", entries[0]["message"].AsString, StringComparison.Ordinal);
        Assert.Equal("https://registry.example/ids/2", entries[1]["metadata"]["registrationId"].AsString);
        Assert.True(entries[1]["metadata"]["before"].IsBsonNull);
        Assert.Equal(Who, entries[0]["actor"].AsString);
    }

    [Fact]
    public async Task ABatteryAlreadyRegistered_ShouldChangeNothing_WhateverTheIdPasted()
    {
        var (rig, one, two, _, _, _) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();
        Assert.Null(await pages.RecordRegistryAsync(Who, one.Id, "2026-11-02", "https://registry.example/ids/1"));
        Assert.Null(await pages.RecordRegistryAsync(Who, two.Id, "2026-11-02", "https://registry.example/ids/2"));
        var before = await rig.Database.GetCollection<BsonDocument>("applicationAuditEvents").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty);

        var result = await pages.RecordRegistryIdsAsync(Who, $"{Upi(one)},https://registry.example/ids/1\n{Upi(two)},https://registry.example/ids/OTHER", Today);

        Assert.Equal((0, 1, 1), (result.Set, result.Unchanged, result.NotChanged));
        Assert.Equal(RegistryPasteOutcome.Unchanged, result.Lines[0].Outcome);
        Assert.Equal("Already recorded with this ID. Nothing changed.", result.Lines[0].Message);
        Assert.Equal("Already recorded with another ID (https://registry.example/ids/2). Nothing changed; correct it on the battery's page.", result.Lines[1].Message);
        Assert.Equal("2026-11-02", (await rig.Store.GetAsync<BatteryPack>(one.Id))!.Registry!.RegisteredOn); // the day isn't touched
        Assert.Equal("https://registry.example/ids/2", (await rig.Store.GetAsync<BatteryPack>(two.Id))!.Registry!.RegistrationId);
        Assert.Equal(before, await rig.Database.GetCollection<BsonDocument>("applicationAuditEvents").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty));
    }

    [Fact]
    public async Task OneIdOnTwoBatteries_ShouldBeSetOnTheFirstOnly()
    {
        var (rig, one, two, _, _, _) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        var result = await pages.RecordRegistryIdsAsync(Who, $"{Upi(one)},https://registry.example/ids/1\n{Upi(two)},https://registry.example/ids/1", Today);

        Assert.Equal((1, 0, 1), (result.Set, result.Unchanged, result.NotChanged));
        Assert.Equal(RegistryIdPaste.IdOnAnotherBattery, result.Lines[1].Message);
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(two.Id))!.Registry);
    }

    [Fact]
    public async Task ThePasteMatchesTheUpi_WithoutRegardToCapitals_AndAnotherSitesAddressMatchesNothing()
    {
        var (rig, one, two, _, _, _) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();
        var other = Upi(two).Replace("sib-scania-eubp.eu", "other.example", StringComparison.Ordinal);

        var result = await pages.RecordRegistryIdsAsync(Who, $"{Upi(one).ToUpperInvariant()},https://registry.example/ids/1\n{other},https://registry.example/ids/2", Today);

        Assert.Equal((1, 0, 1), (result.Set, result.Unchanged, result.NotChanged));
        Assert.Equal("No battery has this UPI.", result.Lines[1].Message);
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(two.Id))!.Registry);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12 Nov 2026")]
    [InlineData("2999-01-01")]
    public async Task ABadDay_ShouldChangeNothingAtAll(string day)
    {
        var (rig, one, _, _, _, _) = await RigAsync();
        using var __ = rig;

        var result = await rig.Services.GetRequiredService<BatteryPages>().RecordRegistryIdsAsync(Who, $"{Upi(one)},https://registry.example/ids/1", day);

        Assert.Equal("Give the day it was registered: today or a day before.", result.Problem);
        Assert.Empty(result.Lines);
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(one.Id))!.Registry);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n \n")]
    public async Task NothingPasted_ShouldAskForTheExport(string paste)
    {
        var (rig, _, _, _, _, _) = await RigAsync();
        using var __ = rig;

        var result = await rig.Services.GetRequiredService<BatteryPages>().RecordRegistryIdsAsync(Who, paste, Today);

        Assert.Equal(RegistryIdPaste.NothingPasted, result.Problem);
    }

    [Fact]
    public async Task TooManyLines_ShouldChangeNothing()
    {
        var (rig, one, _, _, _, _) = await RigAsync();
        using var __ = rig;
        var paste = string.Join('\n', Enumerable.Range(1, RegistryIdPaste.MostLines + 1).Select(number => $"{Upi(one)},https://registry.example/ids/{number}"));

        var result = await rig.Services.GetRequiredService<BatteryPages>().RecordRegistryIdsAsync(Who, paste, Today);

        Assert.Equal(RegistryIdPaste.TooManyLines, result.Problem);
        Assert.Null((await rig.Store.GetAsync<BatteryPack>(one.Id))!.Registry);
    }

    [Fact]
    public async Task APastedId_ShouldTakeAwayTheBatteryFromTheNotInTheRegistryList()
    {
        var (rig, one, two, _, _, _) = await RigAsync();
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();
        Assert.Equal(2, (await pages.TeamListAsync(null)).NotInTheRegistry);

        await pages.RecordRegistryIdsAsync(Who, $"{Upi(one)},https://registry.example/ids/1", Today);

        var list = await pages.TeamListAsync(null, onlyNotInTheRegistry: true);
        Assert.Equal([two.Id], list.Rows.Select(row => row.PackId));
        Assert.Equal([Upi(two)], (await pages.RegistrationItemsAsync()).Items.Select(item => item.UniqueProductIdentifier));
    }

    // ---- the page and who may use it -------------------------------------------------------------------------------

    [Fact]
    public void ThePasteRoutes_ShouldBeTheTeamsOnly_AndThePostShouldCheckTheForm()
    {
        var get = typeof(BatteriesController).GetMethods().Single(method => method.Name == "RegistryIds" && method.GetCustomAttribute<HttpGetAttribute>() is not null);
        var post = typeof(BatteriesController).GetMethods().Single(method => method.Name == "RegistryIds" && method.GetCustomAttribute<HttpPostAttribute>() is not null);

        Assert.Equal("registry-ids", get.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Equal("registry-ids", post.GetCustomAttribute<HttpPostAttribute>()!.Template);
        Assert.NotNull(post.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.Equal("AdminOnly", typeof(BatteriesController).GetCustomAttribute<AuthorizeAttribute>()!.Policy);
        Assert.Null(get.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Null(post.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task ThePage_ShouldShowTheForm_AndThePostShouldShowWhatWasMatchedAndWhatWasNot()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var form = Assert.IsType<ViewResult>(BatteriesControllerTests.Controller(rig, new Dictionary<string, string>()).RegistryIds());
        var empty = Assert.IsType<RegistryIdsPage>(form.Model);
        Assert.Null(empty.Result);
        Assert.Equal(Today, empty.Today);

        var posted = Assert.IsType<ViewResult>(await BatteriesControllerTests.Controller(rig, new Dictionary<string, string>())
            .RegistryIds("https://nowhere.example/25S/UN778474481-X-1,https://registry.example/ids/1", Today, CancellationToken.None));
        var page = Assert.IsType<RegistryIdsPage>(posted.Model);
        Assert.Equal((0, 0, 1), (page.Result!.Set, page.Result.Unchanged, page.Result.NotChanged));
        Assert.Equal("https://nowhere.example/25S/UN778474481-X-1,https://registry.example/ids/1", page.Pasted); // kept, to fix and paste again
    }

    [Fact]
    public void TheListAndThePage_ShouldLeadToThePaste_AndTheViewShouldNameTheOutcomes()
    {
        var list = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "Batteries.cshtml"));
        var view = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "RegistryIds.cshtml"));

        Assert.Contains("/admin/batteries/registry-ids", list, StringComparison.Ordinal);
        Assert.Contains("method=\"post\"", view, StringComparison.Ordinal);
        Assert.Contains("Html.AntiForgeryToken()", view, StringComparison.Ordinal);
        Assert.Contains("name=\"pasted\"", view, StringComparison.Ordinal);
        Assert.Contains("Registry ID (URI)", view, StringComparison.Ordinal);
        Assert.Contains("data-registry-set", view, StringComparison.Ordinal);
        Assert.Contains("data-registry-not-changed", view, StringComparison.Ordinal);
    }
}
