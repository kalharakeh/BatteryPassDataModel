using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Decision 140 (d), package EV: RES3 sends each battery its model's software version's power (#67), internal resistance (#78), round trip
/// efficiency (#71) and expected lifetime in cycles (#82), as the EU's optional <c>powerCapability</c>,
/// <c>internalResistance</c>, <c>roundTripEnergyEfficiency</c> and <c>expectedLifetimeCyclesRest</c>. The sources are public,
/// so like the rated capacity they reach RES3 only for a reader who sees the battery's own data. A field the model has no
/// value for is left out.
/// </summary>
public sealed class EuModelValuesInRes3Tests
{
    private static readonly EuSchemas Schemas = EuSchemas.Load();
    private static readonly string[] Names = ["powerCapability", "internalResistance", "roundTripEnergyEfficiency", "expectedLifetimeCyclesRest"];

    private static EuDocument Map(Action<BatteryPassWeb.Dpp.Assembly.PassportSources>? change = null) =>
        EuViewMapper.Map(EuViewMapperTests.SeedPassport(change), DppTestSeed.Answers);

    private static void Set(BatteryPassWeb.Dpp.Assembly.PassportSources sources, string name, JsonNode value) =>
        sources.Version!.Values[name] = new AttributeValue { Value = value, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };

    [Fact]
    public void TheModelsValues_ShouldBeSentInRes3()
    {
        var res3 = Map().Res3;

        AssertUnit(res3["powerCapability"], "watt", 250000);
        AssertUnit(res3["internalResistance"], "ohm", 1);
        AssertUnit(res3["roundTripEnergyEfficiency"], "percent", 95);
        Assert.Equal(4000, res3["expectedLifetimeCyclesRest"]!.GetValue<long>());
    }

    [Fact]
    public void TheFourValues_ShouldValidateAgainstTheEusRes3Schema_AndLeaveTheOtherViewsAlone()
    {
        var document = Map();

        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
        Assert.Empty(Schemas.Undeclared(EuViewName.Res3, document.Res3));
        Assert.Empty(Schemas.CheckAll(document.Combined()));
        Assert.Empty(document.Gaps);
        foreach (var view in new[] { EuViewName.Pub, EuViewName.Res1, EuViewName.Res2 })
        {
            Assert.All(Names, name => Assert.False(document.View(view).ContainsKey(name), $"{name} is in {view}"));
        }
    }

    private static void SetStatus(BatteryPassWeb.Dpp.Assembly.PassportSources sources, string status) =>
        sources.Pack.Values["batteryStatus"] = new AttributeValue { Value = new JsonObject { ["batteryStatusValues"] = status }, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };

    private const string WhyLeftOut = "the model's starting values; after a status change the battery needs its own, so they aren't sent";

    [Fact]
    public void AnOriginalBattery_ShouldGetTheFourValues_AndNoLine()
    {
        var document = Map(sources => SetStatus(sources, "original"));

        Assert.All(Names, name => Assert.True(document.Res3.ContainsKey(name), $"{name} missing"));
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
        Assert.Empty(document.Gaps);
    }

    [Theory]
    [InlineData("re-used")]
    [InlineData("repurposed")]
    [InlineData("remanufactured")]
    [InlineData("waste")]
    public void ABatteryAfterAStatusChange_ShouldGetNoneOfTheFourValues_AndOneLineSayingWhy(string status)
    {
        var document = Map(sources => SetStatus(sources, status));

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name), $"{name} was sent for {status}"));
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
        var gap = Assert.Single(document.Gaps);
        Assert.Equal(("powerCapability", WhyLeftOut), (gap.Field.Name, gap.Why));
    }

    [Fact]
    public void TheLineAboutAStatusChange_ShouldBeInTheBatteryPagesList_AndTheViewStillPass()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => SetStatus(sources, "repurposed"));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: null);

        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Equal(["Power, internal resistance, round trip efficiency and lifetime in cycles: " + WhyLeftOut], check.LeftOut);
    }

    /// <summary>The EU view only reads the signed passport; it changes nothing in it, and the four EU names aren't in it.</summary>
    [Fact]
    public void TheSignedPassport_ShouldBeUnchangedByTheEuView()
    {
        var passport = EuViewMapperTests.SeedPassport();
        var before = passport.ToJsonString();

        _ = EuViewMapper.Map(passport, DppTestSeed.Answers);

        Assert.Equal(before, passport.ToJsonString());
        Assert.All(Names, name => Assert.DoesNotContain($"\"{name}\"", before, StringComparison.Ordinal));
    }

    [Fact]
    public void TheFourValues_ShouldBeLeftOut_ForAReaderWhoDoesNotSeeTheBatterysOwnData()
    {
        var passport = PassportFilter.Cut(EuViewMapperTests.SeedPassport(), Reader.Anonymous, []);

        var document = EuViewMapper.Map(passport, DppTestSeed.Answers);

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name), $"{name} reached an anonymous reader's RES3"));
        Assert.Equal([EuFields.ContentSpecificationIds], document.Res3.Select(pair => pair.Key)); // RES3 stays as empty as before
    }

    [Theory]
    [InlineData("originalPowerCapability", "powerCapability")]
    [InlineData("initialInternalResistanceOfBatteryCellAndPackModuleRecommended", "internalResistance")]
    [InlineData("initialRoundTripEnergyEfficiency", "roundTripEnergyEfficiency")]
    [InlineData("expectedLifetimeNumberOfChargeDischargeCycles", "expectedLifetimeCyclesRest")]
    public void AFieldTheModelHasNoValueFor_ShouldBeLeftOut_WithoutAGap(string stored, string name)
    {
        var document = Map(sources => sources.Version!.Values.Remove(stored));

        Assert.False(document.Res3.ContainsKey(name));
        Assert.DoesNotContain(document.Gaps, gap => gap.Field.Name == name);
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
    }

    [Fact]
    public void TheInternalResistance_ShouldBeThePacksOwn_NotTheCells()
    {
        var res3 = Map(sources => Set(sources, "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", new JsonObject { ["ohmValueForBatteryPack"] = 0.045, ["ohmValueForBatteryCell"] = 0.0007, ["ohmUnit"] = "Ohm" })).Res3;

        AssertUnit(res3["internalResistance"], "ohm", 0.045m);
    }

    [Fact]
    public void AnInternalResistanceOfZero_ShouldBeLeftOut_AndSaySo()
    {
        var document = Map(sources => Set(sources, "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", new JsonObject { ["ohmValueForBatteryPack"] = 0, ["ohmValueForBatteryCell"] = 0, ["ohmUnit"] = "Ohm" }));

        Assert.False(document.Res3.ContainsKey("internalResistance"));
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "internalResistance" && gap.Why.Contains("0 ohm", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1500.5)]
    public void ALifetimeThatIsNotAWholeNumberOfAtLeastOne_ShouldBeLeftOut_AndSaySo(double cycles)
    {
        var document = Map(sources => Set(sources, "expectedLifetimeNumberOfChargeDischargeCycles", JsonValue.Create(cycles)));

        Assert.False(document.Res3.ContainsKey("expectedLifetimeCyclesRest"));
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "expectedLifetimeCyclesRest" && gap.Why.Contains("isn't a whole number of at least 1", StringComparison.Ordinal));
        Assert.Empty(Schemas.Check(EuViewName.Res3, document.Res3));
    }

    private static void AssertUnit(JsonNode? node, string unit, decimal value)
    {
        Assert.Equal("https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#" + unit, node!["unit"]!.GetValue<string>());
        Assert.Equal(value, node["value"]!.GetValue<decimal>());
    }
}
