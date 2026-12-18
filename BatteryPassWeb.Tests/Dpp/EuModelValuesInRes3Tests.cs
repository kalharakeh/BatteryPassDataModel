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

    private const string FourNames = "Power, internal resistance, round-trip efficiency and expected lifetime in cycles are the model's starting values; ";
    private const string WhyLeftOut = FourNames + "after a status change the battery needs its own, so they aren't sent.";
    private const string WhyNotOriginal = FourNames + "the battery's status isn't original, so they aren't sent.";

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
        Assert.Equal(("powerCapability", WhyLeftOut, true), (gap.Field.Name, gap.Why, gap.Whole));
    }

    [Fact]
    public void TheLineAboutAStatusChange_ShouldBeInTheBatteryPagesList_AndTheViewStillPass()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => SetStatus(sources, "repurposed"));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: null);

        Assert.True(check.Passes);
        Assert.Empty(check.Lacking);
        Assert.Equal([WhyLeftOut], check.LeftOut);
    }

    /// <summary>The EU view only reads the signed passport; it changes nothing in it, and the four EU names aren't in it.</summary>
    private static string Code(string status) => "https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-status#" + status;

    [Theory]
    [InlineData("Original")]
    [InlineData("  original ")]
    [InlineData("ORIGINAL")]
    public void AnOriginalStatusInAnotherSpelling_ShouldStillGetTheFourValues(string status)
    {
        var document = Map(sources => SetStatus(sources, status));

        Assert.All(Names, name => Assert.True(document.Res3.ContainsKey(name), $"{name} missing for \"{status}\""));
        Assert.DoesNotContain(document.Gaps, gap => gap.Whole);
    }

    [Fact]
    public void AnOriginalStatusInTheEusCodeForm_ShouldGetTheFourValues()
    {
        var document = Map(sources => SetStatus(sources, Code("original")));

        Assert.All(Names, name => Assert.True(document.Res3.ContainsKey(name), $"{name} missing"));
        Assert.DoesNotContain(document.Gaps, gap => gap.Whole);
    }

    [Theory]
    [InlineData("reused")]
    [InlineData("Re-used")]
    [InlineData("Remanufactured")]
    public void AChangedStatusInAnotherSpelling_ShouldGetNoneOfTheFour_AndTheStatusChangeLine(string status)
    {
        var document = Map(sources => SetStatus(sources, status));

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name), $"{name} was sent for {status}"));
        Assert.Equal([WhyLeftOut], document.Gaps.Where(gap => gap.Whole).Select(gap => gap.Why));
    }

    [Fact]
    public void AChangedStatusInTheEusCodeForm_ShouldGetNoneOfTheFour_AndTheStatusChangeLine()
    {
        var document = Map(sources => SetStatus(sources, Code("repurposed")));

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name)));
        Assert.Equal([WhyLeftOut], document.Gaps.Where(gap => gap.Whole).Select(gap => gap.Why));
    }

    [Theory]
    [InlineData("mystery")]
    [InlineData("")]
    [InlineData("   ")]
    public void AnUnreadableStatus_ShouldSendNoneOfTheFour_AndNotClaimAStatusChange(string status)
    {
        var document = Map(sources => SetStatus(sources, status));

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name)));
        var gap = Assert.Single(document.Gaps, gap => gap.Field.Name == "powerCapability");
        Assert.Equal(WhyNotOriginal, gap.Why);
        Assert.DoesNotContain("status change", gap.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void AStatusThatIsNotAText_ShouldBeUnreadable_NotAStatusChange()
    {
        var document = Map(sources => sources.Pack.Values["batteryStatus"] = new AttributeValue { Value = new JsonObject { ["batteryStatusValues"] = 7 }, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" });

        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name)));
        Assert.Equal(WhyNotOriginal, Assert.Single(document.Gaps, gap => gap.Field.Name == "powerCapability").Why);
    }

    [Fact]
    public void AStatusChange_ShouldGiveNoLine_WhenTheModelHasNoneOfTheFourValues()
    {
        var document = Map(sources =>
        {
            SetStatus(sources, "repurposed");
            foreach (var stored in new[] { "originalPowerCapability", "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", "initialRoundTripEnergyEfficiency", "expectedLifetimeNumberOfChargeDischargeCycles" })
            {
                sources.Version!.Values.Remove(stored);
            }
        });

        Assert.DoesNotContain(document.Gaps, gap => gap.Whole);
        Assert.All(Names, name => Assert.False(document.Res3.ContainsKey(name)));
    }

    [Fact]
    public void AStatusChange_ShouldGiveTheLine_WhenTheModelHasJustOneOfTheFourValues()
    {
        var document = Map(sources =>
        {
            SetStatus(sources, "repurposed");
            foreach (var stored in new[] { "originalPowerCapability", "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", "initialRoundTripEnergyEfficiency" })
            {
                sources.Version!.Values.Remove(stored);
            }
        });

        Assert.Equal([WhyLeftOut], document.Gaps.Where(gap => gap.Whole).Select(gap => gap.Why));
    }

    [Fact]
    public void ABadSingleValue_ShouldNameThatValueOnly()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => Set(sources, "originalPowerCapability", new JsonObject { ["wattValueAt80PercentStateOfCharge"] = "a lot", ["wattUnit"] = "W" }));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: null);

        // The same fault is in the public original power capability too, which comes first: the one line is listed once, naming #67 only.
        var lines = check.Lacking.Concat(check.LeftOut).Concat(check.SentInPart).ToArray();
        Assert.Equal(["Original power capability: #67 Original power capability has no value"], lines);
        Assert.DoesNotContain(lines, line => line.Contains("internal resistance", StringComparison.OrdinalIgnoreCase));
        Assert.False(EuViewMapper.Map(passport, DppTestSeed.Answers).Res3.ContainsKey("powerCapability"));
        Assert.True(EuViewMapper.Map(passport, DppTestSeed.Answers).Res3.ContainsKey("internalResistance"));
    }

    [Fact]
    public void AResistanceOfZero_ShouldBeListedOnce_WhicheverFieldsNameIt()
    {
        var passport = EuViewMapperTests.SeedPassport(sources => Set(sources, "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", new JsonObject { ["ohmValueForBatteryPack"] = 0, ["ohmValueForBatteryCell"] = 0, ["ohmUnit"] = "Ohm" }));

        var check = EuViewCheck.Of(EuViewMapper.Map(passport, DppTestSeed.Answers), version: null);

        var lines = check.Lacking.Concat(check.LeftOut).Concat(check.SentInPart).Where(line => line.Contains("#78", StringComparison.Ordinal)).ToArray();
        Assert.Single(lines);
    }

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
