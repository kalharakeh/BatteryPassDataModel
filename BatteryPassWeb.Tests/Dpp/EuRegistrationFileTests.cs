using System.IO.Compression;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Pages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using static BatteryPassWeb.Tests.Dpp.SmallLetterSerialTesting;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package R4, row R4a (G41, decision 94): the team uploads the EU's own registration file (JSON, the fields of the
/// registry's BatteriesSubmissionRequest) instead of typing from a "registry CSV". At most 50 batteries a file (the EU
/// takes 100); more than 50 give one zip with the files in order.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuRegistrationFileTests(MongoFixture mongo)
{
    private const string Base = "https://www.sib-scania-eubp.eu/25S/UN778474481-";

    private static RegistrationItem[] Items(int count) =>
        Enumerable.Range(1, count).Select(number => new RegistrationItem($"{Base}VPC8C05-{number:00000}", "VPC8C05", "VPC8C05-SWE-2026")).ToArray();

    [Fact]
    public async Task TheFile_ShouldBeTheEusRegistrationRequest_WithTheBatteryIdAsServed()
    {
        var (rig, real, _) = await EuRegistryTestBatteriesTests.RigAsync(mongo);
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        var batch = await pages.RegistrationItemsAsync();
        var json = JsonNode.Parse(EuRegistrationFile.Json(batch.Items))!.AsObject();

        Assert.Equal(["productGroup", "productSubGroup", "submissionItems"], json.Select(entry => entry.Key));
        Assert.Equal("BATTERIES", json["productGroup"]!.GetValue<string>());
        Assert.Equal("IND", json["productSubGroup"]!.GetValue<string>());
        var item = Assert.Single(json["submissionItems"]!.AsArray())!.AsObject();
        Assert.Equal(Text(real, "uniqueProductIdentifier"), item["uniqueProductIdentifier"]!.GetValue<string>());
        Assert.StartsWith($"{SmallLetterSerialTesting.Base}/25S/UN778474481-{EuRegistryTestBatteriesTests.RealSerial}", item["uniqueProductIdentifier"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("item", item["granularity"]!.GetValue<string>());
        Assert.All(item.Select(entry => entry.Key), key => Assert.Contains(key, new[] { "uniqueProductIdentifier", "granularity", "batchIdentifier", "modelIdentifier" }));
        Assert.False(string.IsNullOrWhiteSpace(item["modelIdentifier"]?.GetValue<string>())); // the model identifier (#10), as published
        Assert.Equal(0, batch.Skipped);
    }

    [Fact]
    public async Task TheFile_ShouldLeaveATestBatteryOut()
    {
        var (rig, real, trial) = await EuRegistryTestBatteriesTests.RigAsync(mongo);
        using var __ = rig;

        var batch = await rig.Services.GetRequiredService<BatteryPages>().RegistrationItemsAsync();

        Assert.Equal([Text(real, "uniqueProductIdentifier")], batch.Items.Select(item => item.UniqueProductIdentifier));
        Assert.DoesNotContain("TEST", EuRegistrationFile.Json(batch.Items), StringComparison.Ordinal);
        Assert.DoesNotContain(Text(trial, "uniqueProductIdentifier")!, EuRegistrationFile.Json(batch.Items), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABatteryRegisteredAlready_ShouldBeLeftOutOfTheFile()
    {
        var (rig, real, _) = await EuRegistryTestBatteriesTests.RigAsync(mongo);
        using var __ = rig;
        var pages = rig.Services.GetRequiredService<BatteryPages>();

        Assert.Null(await pages.RecordRegistryAsync("team@example.com", real.Id, DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), "https://registry.example/ids/1"));

        Assert.Empty((await pages.RegistrationItemsAsync()).Items);
    }

    [Theory]
    [InlineData(0, new int[0])]
    [InlineData(1, new[] { 1 })]
    [InlineData(50, new[] { 50 })]
    [InlineData(51, new[] { 50, 1 })]
    [InlineData(60, new[] { 50, 10 })]
    [InlineData(100, new[] { 50, 50 })]
    [InlineData(120, new[] { 50, 50, 20 })]
    public void TheBatteries_ShouldGoInFilesOfFifty_InOrder(int count, int[] sizes)
    {
        var items = Items(count);

        var files = EuRegistrationFile.Split(items);

        Assert.Equal(sizes, files.Select(file => file.Count));
        Assert.Equal(items, files.SelectMany(file => file));
        Assert.True(EuRegistrationFile.ItemsPerFile <= EuRegistrationFile.MostPerFile);
        Assert.Equal(100, EuRegistrationFile.MostPerFile); // the EU's limit
    }

    [Fact]
    public void TheFileNames_ShouldUseOnlyTheCharactersTheEuAllows_AndSayWhichPartIsWhich()
    {
        var day = new DateOnly(2026, 12, 7);

        Assert.Equal("eu-registration-2026-12-07.json", EuRegistrationFile.FileName(day));
        Assert.Equal("eu-registration-2026-12-07.zip", EuRegistrationFile.ZipName(day));
        Assert.Equal("eu-registration-2026-12-07-part-1-of-3.json", EuRegistrationFile.FileName(day, 1, 3));
        Assert.Matches("^[A-Za-z0-9._-]+$", EuRegistrationFile.FileName(day, 2, 3));
        Assert.Matches("^[A-Za-z0-9._-]+$", EuRegistrationFile.ZipName(day));
    }

    [Fact]
    public void MoreThanFiftyBatteries_ShouldGiveOneZip_WithAFilePerFiftyInOrder()
    {
        var bytes = EuRegistrationFile.Zip(Items(60), new DateOnly(2026, 12, 7));

        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(["eu-registration-2026-12-07-part-1-of-2.json", "eu-registration-2026-12-07-part-2-of-2.json"], zip.Entries.Select(entry => entry.FullName));
        var counts = zip.Entries.Select(entry => JsonNode.Parse(new StreamReader(entry.Open()).ReadToEnd())!["submissionItems"]!.AsArray().Count).ToArray();
        Assert.Equal([50, 10], counts);
        Assert.Equal($"{Base}VPC8C05-00051", JsonNode.Parse(new StreamReader(zip.Entries[1].Open()).ReadToEnd())!["submissionItems"]![0]!["uniqueProductIdentifier"]!.GetValue<string>());
    }

    [Fact]
    public void TheFileText_ShouldBePlainJson_WithTheAddressesWrittenAsTheyAre()
    {
        var text = EuRegistrationFile.Json([new RegistrationItem($"{Base}VPC8C05s-00001", null, null)]);

        Assert.Contains($"\"uniqueProductIdentifier\": \"{Base}VPC8C05s-00001\"", text, StringComparison.Ordinal); // no \u002B-style escapes in an address
        Assert.DoesNotContain("modelIdentifier", text, StringComparison.Ordinal); // left out when there is none
        Assert.DoesNotContain("batchIdentifier", text, StringComparison.Ordinal);
        Assert.False(text.StartsWith('\uFEFF'));
        Assert.DoesNotContain('\r', text); // the same file on every machine
    }

    [Fact]
    public void ABatterysItem_ShouldTakeItsUpiAndItsPublishedModelAndBatch_AndOnlyAnHttpsAddress()
    {
        JsonNode Core(string? upi, string? model, string? batch)
        {
            var core = new JsonObject();
            foreach (var (number, value) in new[] { (6, upi), (10, model), (1008, batch) })
            {
                if (value is null)
                {
                    continue;
                }

                var path = AttributeCatalog.ByNumber(number).Path.Split('.');
                JsonObject at = core;
                foreach (var part in path[..^1])
                {
                    at = (JsonObject)(at[part] ??= new JsonObject());
                }

                at[path[^1]] = value;
            }

            return core;
        }

        Assert.Equal(new RegistrationItem($"{Base}VPC8C05-00001", "VPC8C05", "VPC8C05-SWE-2026"), EuRegistrationFile.ItemOf(Core($"{Base}VPC8C05-00001", "VPC8C05", "VPC8C05-SWE-2026")));
        Assert.Equal(new RegistrationItem($"{Base}VPC8C05-00001", "VPC8C05", null), EuRegistrationFile.ItemOf(Core($"{Base}VPC8C05-00001", "VPC8C05", null)));
        Assert.Equal(new RegistrationItem($"{Base}VPC8C05-00001", null, "B1"), EuRegistrationFile.ItemOf(Core($"{Base}VPC8C05-00001", " ", "B1")));
        Assert.Null(EuRegistrationFile.ItemOf(Core("UN778474481-VPC8C05-00001", "VPC8C05", null))); // a short ID: the EU needs an https address
        Assert.Null(EuRegistrationFile.ItemOf(Core("http://www.example.eu/25S/UN778474481-VPC8C05-00001", "VPC8C05", null)));
        Assert.Null(EuRegistrationFile.ItemOf(Core("urn:test:battery:VPC8C05-6788", "VPC8C05", null)));
        Assert.Null(EuRegistrationFile.ItemOf(Core(null, "VPC8C05", null)));
        Assert.Null(EuRegistrationFile.ItemOf(Core($"https://a.example/{new string('x', 2000)}", null, null))); // at most 2000 characters
    }

    [Fact]
    public void TheCsv_ShouldBeGone()
    {
        // Nothing named for a CSV is left to call.
        Assert.Null(typeof(BatteriesController).GetMethod("RegistryCsv"));
        Assert.Null(typeof(BatteryPages).GetMethod("RegistryCsv"));
        Assert.Null(typeof(BatteryPages).GetMethod("NotInTheRegistryAsync"));
        Assert.Null(typeof(BatteryPages).Assembly.GetType("BatteryPassWeb.Dpp.Pages.RegistryLine"));
        Assert.DoesNotContain(
            typeof(BatteriesController).GetMethods().SelectMany(method => method.GetCustomAttributes<HttpGetAttribute>()),
            get => get.Template?.Contains("csv", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void ThePages_ShouldLinkTheFile_NotTheCsv_AndOnlyTheTeamMayDownloadIt()
    {
        var list = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Batteries", "Batteries.cshtml"));
        var action = typeof(BatteriesController).GetMethod("RegistrationFile")!;

        Assert.DoesNotContain("registry.csv", list, StringComparison.Ordinal);
        Assert.DoesNotContain("as CSV", list, StringComparison.Ordinal);
        Assert.Contains("/admin/batteries/registration-file", list, StringComparison.Ordinal);
        Assert.Equal("registration-file", action.GetCustomAttribute<HttpGetAttribute>()!.Template);
        Assert.Equal("AdminOnly", typeof(BatteriesController).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()!.Policy);
        Assert.Null(action.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>());
    }

    [Fact]
    public async Task TheController_ShouldGiveOneJsonFile_ForUpToFiftyBatteries_WithoutAByteOrderMark()
    {
        var rig = await PublicationTesting.RigAsync(mongo).WithClustersAsync();
        var upi = $"{SmallLetterSerialTesting.Base}/25S/UN778474481-VPC8C05-6788";
        await rig.Store.SetValuesAsync<BatteryPassWeb.Dpp.Store.BatteryPack>(rig.PackId, new Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue>
        {
            ["uniqueProductIdentifier"] = new() { Value = JsonValue.Create(upi)!, GeneratedAtUtc = rig.Clock.Now.UtcDateTime, Source = "system" },
        });
        Assert.Null((await rig.Publication.PublishAsync(PublicationTesting.Team, rig.PackId)).Problem);
        var controller = BatteriesControllerTests.Controller(rig, new Dictionary<string, string>());

        var result = Assert.IsType<FileContentResult>(await controller.RegistrationFile(new FixedClock(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)), CancellationToken.None));

        Assert.Equal("application/json; charset=utf-8", result.ContentType);
        Assert.Equal("eu-registration-2026-12-07.json", result.FileDownloadName);
        Assert.Equal((byte)'{', result.FileContents[0]); // no byte order mark
        Assert.Equal("private, no-store", controller.Response.Headers.CacheControl.ToString());
        var item = Assert.Single(JsonNode.Parse(result.FileContents)!["submissionItems"]!.AsArray())!;
        Assert.Equal(upi, item["uniqueProductIdentifier"]!.GetValue<string>());
    }

    [Fact]
    public async Task WithNothingToRegister_TheController_ShouldSendTheTeamBackToTheListAndSayWhy()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync(); // its ID (urn:test:…) isn't an https address
        var controller = BatteriesControllerTests.Controller(rig, new Dictionary<string, string>());

        var result = await controller.RegistrationFile(new FixedClock(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.Zero)), CancellationToken.None);

        Assert.Equal("/admin/batteries", Assert.IsType<RedirectResult>(result).Url);
        Assert.Equal(EuRegistrationFile.NothingToRegister, controller.TempData[ProductDataController.StatusKey]);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
