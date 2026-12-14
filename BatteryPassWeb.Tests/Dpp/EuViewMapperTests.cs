using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Assembly;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// The EU view (decision 94, package R2, item 1): a passport in the BatteryPass-Ready shape the app keeps, turned into the
/// EU's battery format 1.0.0, IND sub-group, view by view, and checked against the EU's schemas.
/// </summary>
public sealed class EuViewMapperTests
{
    private const string Units = "https://repository.product-passport.ec.europa.eu/core/vocabs/measurement-unit#";
    private static readonly EuSchemas Schemas = EuSchemas.Load();

    /// <summary>The seed's full passport, every level, as the version's reader with all rights has it.</summary>
    internal static JsonObject SeedPassport(Action<BatteryPassWeb.Dpp.Assembly.PassportSources>? change = null, string status = "active")
    {
        var seed = DppTestSeed.Load();
        change?.Invoke(seed.Sources);
        return PassportAssembler.Assemble(seed.Sources, seed.Header with { DppStatus = status });
    }

    private static EuDocument Map(JsonObject passport, ModelAnswers? answers = null) => EuViewMapper.Map(passport, answers ?? DppTestSeed.Answers);

    [Theory]
    [InlineData(EuViewName.Pub)]
    [InlineData(EuViewName.Res1)]
    [InlineData(EuViewName.Res2)]
    [InlineData(EuViewName.Res3)]
    public void AFullyFilledPassport_ShouldPassEachEuView(EuViewName view)
    {
        var document = Map(SeedPassport());

        Assert.Empty(Schemas.Check(view, document.View(view)));
        Assert.Empty(document.Gaps);
    }

    [Fact]
    public void AFullyFilledPassport_ShouldPassAsOneCombinedDocument()
    {
        var combined = Map(SeedPassport()).Combined();

        Assert.Empty(Schemas.CheckAll(combined));
        Assert.Equal(Map(SeedPassport()).Pub["digitalProductPassportId"]!.GetValue<string>(), combined["digitalProductPassportId"]!.GetValue<string>());
        Assert.NotNull(combined["detailedComposition"]);
        Assert.NotNull(combined["complianceTestReportResults"]);
        Assert.NotNull(combined["batteryStatus"]);
    }

    [Fact]
    public void TheCoreValues_ShouldBeTheEusShapes()
    {
        var pub = Map(SeedPassport()).Pub;

        Assert.Equal("urn:test:dpp:VPC8C05-6788:v1", pub["digitalProductPassportId"]!.GetValue<string>());
        Assert.Equal("urn:test:battery:VPC8C05-6788", pub["uniqueProductIdentifier"]!.GetValue<string>());
        Assert.Equal("https://repository.product-passport.ec.europa.eu/core/vocabs/granularity-level#item", pub["granularity"]!.GetValue<string>());
        Assert.Equal("https://repository.product-passport.ec.europa.eu/core/vocabs/instance-status#validStatus", pub["dppStatus"]!.GetValue<string>());
        Assert.Equal("2026-10-28T09:30:00Z", pub["lastUpdate"]!.GetValue<string>());
        Assert.Equal(
            [
                "https://repository.product-passport.ec.europa.eu/core/1.0.0",
                "https://repository.product-passport.ec.europa.eu/product/batteries/1.0.0",
                "https://repository.product-passport.ec.europa.eu/product/batteries/subgroup/ind/1.0.0",
            ],
            pub["contentSpecificationIds"]!.AsArray().Select(id => id!.GetValue<string>()));
    }

    /// <summary>The app's five statuses on the EU's two (question E7, the analysis's recommendation).</summary>
    [Theory]
    [InlineData("active", "validStatus")]
    [InlineData("inactive", "validStatus")]
    [InlineData("archived", "validStatus")]
    [InlineData("invalid", "invalidStatus")]
    [InlineData("marked-for-deletion", "invalidStatus")]
    public void TheDppStatus_ShouldBeOneOfTheEusTwo(string status, string code)
    {
        Assert.Equal($"https://repository.product-passport.ec.europa.eu/core/vocabs/instance-status#{code}", Map(SeedPassport(status: status)).Pub["dppStatus"]!.GetValue<string>());
    }

