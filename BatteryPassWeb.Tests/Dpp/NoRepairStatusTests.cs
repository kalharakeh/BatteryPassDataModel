using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Demo;
using BatteryPassWeb.Tests.Look;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package ET, item 13 (decision 135): Regulation (EU) 2023/1542 has no repair status (Annex XIII 4(c): original,
/// repurposed, re-used, remanufactured or waste) and asks for no repair record, so "Repaired" and the repair history are
/// gone. Every way in refuses "Repaired" with one plain sentence and changes nothing; no page shows a repair history to
/// any reader; an old pack document with a "Repairs" array still loads, and its entries stay stored, unread.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class NoRepairStatusTests(MongoFixture mongo)
{
    private static readonly ChangeSender NorthAdmin = ChangeSender.ClusterAdmin("north-admin@example.com", BatteryTesting.North);

    /// <summary>The text of an old repair entry, put straight into the database: no page may show it.</summary>
    private const string Marker = "OLD-REPAIR-ENTRY-135 module 4 replaced";

    [Theory]
    [InlineData("original")]
    [InlineData("re-used")]
    [InlineData("remanufactured")]
    [InlineData("repurposed")]
    [InlineData("waste")]
    public void ARepair_ShouldLeadToNoStatus_WhateverTheBatteryIs(string current)
    {
        Assert.Null(StatusChangeService.NewStatus(current, StatusEvent.Repaired));
    }

    [Fact]
    public void TheEnumMember_ShouldStayFirst_SoTheOthersKeepTheirNumbers()
    {
        Assert.Equal(0, (int)StatusEvent.Repaired);
        Assert.Equal(1, (int)StatusEvent.Waste);
        Assert.Equal(6, (int)StatusEvent.WasteUndone);
    }

    [Theory]
    [InlineData("team", false)]
    [InlineData("cluster admin", false)]
    [InlineData("team", true)] // an upload's check
    public async Task TheService_ShouldRefuseARepair_AndChangeNothing(string who, bool preview)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var values = await StatusChangeTests.CurrentAsync(rig);
        values["capacityFade"] = JsonValue.Create(6m);

        var result = await StatusChangeTests.Service(rig).ChangeAsync(who == "team" ? PublicationTesting.Team : NorthAdmin, rig.PackId, new StatusChange(StatusEvent.Repaired, values), preview: preview);

        Assert.Equal((true, StatusChangeService.RepairIsNoStatus, (PassportVersion?)null, (string?)null), (result.Found, result.Problem, result.Version, result.NewStatus));
        Assert.Contains("\"Correct the values\"", StatusChangeService.RepairIsNoStatus, StringComparison.Ordinal); // the way for a changed value
        await AssertOriginalAndUnchangedAsync(rig);
    }

    [Fact]
    public async Task TheTeamsStatusWindow_ShouldRefuseRepaired_InPlainWords()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var controller = BatteriesControllerTests.Controller(rig, await StatusPagesTests.WindowAsync(rig, ("capacityFade", "6")));

        var redirect = Assert.IsType<RedirectResult>(await controller.ChangeStatus(rig.PackId, nameof(StatusEvent.Repaired), CancellationToken.None));

        Assert.Equal($"{BatteryPages.BatteryHref(rig.PackId)}#status", redirect.Url);
        Assert.Equal($"Nothing was changed: {StatusChangeService.RepairIsNoStatus}.", controller.TempData[BatteriesController.CardErrorKey]);
        await AssertOriginalAndUnchangedAsync(rig);
    }

    [Fact]
    public async Task TheClusterAdminsStatusWindow_ShouldRefuseRepaired_InPlainWords()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await new ClusterRepository(rig.Context).UpsertClusterMembershipAsync("north-admin@example.com", BatteryTesting.North, "clusterAdmin");
        var controller = StatusPagesTests.ClusterController(rig, "north-admin@example.com", await StatusPagesTests.WindowAsync(rig, ("capacityFade", "6")));

        var redirect = Assert.IsType<RedirectResult>(await controller.ChangeStatus(rig.PackId, nameof(StatusEvent.Repaired), CancellationToken.None));

        Assert.Equal($"{ClusterBatteryPages.BatteryHref(rig.PackId)}#status", redirect.Url);
        Assert.Equal($"Nothing was changed: {StatusChangeService.RepairIsNoStatus}.", controller.TempData[BatteriesController.CardErrorKey]);
        await AssertOriginalAndUnchangedAsync(rig);
    }

    [Fact]
    public async Task TheStatusWindow_ShouldOfferNoRepair_ToTheTeamOrTheClusterAdmin()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();

        var team = (await BatteryTesting.Pages(rig).BatteryAsync(rig.PackId))!;
        var admin = (await ClusterBatteryPagesTests.Pages(rig).BatteryAsync(NorthAdmin, rig.PackId))!;

        Assert.All(new[] { team.Status!, admin.Status! }, card => Assert.DoesNotContain(card.Choices, choice => choice.What == StatusEvent.Repaired || choice.Label.Contains("Repair", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("Original", BatterySections.StatusHint(team.Status!));
        Assert.Contains(team.Sections, section => section.Id == "status" && section.Title == "Status");
        Assert.Contains(admin.Sections, section => section.Id == "status" && section.Title == "Status");
    }

    [Theory]
    [InlineData("page")]
    [InlineData("api")]
    public async Task AnUploadWithReasonRepair_ShouldBeRefused_InPlainWords(string channel)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var file = UploadServiceTests.File($$"""{ "batterySerialNumber": "{{UploadServiceTests.Serial(rig)}}", "reason": "repair", "repairDescription": "Fan replaced.", "repairDate": "2026-10-20", "values": { "capacityFade": 6 } }""");

        if (channel == "page")
        {
            // The battery page's check reads its one entry first: the file's problem, and nothing to save.
            var check = await UploadServiceTests.Service(rig).CheckBatteryFileAsync(PublicationTesting.Team, rig.PackId, "repair.json", Encoding.UTF8.GetBytes(file));
            Assert.Equal((NativeUploadFormat.RepairIsNoStatus, (string?)null), (check.Problem, check.CheckId));
            Assert.Empty(check.Batteries);
        }
        else
        {
            var battery = Assert.Single((await UploadServiceTests.Service(rig).RunAsync(PublicationTesting.Team, JsonNode.Parse(file), "api", null, preview: false)).Batteries);
            Assert.Equal((UploadService.Refused, NativeUploadFormat.RepairIsNoStatus), (battery.Outcome, battery.Problem));
            Assert.Null(battery.Status);
        }

        await AssertOriginalAndUnchangedAsync(rig);
    }

    [Fact]
    public async Task AnOldPackWithRepairs_ShouldStillLoad_AndKeepItsEntriesStored()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var packs = rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs);
        await packs.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", rig.PackId), Builders<BsonDocument>.Update.Set("Repairs", OldRepairs()));

        var sources = await rig.Store.LoadSourcesAsync(rig.PackId);
        var pack = await rig.Store.GetAsync<BatteryPack>(rig.PackId);

        Assert.NotNull(sources);
        Assert.Equal([Marker, "OLD-REPAIR-ENTRY-135 correction"], pack!.Repairs.Select(entry => entry.Description)); // read as storage only
        Assert.Equal(2, sources.Pack.Repairs.Count);

        // An accepted change later leaves the old entries as they were (decision 135: left in the database, not read).
        var values = await StatusChangeTests.CurrentAsync(rig);
        values["powerFade"] = JsonValue.Create(3);
        Assert.Null((await StatusChangeTests.Service(rig).ChangeAsync(PublicationTesting.Team, rig.PackId, new StatusChange(StatusEvent.Corrected, values))).Problem);
        var stored = await packs.Find(Builders<BsonDocument>.Filter.Eq("_id", rig.PackId)).SingleAsync();
        Assert.Equal(2, stored["Repairs"].AsBsonArray.Count);
        Assert.Equal(Marker, stored["Repairs"][0]["Description"].AsString);
        Assert.Equal("original", StatusChangeService.CurrentStatus((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!));
    }

    public static TheoryData<ReaderRole> EveryReaderRole()
    {
        var roles = new TheoryData<ReaderRole>();
        foreach (var role in Enum.GetValues<ReaderRole>())
        {
            roles.Add(role);
        }

        return roles;
    }

    [Theory]
    [MemberData(nameof(EveryReaderRole))]
    public async Task TheDetailPage_ShouldLoadForEveryReader_WithOldRepairsStored(ReaderRole role)
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        await rig.Context.Database!.GetCollection<BsonDocument>(DppStore.Packs)
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", rig.PackId), Builders<BsonDocument>.Update.Set("Repairs", OldRepairs()));

        var page = await PassportPagesTests.Pages(rig).DetailAsync(Reader.With("reader", role, BatteryTesting.North), PassportPagesTests.Identifier(rig));
        var summary = await PassportPagesTests.Pages(rig).SummaryAsync(Reader.With("reader", role, BatteryTesting.North), PassportPagesTests.Identifier(rig));

        Assert.NotNull(page);
        Assert.NotNull(summary);
    }

    [Fact]
    public void ThePageModels_ShouldCarryNoRepairHistory()
    {
        foreach (var model in new[] { typeof(PassportPage), typeof(StatusCardView), typeof(BatteryPage), typeof(ClusterBatteryPage) })
        {
            Assert.DoesNotContain(model.GetProperties(), property =>
                property.Name.Contains("Repair", StringComparison.Ordinal)
                || property.PropertyType == typeof(RepairEntry)
                || property.PropertyType.GetGenericArguments().Contains(typeof(RepairEntry)));
        }
    }

    [Fact]
    public void TheViewsAndTheScript_ShouldDrawNoRepairHistoryAndAskNoRepair()
    {
        foreach (var view in new[] { "_PassportTabs.cshtml", "_StatusCard.cshtml", "_StatusDialog.cshtml" })
        {
            var folder = view == "_PassportTabs.cshtml" ? "Passport" : "Batteries";
            var text = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", folder, view));
            foreach (var gone in new[] { "Repair history", "Repairs", "repairDate", "repairDescription", "IsCorrection", "note-dialog", "Add a note" })
            {
                Assert.DoesNotContain(gone, text, StringComparison.Ordinal);
            }
        }

        var script = File.ReadAllText(DppTestFiles.RepoFile("web", "wwwroot", "js", "bp-status-change.js"));
        Assert.DoesNotContain("Repaired", script, StringComparison.Ordinal);
        Assert.DoesNotContain("data-status-repair", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryReadersPages_ShouldShowNoRepairHistory_EvenWithOldEntriesStored()
    {
        var context = mongo.NewContext();
        await using var site = await ShellSite.StartAsync(context);
        await site.Services.GetRequiredService<BatteryPassWeb.Dpp.Demo.DemoDataService>().ResetAsync(DemoRig.Who);
        await ToDoPageViewTests.AddTeamAsync(site);
        var pack = (await site.Services.GetRequiredService<DppStore>().FindPacksBySerialNumberAsync("DEMO-C7M-0001")).Single();
        await context.Database!.GetCollection<BsonDocument>(DppStore.Packs)
            .UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", pack.Id), Builders<BsonDocument>.Update.Set("Repairs", OldRepairs()));
        var detail = PassportPages.DetailHref(pack.Values["uniqueProductIdentifier"].Value!.GetValue<string>());

        // One account for every reader an account can be (the EU registry reads by token only, without these pages).
        string?[] readers =
        [
            null, ToDoPageViewTests.Team, "demo.north.user@example.test", "demo.north.admin@example.test", "demo.south.user@example.test",
            "demo.notified-body@example.test", "demo.msa@example.test", "demo.commission@example.test", "demo.repair@example.test",
            "demo.recycling@example.test", "demo.treatment@example.test",
        ];
        foreach (var reader in readers)
        {
            var (status, body, _) = await site.GetAsync(detail, reader, accept: "text/html");

            Assert.True(reader is null || status == HttpStatusCode.OK, $"{reader}: {status}");
            Assert.DoesNotContain("Repair history", body, StringComparison.Ordinal);
            Assert.DoesNotContain("OLD-REPAIR-ENTRY-135", body, StringComparison.Ordinal);
        }

        foreach (var (page, reader) in new[] { (BatteryPages.BatteryHref(pack.Id), ToDoPageViewTests.Team), (ClusterBatteryPages.BatteryHref(pack.Id), "demo.north.admin@example.test") })
        {
            var (status, body, _) = await site.GetAsync(page, reader, accept: "text/html");

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Contains("id=\"status-dialog\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Repair history", body, StringComparison.Ordinal);
            Assert.DoesNotContain("OLD-REPAIR-ENTRY-135", body, StringComparison.Ordinal);
            Assert.DoesNotContain("value=\"Repaired\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("repairDescription", body, StringComparison.Ordinal);
        }
    }

    /// <summary>A "Repairs" array as the app stored it before decision 135: a repair and a "Correction" note.</summary>
    private static BsonArray OldRepairs() =>
    [
        new BsonDocument
        {
            ["Date"] = "2026-10-20", ["Description"] = Marker, ["RecordedBy"] = "team@example.com", ["RecordedAs"] = "Team",
            ["IsCorrection"] = false, ["RecordedAtUtc"] = new BsonDateTime(new DateTime(2026, 10, 20, 9, 0, 0, DateTimeKind.Utc)),
        },
        new BsonDocument
        {
            ["Date"] = "2026-10-21", ["Description"] = "OLD-REPAIR-ENTRY-135 correction", ["RecordedBy"] = "north-admin@example.com", ["RecordedAs"] = "ClusterAdmin",
            ["IsCorrection"] = true, ["RecordedAtUtc"] = new BsonDateTime(new DateTime(2026, 10, 21, 9, 0, 0, DateTimeKind.Utc)),
        },
    ];

    private static async Task AssertOriginalAndUnchangedAsync(PublicationRig rig)
    {
        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal("original", StatusChangeService.CurrentStatus(pack));
        Assert.Equal(4, pack.Values["capacityFade"].Value!["percentageValue"]!.GetValue<int>());
        Assert.Empty(pack.Repairs);
        Assert.Null(pack.Succession);
        Assert.Equal(1, await rig.Store.GetLatestVersionNumberAsync(rig.PackId));
        Assert.Equal(0, await rig.Context.Database!.GetCollection<BsonDocument>("applicationAuditEvents")
            .CountDocumentsAsync(Builders<BsonDocument>.Filter.Eq("eventType", StatusChangeService.ChangedEvent)));
    }
}
