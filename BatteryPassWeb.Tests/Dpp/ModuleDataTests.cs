using System.Text;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>Decision 31: each battery's module list, typed or from the battery system's export, and who sees what of it.</summary>
public sealed class ModuleListTests
{
    // The shape of the battery system's export (metadata.identifiers.deviceIdentifiers), as in its sample files.
    internal static byte[] Export(string serial, string children = """
        [{ "serialNumber": "", "connectivityId": "MD-A9ASVW8", "position": 2 },
         { "serialNumber": "MOD-1", "connectivityId": "MD-15PA66R", "position": 1 }]
        """) => Encoding.UTF8.GetBytes($$"""
        { "version": "1", "metadata": { "identifiers": {
            "deviceIdentifiers": { "serialNumber": "{{serial}}", "connectivityId": "ST-ASMV6", "position": 1, "childrenIdentifiers": {{children}} },
            "parentIdentifiers": { "serialNumber": "VPY-00081", "connectivityId": "SY-J6KG" } } }, "values": {} }
        """);

    [Fact]
    public void AnExport_ShouldGiveItsModulesByPosition()
    {
        var (modules, problem) = ModuleList.FromExport(Export("VPC8C05-01036"), "vpc8c05-01036 ");

        Assert.Null(problem);
        Assert.Equal([1, 2], modules.Select(module => module.Position));
        Assert.Equal("MOD-1", modules[0].SerialNumber);
        Assert.Null(modules[1].SerialNumber); // the export's empty serial number is no serial number
        Assert.Equal("MD-A9ASVW8", modules[1].ConnectivityId);
    }

    [Fact]
    public void AnExportWithAByteOrderMark_ShouldBeRead()
    {
        var file = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Export("B-1")).ToArray();

        Assert.Null(ModuleList.FromExport(file, "B-1").Problem);
    }

    [Theory]
    [InlineData("OTHER-1", null, "the file is for battery OTHER-1, not B-1")]
    [InlineData("B-1", "[]", "the file lists no modules")]
    [InlineData("B-1", "[{ \"connectivityId\": \"MD-1\" }]", "a module in the file has no position")]
    [InlineData("B-1", "[{ \"position\": 1, \"serialNumber\": \"\" }]", "the module at position 1 needs a serial number or a connectivity ID")]
    [InlineData("B-1", "[{ \"position\": 1, \"connectivityId\": \"A\" }, { \"position\": 1, \"connectivityId\": \"B\" }]", "position 1 is listed twice")]
    public void AWrongExport_ShouldSayWhy(string serial, string? children, string expected)
    {
        var file = children is null ? Export(serial) : Export(serial, children);

        var (modules, problem) = ModuleList.FromExport(file, "B-1");

        Assert.Empty(modules);
        Assert.Equal(expected, problem);
    }

    [Fact]
    public void AFileThatIsntAnExport_ShouldSayWhy()
    {
        Assert.Equal("the file isn't a JSON export", ModuleList.FromExport(Encoding.UTF8.GetBytes("not json"), "B-1").Problem);
        Assert.StartsWith("the file has no module identifiers", ModuleList.FromExport(Encoding.UTF8.GetBytes("{}"), "B-1").Problem);
    }

    [Fact]
    public void TypedModules_ShouldReadOnePerLineAndRoundTrip()
    {
        var (modules, problem) = ModuleList.FromText("2; ; MD-2\r\n\r\n1\tMOD-1\tMD-1\n");

        Assert.Null(problem);
        Assert.Equal([1, 2], modules.Select(module => module.Position));
        Assert.Equal("1; MOD-1; MD-1\n2; ; MD-2", ModuleList.ToText(modules));
        Assert.Equal(modules.Count, ModuleList.FromText(ModuleList.ToText(modules)).Modules.Count);
        Assert.Empty(ModuleList.FromText("  ").Modules); // an empty list clears it
    }

    [Theory]
    [InlineData("1; MOD-1", "line 1 needs a position, a serial number and a connectivity ID, separated by semicolons")]
    [InlineData("first; MOD-1; MD-1", "line 1 doesn't start with a position, such as 1")]
    [InlineData("0; MOD-1; MD-1", "positions start at 1")]
    [InlineData("1; ;", "the module at position 1 needs a serial number or a connectivity ID")]
    public void WronglyTypedModules_ShouldSayWhy(string text, string expected)
    {
        Assert.Equal(expected, ModuleList.FromText(text).Problem);
    }

    [Theory]
    [InlineData(ReaderRole.Team, new string[0], true)]
    [InlineData(ReaderRole.MarketSurveillance, new string[0], true)]
    [InlineData(ReaderRole.ClusterUser, new[] { "north" }, true)]
    [InlineData(ReaderRole.ClusterAdmin, new[] { "north" }, true)]
    [InlineData(ReaderRole.ClusterUser, new[] { "south" }, false)]
    [InlineData(ReaderRole.NotifiedBody, new string[0], false)]
    [InlineData(ReaderRole.LiRecycling, new string[0], false)]
    public void TheModuleIds_ShouldReachThePurchaserAttributesReadersOnly(ReaderRole role, string[] clusters, bool expected)
    {
        var reader = Reader.With("x", role, clusters);

        Assert.Equal(expected, AudienceRules.MaySeePurchaserData(reader, ["north"]));
        Assert.Equal(AudienceRules.MaySee(reader, AttributeCatalog.ByNumber(92), ["north"]), AudienceRules.MaySeePurchaserData(reader, ["north"]));
        Assert.False(AudienceRules.MaySeePurchaserData(Reader.Anonymous, ["north"]));
    }
}

