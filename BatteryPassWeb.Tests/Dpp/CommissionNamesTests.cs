using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.EuView;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E2, decision 140 (the names check against the Commission's guidance V4, owner 14 Dec 2026): thirteen values
/// carry the Commission's wording on every page. Only the label and the hint change: the property, the EU name and the
/// stored values stay, so old values, workbooks and signed passports keep reading.
/// </summary>
public sealed class CommissionNamesTests
{
    public static TheoryData<int, string, string> Renamed => new()
    {
        { 14, "Who registers / is responsible for the passport (economic operator)", "economicOperatorInformation" },
        { 19, "Commercial warranty period for calendar life", "warrantyPeriod" },
        { 21, "Battery weight", "batteryMass" },
        { 43, "Detailed composition (cathode, anode, electrolyte)", "materialsUsedInCathodeAnodeAndElectrolyte" },
        { 44, "Hazardous substances (other than mercury, cadmium or lead)", "hazardousSubstancesAndTheirImpact" },
        { 45, "Dismantling information", "dismantlingInformation" },
        { 79, "Internal resistance increase", "internalResistanceIncreaseOfPackCellAndModuleRecommended" },
        { 85, "Charge C-rate of relevant cycle-life test", "cRateOfRelevantCycleLifeTest" },
        { 88, "Temperature range when not in use, lower limit", "temperatureRangeIdleStateLowerBoundary" },
        { 89, "Temperature range when not in use, upper limit", "temperatureRangeIdleStateUpperBoundary" },
        { 92, "Negative events (such as accidents)", "informationOnAccidents" },
        { 1005, "Manufacturing locality", AttributeCatalog.ManufacturingCity },
        { 1010, "Reference test for the not-in-use temperature range", AttributeCatalog.NotInUseTemperatureRangeTest },
    };

    [Theory]
    [MemberData(nameof(Renamed))]
    public void Attribute_ShouldCarryTheCommissionsName_AndKeepItsProperty(int number, string name, string property)
    {
        var attribute = AttributeCatalog.ByNumber(number);

        Assert.Equal(name, attribute.Name);
        Assert.Equal(property, attribute.Property);
    }

    [Fact]
    public void ManufacturingLocality_ShouldSayTownCityOrVillage_InItsHint()
    {
        var forms = AttributeFormsTests.Forms;

        Assert.Equal("The town, city or village of the site.", forms.For(AttributeCatalog.ByNumber(1005)).Inputs[0].Hint);
        Assert.Contains("not-in-use temperature range", forms.For(AttributeCatalog.ByNumber(1010)).Inputs[0].Hint, StringComparison.Ordinal);
        Assert.DoesNotContain("idle", forms.For(AttributeCatalog.ByNumber(1010)).Inputs[0].Hint, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("registrantIdentity", "Who registers / is responsible for the passport (economic operator)")]
    [InlineData("batteryWeight", "Battery weight")]
    [InlineData("hazardousSubstances", "Hazardous substances (other than mercury, cadmium or lead)")]
    [InlineData("commercialWarrantyPeriod", "Commercial warranty period for calendar life (months)")]
    [InlineData("cycleLifeChargeCRate", "Charge C-rate of relevant cycle-life test")]
    [InlineData("detailedComposition", "Detailed composition (cathode, anode, electrolyte)")]
    [InlineData("negativeEvents", "Negative events (such as accidents)")]
    [InlineData("notInUseTemperatureRange", "Temperature range when not in use")]
    public void EuField_ShouldUseTheCommissionsWords_InTheAppsTable(string euName, string words)
    {
        Assert.Equal(words, EuFields.Named(euName).Words);
    }

    [Fact]
    public void KeyFigure_ShouldSayWhenNotInUse_NotWhenIdle()
    {
        var source = File.ReadAllText(DppTestFiles.RepoFile("web", "Dpp", "Pages", "KeyFigures.cs"));

        Assert.Contains("\"when not in use\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("\"when idle\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void NoPage_ShouldStillShowAnOldName()
    {
        string[] old =
        [
            "Economic operator information", "Battery mass", "Hazardous substances and their impact", "Warranty period of the battery",
            "Materials used in cathode, anode and electrolyte", "Dismantling information: Manuals", "Internal resistance increase of pack",
            "Information on accidents", "Manufacturing city", "Temperature range idle state", "Test of the idle temperature range",
        ];

        Assert.All(AttributeCatalog.All, attribute => Assert.DoesNotContain(old, name => attribute.Name.StartsWith(name, StringComparison.Ordinal)));
        Assert.All(EuFields.All, field => Assert.DoesNotContain(old, name => field.Words.StartsWith(name, StringComparison.Ordinal)));
    }
}
