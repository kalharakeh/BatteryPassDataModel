using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Item 6 of package R2: the team's battery page says whether the battery's EU view passes the EU's checks and, if not,
/// what it lacks, in the app's words: for a published battery the newest version as the EU registry reads it, for a
/// draft the passport its records would make.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuViewCheckTests(MongoFixture mongo)
{
    private static BatteryPages Pages(PublicationRig rig) => new(
        rig.Store,
        PageTesting.Editor(rig),
        BatteryTesting.Creation(rig),
        rig.Publication,
        new BatteryPassWeb.Dpp.Documents.DocumentStore(rig.Context),
        DocumentTesting.Links,
        new ClusterRepository(rig.Context),
        new ApplicationAuditService(rig.Context),
        StatusChangeTests.Pages(rig),
        passports: SigningTesting.Passports(rig.Store));

    [Fact]
    public async Task APublishedBattery_WhoseEuViewPasses_ShouldSaySo()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo);

        var check = (await Pages(rig).BatteryAsync(rig.PackId))!.EuView!;

        Assert.True(check.Published);
        Assert.Equal(1, check.Version);
        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Equal("The EU view of version 1 passes the EU's checks: the public part and the three restricted parts.", check.Headline);
    }

    [Fact]
    public async Task ADraft_ShouldSayWhatItsEuViewWouldLack()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        await rig.Store.SetValuesAsync<SoftwareVersion>(DppTestSeed.VersionId, new Dictionary<string, AttributeValue>
        {
            ["minimumVoltage"] = new() { Value = new JsonObject { ["voltValue"] = 520, ["voltUnit"] = "V" }, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "form" },
        });
        await rig.Store.SetValuesAsync<ManufacturingSite>("site-test", new Dictionary<string, AttributeValue>
        {
            ["manufacturingCountry"] = new() { Value = JsonValue.Create("Sweden"), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "form" },
        });

        var check = (await Pages(rig).BatteryAsync(rig.PackId))!.EuView!;

        Assert.False(check.Published);
        Assert.False(check.Passes);
        Assert.Equal("Once published, the EU view would not pass the EU's checks yet. It lacks:", check.Headline);
        Assert.Contains("Minimum voltage: #64 Minimum voltage lacks the test temperatures", check.Lacking);
        Assert.Contains("Manufacturing place: E7 Manufacturing country \"Sweden\" isn't a three-letter country code", check.Lacking);
    }

    [Fact]
    public async Task ADraftWithEverything_ShouldSayItsEuViewWouldPass()
    {
        var rig = await PublicationTesting.RigAsync(mongo);

        var check = (await Pages(rig).BatteryAsync(rig.PackId))!.EuView!;

        Assert.False(check.Published);
        Assert.True(check.Passes);
        Assert.Equal("Once published, the EU view would pass the EU's checks.", check.Headline);
    }

    /// <summary>
    /// R2 round two, L3: one wording rule. "It lacks" lists only required fields the view doesn't carry, so a card that says
    /// "passes" never lists one; a field sent with something left out (a raw material off the EU's list) is listed apart,
    /// as sent in part.
    /// </summary>
    [Fact]
    public void AFieldSentInPart_ShouldBeListedApart_AndTheViewStillPass()
    {
        var passport = EuViewMapperTests.SeedPassport(sources =>
            sources.Model.Values["criticalRawMaterials"] = new AttributeValue { Value = new JsonArray("Lithium", "Unobtainium"), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" });

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: 2);

        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Equal(["Critical raw materials: #42 Critical raw materials: \"Unobtainium\" isn't on the EU's list"], check.SentInPart);
        Assert.Empty(check.LeftOut);
        Assert.Equal("The EU view of version 2 passes the EU's checks: the public part and the three restricted parts.", check.Headline);
    }

    [Fact]
    public void ACardThatSaysPasses_ShouldNeverListALackingLine()
    {
        foreach (var check in new[]
        {
            EuViewCheck.Of(EuViewMapper.Map(EuViewMapperTests.SeedPassport(), DppTestSeed.Answers), version: 1),
            EuViewCheck.Of(EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Site.Values.Remove("manufacturingCountry")), DppTestSeed.Answers), version: 1),
            EuViewCheck.Of(EuViewMapper.Map(EuViewMapperTests.SeedPassport(sources => sources.Batch.Values.Remove("batchNumber")), DppTestSeed.Answers), version: null),
        })
        {
            Assert.True(!check.Passes || check.Lacking.Count == 0, check.Headline);
            Assert.Equal(!check.Passes, check.Headline.Contains("not pass", StringComparison.Ordinal) || check.Headline.Contains("doesn't pass", StringComparison.Ordinal));
            Assert.Equal(!check.Passes, check.Headline.EndsWith("It lacks:", StringComparison.Ordinal));
        }
    }

    /// <summary>A version published before the EU's values were kept: every view that fails is named, and what it lacks.</summary>
    [Fact]
    public void AnOlderVersion_ShouldNameTheViewsThatFail_AndWhatTheyLack()
    {
        var passport = EuViewMapperTests.SeedPassport(sources =>
        {
            sources.Site.Values.Remove("manufacturingCity");
            sources.Site.Values.Remove("manufacturingRegion");
            sources.Model.Values.Remove("safetyMeasures");
            sources.Pack.Values["warrantyPeriod"] = new AttributeValue { Value = JsonValue.Create("P10D"), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };
        });

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: 3);

        Assert.False(check.Passes);
        Assert.Equal([EuViewName.Pub, EuViewName.Res1], check.Failing);
        Assert.Equal("The EU view of version 3 doesn't pass the EU's checks (the public part, restricted part 1). It lacks:", check.Headline);
        Assert.Equal(
            ["Manufacturing place: no value in E5 Manufacturing locality or E6 Manufacturing region", "Safety measures: no value in #48 Safety measures"],
            check.Lacking);
        Assert.Equal(["Commercial warranty period for calendar life (months): #19 Commercial warranty period for calendar life \"P10D\" isn't in whole years or months (P8Y, P24M)"], check.LeftOut);
    }
}