    [Fact]
    public void TheManufacturer_ShouldBeSplitIntoTheEusFields()
    {
        var pub = Map(SeedPassport()).Pub;

        Assert.Equal("Example Battery Systems AB", pub["registrantIdentity"]!.GetValue<string>());
        Assert.Equal("Example Battery Systems AB", pub["manufacturerIdentification"]!["manufacturerName"]!.GetValue<string>());
        Assert.Equal("Example Batteries", pub["manufacturerIdentification"]!["manufacturerTradeName"]!.GetValue<string>());
        Assert.Null(pub["manufacturerIdentification"]!["manufacturerTrademark"]);
        Assert.Equal("Exempelvägen 1, 111 11 Stockholm, Sweden", pub["manufacturerPostalAddress"]!.GetValue<string>());
        Assert.Equal("https://www.batteries.scania.test", pub["manufacturerContactDetails"]!["manufacturerWebsite"]!.GetValue<string>());
        Assert.StartsWith("mailto:battery.passport@", pub["manufacturerContactDetails"]!["manufacturerEmail"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheIdentificationAndPlace_ShouldBeTheEusShapes()
    {
        var pub = Map(SeedPassport()).Pub;

        Assert.Equal("EXB-NMC-100", pub["batteryIdentification"]!["modelIdentifier"]!.GetValue<string>());
        Assert.Equal("EXB-SWE-2026", pub["batteryIdentification"]!["batchNumber"]!.GetValue<string>());
        Assert.Equal("VPC8C05-6788", pub["batteryIdentification"]!["serialNumber"]!.GetValue<string>());
        Assert.Equal("Stockholm", pub["manufacturingPlace"]!["manufacturingCity"]!.GetValue<string>());
        Assert.Equal("Stockholm County", pub["manufacturingPlace"]!["manufacturingRegion"]!.GetValue<string>());
        Assert.Equal("SWE", pub["manufacturingPlace"]!["manufacturingCountry"]!.GetValue<string>());
        Assert.Equal("2026-09", pub["manufacturingDate"]!.GetValue<string>());
        Assert.Equal("https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-category#industrialBattery", pub["batteryCategory"]!.GetValue<string>());
    }

    [Fact]
    public void TheMeasuredValues_ShouldCarryTheEusUnitAddresses()
    {
        var pub = Map(SeedPassport()).Pub;

        AssertUnitValue(pub["batteryWeight"], "kilogram", 512.5);
        AssertUnitValue(pub["batteryCapacity"], "ampereHour", 200);
        AssertUnitValue(pub["renewableContentShare"], "percent", 3);
        AssertUnitValue(pub["originalPowerCapability"], "watt", 250000);
        AssertUnitValue(pub["powerLimit"]![0], "watt", 300000);
        AssertUnitValue(pub["internalCellResistance"], "ohm", 1);
        AssertUnitValue(pub["internalPackResistance"], "ohm", 1);
        AssertUnitValue(pub["initialRoundTripEnergyEfficiency"], "percent", 95);
        AssertUnitValue(pub["roundTripEfficiencyAtHalfCycleLife"], "percent", 92);
        AssertUnitValue(pub["cycleLifeChargeCRate"], "reciprocalHour", 0.5);
        Assert.Equal(4000, pub["expectedLifetimeCycles"]!.GetValue<long>());

        var voltage = pub["minimalVoltage"]!;
        Assert.Equal(Units + "volt", voltage["unit"]!.GetValue<string>());
        Assert.Equal(520m, voltage["value"]!.GetValue<decimal>());
        Assert.Equal("https://repository.product-passport.ec.europa.eu/core/vocabs/observed-characteristic#temperature", voltage["valueRange"]!["observedCharacteristic"]!.GetValue<string>());
        Assert.Equal(-20m, voltage["valueRange"]!["lowerBound"]!.GetValue<decimal>());
        Assert.Equal(45m, voltage["valueRange"]!["upperBound"]!.GetValue<decimal>());
        Assert.Equal(Units + "degreeCelsius", voltage["valueRange"]!["unit"]!.GetValue<string>());
        Assert.Equal(740m, pub["maximumVoltage"]!["value"]!.GetValue<decimal>());
        Assert.Equal(650m, pub["nominalVoltage"]!["value"]!.GetValue<decimal>());

        var idle = pub["notInUseTemperatureRange"]!;
        Assert.Equal("Storage test to IEC 62660-1 between -30 °C and 55 °C", idle["notInUseTemperatureRangeTest"]!["en-GB"]!.GetValue<string>());
        Assert.Equal(-30m, idle["valueRange"]!["lowerBound"]!.GetValue<decimal>());
        Assert.Equal(55m, idle["valueRange"]!["upperBound"]!.GetValue<decimal>());
    }

    [Theory]
    [InlineData("g", 512500, "gram")]
    [InlineData("kg", 0.5, "kilogram")]
    public void TheMass_ShouldKeepItsUnit(string unit, double value, string code)
    {
        var pub = Map(SeedPassport(sources => Set(sources.Model.Values, "batteryMass", new JsonObject { ["gramKilogramUnit"] = unit, ["gramKilogramValue"] = value }))).Pub;

        AssertUnitValue(pub["batteryWeight"], code, value);
    }

    [Fact]
    public void ACapacityInMilliampereHours_ShouldKeepItsUnit()
    {
        var pub = Map(SeedPassport(sources => Set(sources.Version!.Values, "ratedCapacity", new JsonObject { ["amperehourMiliamperehourValue"] = 2500, ["ampereHourMiliamperehourUnit"] = "mAh" }))).Pub;

        AssertUnitValue(pub["batteryCapacity"], "milliampereHour", 2500);
    }

    /// <summary>The warranty in whole months (G25): years and months of the stored ISO 8601 duration.</summary>
    [Theory]
    [InlineData("P8Y", 96)]
    [InlineData("P24M", 24)]
    [InlineData("P2Y6M", 30)]
    [InlineData("P0Y", 0)]
    [InlineData("P1Y0M0D", 12)]
    [InlineData("p3y", 36)]
    public void TheWarranty_ShouldBeInMonths(string duration, int months)
    {
        var pub = Map(SeedPassport(sources => Set(sources.Pack.Values, "warrantyPeriod", JsonValue.Create(duration)))).Pub;

        Assert.Equal(months, pub["commercialWarrantyPeriod"]!.GetValue<long>());
    }

    [Theory]
    [InlineData("P10D")]
    [InlineData("P1Y2W")]
    [InlineData("PT12H")]
    [InlineData("eight years")]
    public void AWarrantyNotInWholeMonths_ShouldBeAGap(string duration)
    {
        var document = Map(SeedPassport(sources => Set(sources.Pack.Values, "warrantyPeriod", JsonValue.Create(duration))));

        Assert.Null(document.Pub["commercialWarrantyPeriod"]);
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "commercialWarrantyPeriod" && gap.Why.Contains("#19", StringComparison.Ordinal));
    }

    [Fact]
    public void NoWarranty_ShouldLeaveTheWarrantyOut_WithoutAGap()
    {
        var document = Map(SeedPassport(sources => sources.Pack.Values.Remove("warrantyPeriod")), new ModelAnswers(false, true, true));

        Assert.Null(document.Pub["commercialWarrantyPeriod"]);
        Assert.Empty(document.Gaps);
    }

    [Fact]
    public void TheCodeLists_ShouldBeTheEusAddresses()
    {
        var pub = Map(SeedPassport()).Pub;

        Assert.Equal(["https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-chemistry#lithiumIonNMC"], pub["batteryChemistry"]!.AsArray().Select(code => code!.GetValue<string>()));
        Assert.Equal(
            ["cobalt", "lithium", "graphite", "nickelBatteryGrade"],
            pub["criticalRawMaterials"]!.AsArray().Select(code => code!.GetValue<string>()[EuCodeLists.RawMaterialBase.Length..]));
        Assert.Equal(
            ["cadmiumSymbol", "leadSymbol"],
            pub["chemicalSymbol"]!.AsArray().Select(code => code!.GetValue<string>()[EuCodeLists.ChemicalSymbolBase.Length..]));
        Assert.True(pub["separateCollectionSymbol"]!.GetValue<bool>());
        Assert.Equal(["Lithium hexafluorophosphate"], pub["hazardousSubstances"]!.AsArray().Select(name => name!.GetValue<string>()));
    }

    /// <summary>
    /// R2 round two, L7: the EU's shapes take one text per field, under a tag such as en-GB. The EU view sends the passport
    /// language's (O3); a text without it is a gap naming the tags it has, and any other language it leaves out is named.
    /// </summary>
    [Fact]
    public void ATextWithoutThePassportsLanguage_ShouldBeAGap_NamingTheTagsItHas()
    {
        var document = Map(SeedPassport(sources => Set(sources.Model.Values, "separateCollectionPoints", new JsonObject { ["en"] = "Collection points: https://example.test" })));

        Assert.Null(document.Pub["wasteBatteryPreventionManagementInfo"]);
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "wasteBatteryPreventionManagementInfo"
            && gap.Why == "E13 End of life: separate collection points has no text in en-GB (it has: en)");
    }

    [Fact]
    public void ATextInSeveralLanguages_ShouldBeSentInThePassportsLanguageOnly_NamingTheOthers()
    {
        var document = Map(SeedPassport(sources =>
        {
            Set(sources.Model.Values, "separateCollectionPoints", new JsonObject { ["sv-SE"] = "Insamlingsställen", ["en-GB"] = "Collection points", ["en"] = "x" });
            Set(sources.Version!.Values, "notInUseTemperatureRangeTest", new JsonObject { ["de-DE"] = "Lagertest", ["en-GB"] = "Storage test" });
        }));

        Assert.Equal("""{"en-GB":"Collection points"}""", document.Pub["wasteBatteryPreventionManagementInfo"]!["separateCollectionPoints"]!.ToJsonString());
        Assert.Equal("""{"en-GB":"Storage test"}""", document.Pub["notInUseTemperatureRange"]!["notInUseTemperatureRangeTest"]!.ToJsonString());
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "wasteBatteryPreventionManagementInfo" && gap.Why == "E13 End of life: separate collection points is sent in en-GB only; also held: sv-SE, en");
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "notInUseTemperatureRange" && gap.Why == "E10 Reference test for the not-in-use temperature range is sent in en-GB only; also held: de-DE");
        Assert.Empty(Schemas.Check(EuViewName.Pub, document.Pub));
    }

    /// <summary>R2 round two, L6: a #42 or E9 stored as one value, not a list (old data, a direct fix), is read as a list of one.</summary>
    [Fact]
    public void ASingleValueInsteadOfAList_ShouldBeReadAsAListOfOne()
    {
        var pub = Map(SeedPassport(sources =>
        {
            Set(sources.Model.Values, "criticalRawMaterials", JsonValue.Create(EuCodeLists.RawMaterialBase + "lithium"));
            Set(sources.Model.Values, "chemicalSymbol", JsonValue.Create(EuCodeLists.ChemicalSymbolBase + "leadSymbol"));
        })).Pub;

        Assert.Equal([EuCodeLists.RawMaterialBase + "lithium"], pub["criticalRawMaterials"]!.AsArray().Select(code => code!.GetValue<string>()));
        Assert.Equal([EuCodeLists.ChemicalSymbolBase + "leadSymbol"], pub["chemicalSymbol"]!.AsArray().Select(code => code!.GetValue<string>()));
    }

    /// <summary>R2 round two, L5: before R1 a milliohm value could only be stored as 0 ohm; the EU view never sends 0 ohm or less.</summary>
    [Theory]
    [InlineData(0, 0.06)]
    [InlineData(0.0008, -1)]
    public void AResistanceOfZeroOhmOrLess_ShouldBeAGap(double cell, double pack)
    {
        var document = Map(SeedPassport(sources => Set(sources.Version!.Values, "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", new JsonObject
        {
            ["ohmValueForBatteryPack"] = pack,
            ["ohmValueForBatteryCell"] = cell,
            ["ohmUnit"] = "Ohm",
        })));

        var (bad, good) = cell <= 0 ? ("internalCellResistance", "internalPackResistance") : ("internalPackResistance", "internalCellResistance");
        Assert.Null(document.Pub[bad]);
        Assert.NotNull(document.Pub[good]);
        var gap = Assert.Single(document.Gaps, gap => gap.Field.Name == bad);
        Assert.Equal($"#78 Initial internal resistance of battery cell and pack (module recommended) is {(cell <= 0 ? cell : pack).ToString(System.Globalization.CultureInfo.InvariantCulture)} ohm: enter it in ohms with decimals", gap.Why);
    }

    /// <summary>
    /// R2 round two, L4: the EU's field is "hazardous substances other than mercury, cadmium or lead" (the cadmium or lead
    /// symbol, E9, carries those): they are left out, matched by CAS number first, then by name.
    /// </summary>
    [Fact]
    public void LeadCadmiumAndMercury_ShouldStayOutOfTheHazardousSubstances()
    {
        static JsonObject Substance(string name, string? cas = null) => cas is null
            ? new JsonObject { ["chemicalName"] = name }
            : new JsonObject { ["chemicalName"] = name, ["identifierType"] = "CAS No", ["identifier"] = cas };
        var pub = Map(SeedPassport(sources => Set(sources.Model.Values, "hazardousSubstancesAndTheirImpact", new JsonArray(
            Substance("Lithium hexafluorophosphate", "21324-40-3"),
            Substance("Solder metal", "7439-92-1"),
            Substance("Cadmium"),
            Substance("mercury (Hg)"),
            Substance("Lead", "7439-92-1"),
            Substance("Lead dioxide", "1309-60-0"))))).Pub;

        Assert.Equal(["Lithium hexafluorophosphate", "Lead dioxide"], pub["hazardousSubstances"]!.AsArray().Select(name => name!.GetValue<string>()));
    }

    [Fact]
    public void OnlyLeadCadmiumOrMercury_ShouldBeAGap()
    {
        var document = Map(SeedPassport(sources => Set(sources.Model.Values, "hazardousSubstancesAndTheirImpact", new JsonArray(new JsonObject { ["chemicalName"] = "Lead", ["identifierType"] = "CAS No", ["identifier"] = "7439-92-1" }))));

        Assert.Null(document.Pub["hazardousSubstances"]);
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "hazardousSubstances" && gap.Why.Contains("other than mercury, cadmium or lead", StringComparison.Ordinal));
    }

    /// <summary>Names kept from before the EU's list are read through R1's alias table, and two names for one entry give it once.</summary>
    [Fact]
    public void RawMaterialNames_ShouldBecomeTheEusAddresses_EachOnce()
    {
        var pub = Map(SeedPassport(sources => Set(sources.Model.Values, "criticalRawMaterials", new JsonArray("Nickel", "Battery grade nickel", EuCodeLists.RawMaterialBase + "lithium", "Lithium")))).Pub;

        Assert.Equal(["nickelBatteryGrade", "lithium"], pub["criticalRawMaterials"]!.AsArray().Select(code => code!.GetValue<string>()[EuCodeLists.RawMaterialBase.Length..]));
        Assert.Empty(Schemas.Check(EuViewName.Pub, pub));
    }

    [Fact]
    public void ARawMaterialOffTheEusList_ShouldBeAGap_AndLeftOut()
    {
        var document = Map(SeedPassport(sources => Set(sources.Model.Values, "criticalRawMaterials", new JsonArray("Lithium", "Unobtainium"))));

        Assert.Equal(["lithium"], document.Pub["criticalRawMaterials"]!.AsArray().Select(code => code!.GetValue<string>()[EuCodeLists.RawMaterialBase.Length..]));
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "criticalRawMaterials" && gap.Why.Contains("Unobtainium", StringComparison.Ordinal));
    }

    /// <summary>E9 is empty when the model's cadmium or lead is below the limit: the EU's "none" symbol is sent (R1's note).</summary>
    [Fact]
    public void NoCadmiumOrLead_ShouldSendTheNoneSymbol()
    {
        var pub = Map(SeedPassport(sources => sources.Model.Values.Remove("chemicalSymbol")), new ModelAnswers(true, true, false)).Pub;

        Assert.Equal([EuCodeLists.ChemicalSymbolBase + "noneSymbol"], pub["chemicalSymbol"]!.AsArray().Select(code => code!.GetValue<string>()));
    }

    [Fact]
    public void AnUnansweredCadmiumQuestion_WithoutASymbol_ShouldLeaveTheSymbolOut()
    {
        var document = Map(SeedPassport(sources => sources.Model.Values.Remove("chemicalSymbol")), new ModelAnswers(true, true, null));

        Assert.Null(document.Pub["chemicalSymbol"]);
        Assert.Empty(Schemas.Check(EuViewName.Pub, document.Pub));
    }

    [Theory]
    [InlineData("original", "original")]
    [InlineData("re-used", "reused")]
    [InlineData("repurposed", "repurposed")]
    [InlineData("remanufactured", "remanufactured")]
    [InlineData("waste", "waste")]
    public void TheBatteryStatus_ShouldBeTheEusCode(string stored, string code)
    {
        var res3 = Map(SeedPassport(sources => Set(sources.Pack.Values, "batteryStatus", new JsonObject { ["batteryStatusValues"] = stored }))).Res3;

        Assert.Equal($"https://repository.product-passport.ec.europa.eu/product/batteries/vocabs/battery-status#{code}", res3["batteryStatus"]!.GetValue<string>());
    }

    /// <summary>The texts kept without a language get the passport's (O3); the agent and the composition become one text each (G18, G29).</summary>
    [Fact]
    public void TheTexts_ShouldBeLanguageMaps()
    {
        var document = Map(SeedPassport());

        Assert.Equal("Water (fire class B)", document.Pub["extinguishingAgent"]!["en-GB"]!.GetValue<string>());
        Assert.Equal("IEC 62660-1", document.Pub["cycleLifeReferenceTest"]!["en-GB"]!.GetValue<string>());
        Assert.Equal(
            "Cathode: lithium nickel manganese cobalt oxide (NMC 811); Anode: graphite; Electrolyte: LiPF6 in carbonate solvents",
            document.Res1["detailedComposition"]!["en-GB"]!.GetValue<string>());
        Assert.Equal(10, document.Pub["wasteBatteryPreventionManagementInfo"]!.AsObject().Count);
        Assert.Equal(
            "Use and store the battery as the manual says, and have it repaired rather than replaced.",
            document.Pub["wasteBatteryPreventionManagementInfo"]!["endUserRoleInWastePrevention"]!["en-GB"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Foam", "", "Foam")]
    [InlineData("Water", "A, B", "Water (fire class A, B)")]
    public void TheExtinguishingAgent_ShouldBeOneSentence(string agent, string fireClass, string text)
    {
        var pub = Map(SeedPassport(sources => Set(sources.Model.Values, "extinguishingAgent", new JsonObject { ["agentFireClass"] = fireClass, ["extinguishingAgent"] = agent }))).Pub;

        Assert.Equal(text, pub["extinguishingAgent"]!["en-GB"]!.GetValue<string>());
    }

    /// <summary>The documents keep their four parts; #46 is the EU's one spare-parts document (O8).</summary>
    [Fact]
    public void TheDocuments_ShouldBeRelatedResources()
    {
        var document = Map(SeedPassport());

        Assert.Equal("https://passport.example.com/dpp/documents/doc-part-numbers", document.Res1["sparePartReplacementDetails"]!["url"]!.GetValue<string>());
        Assert.Equal("https://passport.example.com/dpp/documents/doc-dismantling", document.Res1["dismantlingInformation"]!["url"]!.GetValue<string>());
        Assert.Equal("https://passport.example.com/dpp/documents/doc-safety-measures", document.Res1["safetyMeasures"]!["url"]!.GetValue<string>());
        Assert.Equal("https://passport.example.com/dpp/documents/doc-test-reports", document.Res2["complianceTestReportResults"]!["url"]!.GetValue<string>());
        Assert.Equal("https://www.batteries.scania.test/battery/eu-declaration-of-conformity.pdf", document.Pub["euDeclarationOfConformity"]!["url"]!.GetValue<string>());
        Assert.Equal("application/pdf", document.Pub["euDeclarationOfConformity"]!["contentType"]!.GetValue<string>());
        Assert.Equal("EU declaration of conformity", document.Pub["euDeclarationOfConformity"]!["resourceTitle"]!.GetValue<string>());
        Assert.Equal("en-GB", document.Pub["euDeclarationOfConformity"]!["language"]!.GetValue<string>());
    }

    [Fact]
    public void ThePacksOwnValues_ShouldBeInTheRes3View()
    {
        var res3 = Map(SeedPassport()).Res3;

        AssertUnitValue(res3["ratedCapacity"], "ampereHour", 200);
        AssertUnitValue(res3["capacityFade"], "percent", 4);
        AssertUnitValue(res3["powerFade"], "percent", 0);
        AssertUnitValue(res3["roundTripEnergyEfficiencyFade"], "percent", 0);
        AssertUnitValue(res3["internalResistanceIncrease"], "percent", 0);
        Assert.Equal(12, res3["expectedLifetimeYears"]!.GetValue<long>());
        Assert.Equal([412L], res3["numberOfChargingCycles"]!.AsArray().Select(count => count!.GetValue<long>()));
        Assert.Equal([412L], res3["numberOfDischargingCycles"]!.AsArray().Select(count => count!.GetValue<long>()));
        Assert.Equal("Accident information: https://passport.example.com/dpp/packs/pack-VPC8C05-6788/accidents", res3["negativeEvents"]!["en-GB"]!.GetValue<string>());
    }

    /// <summary>A version published before R1's values were kept: the view is made all the same, naming what it lacks.</summary>
    [Fact]
    public void AnOlderPassport_ShouldGiveTheViewItCan_AndNameWhatItLacks()
    {
        var passport = SeedPassport(sources =>
        {
            foreach (var attribute in AttributeCatalog.EuValues)
            {
                sources.Site.Values.Remove(attribute.Property);
                sources.Batch.Values.Remove(attribute.Property);
                sources.Model.Values.Remove(attribute.Property);
                sources.Version!.Values.Remove(attribute.Property);
            }

            foreach (var name in new[] { "minimumVoltage", "maximumVoltage", "nominalVoltage" })
            {
                Set(sources.Version!.Values, name, new JsonObject { ["voltValue"] = 520, ["voltUnit"] = "V" });
            }
        });

        var document = Map(passport, ModelAnswers.NotAnswered);

        Assert.NotEmpty(Schemas.Check(EuViewName.Pub, document.Pub));
        var lacking = document.Gaps.Select(gap => gap.Field.Name).ToArray();
        Assert.Contains("manufacturingPlace", lacking);
        Assert.Contains("minimalVoltage", lacking);
        Assert.Contains("nominalVoltage", lacking);
        Assert.Contains("maximumVoltage", lacking);
        Assert.Contains("notInUseTemperatureRange", lacking);
        Assert.Contains("wasteBatteryPreventionManagementInfo", lacking);
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "manufacturingPlace" && gap.Why.Contains("E7", StringComparison.Ordinal));
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "minimalVoltage" && gap.Why.Contains("test temperatures", StringComparison.Ordinal));
        Assert.Contains(document.Gaps, gap => gap.Field.Name == "wasteBatteryPreventionManagementInfo" && gap.Why.Contains("E11", StringComparison.Ordinal) && gap.Why.Contains("E20", StringComparison.Ordinal));
        Assert.Equal("VPC8C05-6788", document.Pub["batteryIdentification"]!["serialNumber"]!.GetValue<string>());
        Assert.Null(document.Pub["batteryIdentification"]!["modelIdentifier"]); // never without its batch number
    }

    /// <summary>The views draw only on what the reader may see: an anonymous reader's passport gives empty restricted views.</summary>
    [Fact]
    public void ThePublicPart_ShouldGiveOnlyThePublicView()
    {
        var document = Map(PublicPassport.Cut(SeedPassport()));

        Assert.Empty(Schemas.Check(EuViewName.Pub, document.Pub));
        Assert.Equal(["contentSpecificationIds"], document.Res1.Select(pair => pair.Key));
        Assert.Equal(["contentSpecificationIds"], document.Res2.Select(pair => pair.Key));
        Assert.Equal(["contentSpecificationIds"], document.Res3.Select(pair => pair.Key));
    }

    [Fact]
    public void AnythingMalformed_ShouldNeverThrow()
    {
        var passport = SeedPassport();
        var data = passport["batteryPassportData"]!.AsObject();
        foreach (var (_, section) in data.ToArray())
        {
            foreach (var (name, _) in section!.AsObject().ToArray())
            {
                section[name] = "unexpected";
            }
        }

        passport["dppHeader"]!["dppStatus"] = 7;
        var document = Map(passport, ModelAnswers.NotAnswered);

        Assert.NotEmpty(document.Gaps);
        Assert.NotNull(document.Combined());
    }

    private static void Set(Dictionary<string, BatteryPassWeb.Dpp.Values.AttributeValue> values, string name, JsonNode value) =>
        values[name] = new BatteryPassWeb.Dpp.Values.AttributeValue { Value = value, GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "seed" };

    private static void AssertUnitValue(JsonNode? node, string unit, double value)
    {
        Assert.NotNull(node);
        Assert.Equal(Units + unit, node["unit"]!.GetValue<string>());
        Assert.Equal((decimal)value, node["value"]!.GetValue<decimal>());
    }
}