[Collection(MongoCollection.Name)]
public sealed class ModuleDataTests(MongoFixture mongo)
{
    private static string Serial(PublicationRig rig) => rig.Seed.Sources.Pack.Values["batterySerialNumber"].Value!.GetValue<string>();

    [Fact]
    public async Task TheTeam_ShouldFillABatterysModulesFromItsExportWithoutANewVersion()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        var pages = BatteryTesting.Pages(rig);
        var versions = await rig.Store.GetLatestVersionNumberAsync(rig.PackId);

        Assert.Equal("the file is for battery OTHER-1, not " + Serial(rig), await pages.ImportModulesAsync("team@example.com", rig.PackId, ModuleListTests.Export("OTHER-1")));
        Assert.Null(await pages.ImportModulesAsync("team@example.com", rig.PackId, ModuleListTests.Export(Serial(rig))));

        var pack = (await rig.Store.GetAsync<BatteryPack>(rig.PackId))!;
        Assert.Equal(["MD-15PA66R", "MD-A9ASVW8"], pack.Modules.Select(module => module.ConnectivityId));
        Assert.Equal(versions, await rig.Store.GetLatestVersionNumberAsync(rig.PackId)); // not passport data: no new version

        Assert.Null(await pages.SetModulesAsync("team@example.com", rig.PackId, "1; MOD-1; MD-1"));
        Assert.Single((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Modules);
        Assert.NotNull(await pages.SetModulesAsync("team@example.com", rig.PackId, "1; MOD-1"));
        Assert.Single((await rig.Store.GetAsync<BatteryPack>(rig.PackId))!.Modules); // a refused list changes nothing
    }

    [Fact]
    public async Task ThePassportPages_ShouldShowTheCountToEveryone_AndTheIdsToNobody()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);
        await BatteryTesting.Pages(rig).ImportModulesAsync("team@example.com", rig.PackId, ModuleListTests.Export(Serial(rig)));
        await rig.Store.SetModelModuleDescriptionAsync(rig.Seed.Sources.Model.Id, "2 lithium-ion modules");
        var pages = PassportPagesTests.Pages(rig);
        var id = PassportPagesTests.Identifier(rig);

        var summary = (await pages.SummaryAsync(Reader.With("team", ReaderRole.Team), id))!;
        var outsider = (await pages.DetailAsync(Reader.With("x", ReaderRole.LiRepair), id))!;
        var team = (await pages.DetailAsync(Reader.With("team", ReaderRole.Team), id))!;

        Assert.Equal(2, summary.ModuleCount);
        Assert.Equal("2 lithium-ion modules", summary.ModuleDescription);
        // No module IDs on the passport for anyone (decision 122): the team keeps them on the battery page.
        Assert.Equal(2, outsider.ModuleCount);
        Assert.Equal(2, team.ModuleCount);
    }

    [Fact]
    public void AnUploadThatOnlySetsTheModules_ShouldNotSayZeroValuesSaved_NorNameTheModules()
    {
        // Decision 146: the stored module list may change, but the reader is told no value changed.
        var report = new BatteryPassWeb.Dpp.Uploads.UploadReport("BMS2_ACO 01.32.07", false,
            [new BatteryPassWeb.Dpp.Uploads.UploadedBatteryReport(1, "S-1", "S-1", "pack-1", BatteryPassWeb.Dpp.Uploads.UploadService.Saved, null, [], Modules: "the module list was set: 2 modules")],
            null, "upload-1");

        Assert.Equal(UploadPages.NoNewValues, UploadPages.SavedWords(report));
        Assert.DoesNotContain("module", UploadPages.SavedWords(report), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("module list wasn't read", File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Uploads", "BmsExportFormat.cs")), StringComparison.Ordinal);
        // Nor in a customer admin's battery history (the audit log keeps the line).
        Assert.DoesNotContain("BatteryPages.ModulesSetEvent,", File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Audit", "ClusterHistory.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePages_ShouldOfferNoModuleForms_AfterDecision146()
    {
        var battery = DppTestFiles.BatteryPageSource();
        var family = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "ProductData", "Family.cshtml"));
        var hero = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Passport", "_PassportHero.cshtml"));

        Assert.DoesNotContain("modules/from-export", battery); // merged into "Upload a file" (decision 35, Q18)
        Assert.Contains("~/Views/Batteries/_UploadCard.cshtml", battery);
        // Decision 146: no page shows or edits modules; the stored list and description stay untouched.
        Assert.DoesNotContain("action=\"@Model.Href/modules\"", battery);
        Assert.DoesNotContain("data-section=\"modules\"", battery);
        Assert.DoesNotContain("/module-description\"", family);
        Assert.DoesNotContain("Model.ModuleCount", hero);
        Assert.DoesNotContain("bp-passport-modules", hero);
    }
}
