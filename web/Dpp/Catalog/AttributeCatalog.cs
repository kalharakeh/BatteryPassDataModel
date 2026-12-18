// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using A = BatteryPassWeb.Dpp.Catalog.Audience;
using C = BatteryPassWeb.Dpp.Catalog.ChangeRule;
using E = BatteryPassWeb.Dpp.Catalog.AttributeEditors;
using G = BatteryPassWeb.Dpp.Catalog.LegitimateInterestGroups;
using L = BatteryPassWeb.Dpp.Catalog.AttributeLevel;
using R = BatteryPassWeb.Dpp.Catalog.Requirement;

namespace BatteryPassWeb.Dpp.Catalog;

/// <summary>
/// The 73 attributes of the V3 file (design Appendix A) with their v2.0.1 schema names, and the values added beyond the
/// file (the EU's values and the histograms). LongListComplianceTests keeps <see cref="FileAttributes"/> in step with the
/// file, SchemaCoverageTests with the schema. The four extreme-temperature times of decision 28 (E1–E4) are no longer
/// kept (decision 120): see <see cref="RetiredTemperatureTimes"/>.
/// </summary>
public static class AttributeCatalog
{
    // Original work of Kassem Al-Harakeh.
    private const string Hdr = AttributeDefinition.HeaderSection;
    private const string Ident = "identifiersAndProductData";
    private const string Carbon = "batteryCarbonFootprint";
    private const string Materials = "batteryMaterialsAndComposition";
    private const string Circularity = "circularityAndResourceEfficiency";
    private const string Performance = "performanceAndDurability";
    private const string DueDiligence = "supplyChainDueDiligence";
    private const string Symbols = "symbolsLabelsAndDocumentationOfConformity";

    /// <summary>Purchaser data: the team and the battery's cluster admins (role rule, decision 9).</summary>
    private const E PurchaserEditors = E.Team | E.BatteryClusterAdmins;

    /// <summary>Live values: also the battery-system feed (decision 8, J-10).</summary>
    private const E Live = E.BatterySystemFeed | E.Team | E.BatteryClusterAdmins;

    /// <summary>The 73 attributes of the V3 file.</summary>
    public static IReadOnlyList<AttributeDefinition> FileAttributes { get; } =
    [
        new(1, "DPP Schema version", Hdr, "dppSchemaVersion", L.PassportSystem, A.Public, G.None, E.System, C.Fixed, null, R.MandatoryEspr, true),
        new(2, "DPP Status", Hdr, "dppStatus", L.PassportSystem, A.Public, G.None, E.System | E.Team | E.MarketSurveillance, C.Lifecycle, null, R.MandatoryEspr, true),
        new(3, "DPP Granularity", Hdr, "granularity", L.PassportSystem, A.Public, G.None, E.System, C.Fixed, null, R.MandatoryEspr, true),
        new(4, "Date-time of latest update of DPP", Hdr, "lastUpdated", L.PassportSystem, A.Public, G.None, E.System, C.OnPublishedOrLiveUpdate, null, R.MandatoryEspr, true),
        new(5, "Unique battery passport identifier / unique DPP identifier", Hdr, "digitalProductPassportId", L.PassportSystem, A.Public, G.None, E.System, C.NewPerVersion, null, R.Mandatory, true),
        new(6, "Unique battery identifier / unique product identifier", Hdr, "uniqueProductIdentifier", L.Pack, A.Public, G.None, E.System, C.Fixed, null, R.Mandatory, true),
        new(7, "Unique economic operator identifier", Hdr, "economicOperatorId", L.Pack, A.Authorities, G.None, E.Team, C.Fixed, null, R.MandatoryEspr, true),
        new(10, "Battery model identifier", Ident, "batteryModelIdentifier", L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(11, "Battery serial number", Ident, "batterySerialNumber", L.Pack, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(12, "Unique manufacturer identifier", Ident, "uniqueManufacturerIdentifier", L.Site, A.Authorities, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(13, "Third party service provider", Ident, "thirdPartyServiceProvider", L.Pack, A.Authorities, G.None, E.Team, C.IfProviderChanges, null, R.MandatoryEspr, true),
        new(14, "Who registers / is responsible for the passport (economic operator)", Ident, "economicOperatorInformation", L.Pack, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(15, "Manufacturer information", Ident, "manufacturerInformation", L.Site, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(16, "Manufacturing place", Ident, "manufacturingPlace", L.Site, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(17, "Manufacturing date", Ident, "manufacturingDate", L.Pack, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(19, "Commercial warranty period for calendar life", Ident, "warrantyPeriod", L.Pack, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, true),
        new(20, "Battery category", Ident, "batteryCategory", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(21, "Battery weight", Ident, "batteryMass", L.Model, A.Public, G.None, E.Team, C.Fixed, "kg", R.Mandatory, true),
        new(22, "Battery status", Ident, "batteryStatus", L.Pack, A.Purchaser, G.None, PurchaserEditors, C.OnStatusChange, null, R.Mandatory, true),
        new(23, "Separate collection symbol", Symbols, "separateCollectionSymbol", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(24, "Symbols for cadmium and lead", Symbols, "symbolsForCadmiumAndLead", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, true),
        new(25, "Carbon footprint label", Symbols, "carbonFootprintLabel", L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, false),
        new(26, "Extinguishing agent", Symbols, "extinguishingAgent", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(27, "Meaning of labels and symbols", Symbols, "meaningOfLabelsAndSymbols", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(28, "EU declaration of conformity", Symbols, "euDeclarationOfConformity", L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(29, "Results of test reports proving compliance", Symbols, "resultsOfTestReportsProvingCompliance", L.Batch, A.Authorities, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(30, "Battery carbon footprint per Functional Unit", Carbon, "batteryCarbonFootprintPerFunctionalUnit", L.Batch, A.Public, G.None, E.Team, C.Fixed, "kgCO2eq/kWh", R.Mandatory, false),
        new(31, "Contribution of raw material acquisition and pre-processing lifecycle stage", Carbon, "contributionOfRawMaterialAcquisitionAndPreProcessingLifecycleStage", L.Batch, A.Public, G.None, E.Team, C.Fixed, "kgCO2eq/kWh", R.Mandatory, false),
        new(32, "Contribution of main product production lifecycle stage", Carbon, "contributionOfMainProductProductionLifecycleStage", L.Batch, A.Public, G.None, E.Team, C.Fixed, "kgCO2eq/kWh", R.Mandatory, false),
        new(33, "Contribution of distribution lifecycle stage", Carbon, "contributionOfDistributionLifecycleStage", L.Batch, A.Public, G.None, E.Team, C.Fixed, "kgCO2eq/kWh", R.Mandatory, false),
        new(34, "Contribution of end of life and recycling lifecycle stage", Carbon, "contributionOfEndOfLifeAndRecyclingLifecycleStage", L.Batch, A.Public, G.None, E.Team, C.Fixed, "kgCO2eq/kWh", R.Mandatory, false),
        new(35, "Carbon footprint performance class", Carbon, "carbonFootprintPerformanceClass", L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, false),
        new(36, "Web link to public carbon footprint study", Carbon, "webLinkToPublicCarbonFootprintStudy", L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, false),
        new(38, "Information of due diligence report", DueDiligence, "informationOfDueDiligenceReport", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, false),
        new(41, "Battery chemistry", Materials, "batteryChemistry", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(42, "Critical raw materials", Materials, "criticalRawMaterials", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(43, "Detailed composition (cathode, anode, electrolyte)", Materials, "materialsUsedInCathodeAnodeAndElectrolyte", L.Model, A.Shared, G.Repair | G.Recycling, E.Team, C.Fixed, null, R.Mandatory, true),
        new(44, "Hazardous substances (other than mercury, cadmium or lead)", Materials, "hazardousSubstancesAndTheirImpact", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(45, "Dismantling information", Circularity, "dismantlingInformation", L.Model, A.Shared, G.Repair | G.Recycling, E.Team, C.Fixed, null, R.Mandatory, true),
        new(46, "Part numbers for components", Circularity, "partNumbersForComponents", L.Model, A.Shared, G.Repair, E.Team, C.Fixed, null, R.Mandatory, true),
        new(47, "Information on sources of spare parts", Circularity, "informationOnSourcesOfSpareParts", L.Model, A.Shared, G.Repair, E.Team, C.Fixed, null, R.Mandatory, true),
        new(48, "Safety measures", Circularity, "safetyMeasures", L.Model, A.Shared, G.Repair | G.Recycling | G.Treatment, E.Team, C.Fixed, null, R.Mandatory, true),
        new(49, "Nickel recycled content share", Circularity, "nickelRecycledContentShare", L.Batch, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, false),
        new(50, "Cobalt recycled content share", Circularity, "cobaltRecycledContentShare", L.Batch, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, false),
        new(51, "Lithium recycled content share", Circularity, "lithiumRecycledContentShare", L.Batch, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, false),
        new(52, "Lead recycled content share", Circularity, "leadRecycledContentShare", L.Batch, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, false),
        new(53, "Renewable content share", Circularity, "renewableContentShare", L.Batch, A.Public, G.None, E.Team, C.Fixed, "%", R.Mandatory, true),
        new(54, "Information on the role of end-users in contributing to waste prevention", Circularity, "informationOnTheRoleOfEndUsersInContributingToWastePrevention", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(55, "Information on the role of end-users in contributing to the separate collection of waste batteries", Circularity, "informationOnTheRoleOfEndUsersInContributingToTheSeparateCollectionOfWasteBatteries", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(56, "Information on battery collection, preparation for second life and on treatment at end of life", Circularity, "informationOnBatteryCollectionPreparationForSecondLifeAndOnTreatmentAtEndOfLife", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true),
        new(57, "Rated capacity", Performance, "ratedCapacity", L.Model, A.Public, G.None, E.Team, C.Fixed, "Ah", R.Mandatory, false),
        new(59, "Capacity fade", Performance, "capacityFade", L.ModelRestatedPerPack, A.Purchaser, G.None, PurchaserEditors, C.RestatedOnStatusChange, "%", R.Mandatory, true),
        new(63, "State of Charge (SoC)", Performance, "stateOfChargeSoC", L.Pack, A.Purchaser, G.None, Live, C.Live, "%", R.Mandatory, true),
        new(64, "Minimum voltage", Performance, "minimumVoltage", L.Model, A.Public, G.None, E.Team, C.Fixed, "V", R.Mandatory, true),
        new(65, "Maximum voltage", Performance, "maximumVoltage", L.Model, A.Public, G.None, E.Team, C.Fixed, "V", R.Mandatory, true),
        new(66, "Nominal voltage", Performance, "nominalVoltage", L.Model, A.Public, G.None, E.Team, C.Fixed, "V", R.Mandatory, true),
        new(67, "Original power capability", Performance, "originalPowerCapability", L.Model, A.Public, G.None, E.Team, C.Fixed, "W", R.Mandatory, true),
        new(69, "Power fade", Performance, "powerFade", L.ModelRestatedPerPack, A.Purchaser, G.None, PurchaserEditors, C.RestatedOnStatusChange, "%", R.Mandatory, true),
        new(70, "Power limit", Performance, "maximumPermittedBatteryPower", L.Model, A.Public, G.None, E.Team, C.Fixed, "W", R.Mandatory, true),
        new(71, "Initial round trip energy efficiency", Performance, "initialRoundTripEnergyEfficiency", L.Model, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, true),
        new(72, "Round trip energy efficiency at 50% of cycle life", Performance, "roundTripEnergyEfficiencyAt50PerCentOfCycleLife", L.Model, A.Public, G.None, E.Team, C.Fixed, "%", R.Conditional, true),
        new(74, "Energy round trip efficiency fade", Performance, "energyRoundTripEfficiencyFade", L.ModelRestatedPerPack, A.Purchaser, G.None, PurchaserEditors, C.RestatedOnStatusChange, "%", R.Conditional, true),
        new(78, "Initial internal resistance of battery cell and pack (module recommended)", Performance, "initialInternalResistanceOfBatteryCellAndPackModuleRecommended", L.Model, A.Public, G.None, E.Team, C.Fixed, "Ohm", R.Mandatory, true),
        new(79, "Internal resistance increase", Performance, "internalResistanceIncreaseOfPackCellAndModuleRecommended", L.ModelRestatedPerPack, A.Purchaser, G.None, PurchaserEditors, C.RestatedOnStatusChange, "%", R.Mandatory, true),
        new(81, "Expected lifetime in calendar years", Performance, "expectedLifetimeInCalendarYears", L.ModelRestatedPerPack, A.Purchaser, G.None, PurchaserEditors, C.RestatedOnStatusChange, "years", R.Mandatory, true),
        new(82, "Expected lifetime - Number of charge-discharge cycles", Performance, "expectedLifetimeNumberOfChargeDischargeCycles", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, true),
        new(83, "Number of full charging and discharging cycles", Performance, "numberOfFullChargingAndDischargingCycles", L.Pack, A.Purchaser, G.None, Live, C.Live, null, R.Conditional, true),
        new(84, "Cycle-life reference test", Performance, "cycleLifeReferenceTest", L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, true),
        new(85, "Charge C-rate of relevant cycle-life test", Performance, "cRateOfRelevantCycleLifeTest", L.Model, A.Public, G.None, E.Team, C.Fixed, "A/Ah", R.Conditional, true),
        // #87 shows the battery system's temperature histogram (E21) on the pages (decision 120, package ET); nobody types it.
        // Still live, so outside the signed part; the list's requirement stays, PassportNeeds says it never blocks.
        new(87, "Temperature information", Performance, TemperatureInformation, L.Pack, A.Purchaser, G.None, E.System, C.Live, null, R.Mandatory, true),
        new(88, "Temperature range when not in use, lower limit", Performance, "temperatureRangeIdleStateLowerBoundary", L.Model, A.Public, G.None, E.Team, C.Fixed, "°C", R.Mandatory, true),
        new(89, "Temperature range when not in use, upper limit", Performance, "temperatureRangeIdleStateUpperBoundary", L.Model, A.Public, G.None, E.Team, C.Fixed, "°C", R.Mandatory, true),
        new(92, "Negative events (such as accidents)", Performance, "informationOnAccidents", L.Pack, A.Purchaser, G.None, PurchaserEditors, C.Live, null, R.Mandatory, true),
    ];

    /// <summary>
    /// The four extreme-temperature times decision 28 added (E1–E4, numbers 1001–1004), no longer kept (decision 120, the
    /// owner's decision of 10 Dec 2026): neither the regulation's passport list nor the EU format has them. Values stored
    /// before stay in the database and are never read; a value sent for them is left out with <see cref="RetiredTemperatureTimesNote"/>.
    /// </summary>
    public static IReadOnlySet<string> RetiredTemperatureTimes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "timeSpentInExtremeTemperaturesAboveBoundary",
        "timeSpentInExtremeTemperaturesBelowBoundary",
        "timeSpentChargingDuringExtremeTemperaturesAboveBoundary",
        "timeSpentChargingDuringExtremeTemperaturesBelowBoundary",
    };

    /// <summary>What a sender is told about a value sent for E1–E4.</summary>
    public const string RetiredTemperatureTimesNote = "the extreme-temperature times (E1–E4) are no longer kept, so this value was left out";

    /// <summary>#87, which the pages show as the battery system's temperature histogram (E21; decision 120).</summary>
    public const string TemperatureInformation = "temperatureInformation";

    /// <summary>Why a value sent for #87 is refused, whoever sends it.</summary>
    public const string TemperatureInformationRefusal = "#87 shows the battery system's temperature histogram (E21)";

    /// <summary>E23: whole charging cycles, from the export's <c>equivalentChargeCycles</c> (decision 123); the EU's name.</summary>
    public const string ChargingCycles = "numberOfChargingCycles";

    /// <summary>E24: whole discharging cycles, from the export's <c>equivalentDischargeCycles</c> (decision 123); the EU's name.</summary>
    public const string DischargingCycles = "numberOfDischargingCycles";

    /// <summary>#83, the combined count (the export's <c>equivalentChargeAndDischargeCycles</c>): E23's and E24's fallback.</summary>
    public const string FullCycles = "numberOfFullChargingAndDischargingCycles";

    public const string ManufacturingCity = "manufacturingCity";
    public const string ManufacturingRegion = "manufacturingRegion";
    public const string ManufacturingCountry = "manufacturingCountry";
    public const string BatchNumber = "batchNumber";
    public const string NotInUseTemperatureRangeTest = "notInUseTemperatureRangeTest";
    public const string ChemicalSymbol = "chemicalSymbol";

    /// <summary>#42, chosen from the EU's list of critical raw materials (G16).</summary>
    public const string CriticalRawMaterials = "criticalRawMaterials";

    /// <summary>
    /// The ten end-of-life texts of the EU's <c>wasteBatteryPreventionManagementInfo</c> (G23), under the EU's names, in
    /// the EU's order: E11 to E20, one group on the model.
    /// </summary>
    public static IReadOnlyList<(string Property, string Name)> EndOfLifeTexts { get; } =
    [
        ("endUserRoleInWastePrevention", "End of life: the user's role in preventing waste"),
        ("endUserRoleInSeparateCollection", "End of life: the user's role in separate collection"),
        ("separateCollectionPoints", "End of life: separate collection points"),
        ("takeBackCollectionPoints", "End of life: take-back points"),
        ("preparationForReuseFacilities", "End of life: facilities preparing batteries for re-use"),
        ("preparationForRepurposingFacilities", "End of life: facilities preparing batteries for repurposing"),
        ("wasteBatteryTreatmentFacilities", "End of life: treatment facilities for waste batteries"),
        ("wasteBatterySafetyInstructions", "End of life: safety instructions for waste batteries"),
        ("batteryLabelSymbolMeaning", "End of life: meaning of the symbols on the battery"),
        ("batterySubstancesImpact", "End of life: the substances' impact on health and the environment"),
    ];

    /// <summary>
    /// Decision 94 (package R1): the values the EU's battery format 1.0.0 requires that the file doesn't hold, kept in
    /// the EU's shape and under the EU's names, so that the EU view (R2) only has to copy them. All public, as in the EU's
    /// public view. Numbers 1005 on; pages show E5 on.
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> EuValues { get; } =
    [
        new(1005, "Manufacturing locality", Ident, ManufacturingCity, L.Site, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true, "E5"),
        new(1006, "Manufacturing region", Ident, ManufacturingRegion, L.Site, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, false, "E6"),
        new(1007, "Manufacturing country", Ident, ManufacturingCountry, L.Site, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true, "E7"),
        new(1008, "Batch label", Ident, BatchNumber, L.Batch, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true, "E8"),
        new(1009, "Cadmium or lead symbol shown", Symbols, ChemicalSymbol, L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Conditional, true, "E9"),
        new(1010, "Reference test for the not-in-use temperature range", Performance, NotInUseTemperatureRangeTest, L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true, "E10"),
        .. EndOfLifeTexts.Select((text, index) => new AttributeDefinition(1011 + index, text.Name, Circularity, text.Property, L.Model, A.Public, G.None, E.Team, C.Fixed, null, R.Mandatory, true, $"E{11 + index}")),
    ];

    /// <summary>
    /// Package HI (the owner's decision of 7 Dec 2026): the time the battery spent at each temperature and at each state
    /// of charge, which the EU's passport shows (its <c>environmentalConditionHistogramSet</c> and
    /// <c>stateOfChargeHistogram</c>). Live pack values from the battery system's export, kept as received, one number of
    /// seconds per band; the bands are assumed in <see cref="Histograms"/> until the export team confirms. Seen by
    /// readers of the battery's own data, as the EU's restricted view; nobody types them, and they never block publishing.
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> HistogramValues { get; } =
    [
        new(1021, "Time at each temperature", Performance, Histograms.TemperatureProperty, L.Pack, A.Purchaser, G.None, Live, C.Live, Histograms.Unit, R.Conditional, false, "E21"),
        new(1022, "Time at each state of charge", Performance, Histograms.StateOfChargeProperty, L.Pack, A.Purchaser, G.None, Live, C.Live, Histograms.Unit, R.Conditional, false, "E22"),
    ];

    /// <summary>
    /// Decision 123 (package ET): the charging and the discharging cycles, each counted on its own by the battery system
    /// (whole cycles), which #83 shows on two lines and the EU view sends to its two fields. Live pack values with #83's
    /// readers and editors. A battery that only has #83 (the combined count) shows that number on both lines.
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> CycleValues { get; } =
    [
        new(1023, "Charging cycles", Performance, ChargingCycles, L.Pack, A.Purchaser, G.None, Live, C.Live, null, R.Conditional, false, "E23"),
        new(1024, "Discharging cycles", Performance, DischargingCycles, L.Pack, A.Purchaser, G.None, Live, C.Live, null, R.Conditional, false, "E24"),
    ];

    /// <summary>
    /// The values added beyond the file: the EU's values (E5–E20), the histograms (E21, E22), then the two cycle counts
    /// (E23, E24). E1–E4 are no longer kept (decision 120).
    /// </summary>
    public static IReadOnlyList<AttributeDefinition> Extensions { get; } = [.. EuValues, .. HistogramValues, .. CycleValues];

    /// <summary>Every attribute the app keeps: the file's, then the extensions.</summary>
    public static IReadOnlyList<AttributeDefinition> All { get; } = [.. FileAttributes, .. Extensions];

    private static readonly Dictionary<int, AttributeDefinition> ByNumberIndex = All.ToDictionary(a => a.Number);
    private static readonly Dictionary<string, AttributeDefinition> ByPropertyIndex = All.ToDictionary(a => a.Property, StringComparer.Ordinal);

    public static AttributeDefinition ByNumber(int number) =>
        ByNumberIndex.TryGetValue(number, out var attribute)
            ? attribute
            : throw new KeyNotFoundException($"The catalogue has no attribute {number}.");

    public static AttributeDefinition? FindByProperty(string property) => ByPropertyIndex.GetValueOrDefault(property);

    /// <summary>
    /// When a conditional attribute applies (J-9), in plain words, from the V3 file's "other exemptions" column. The file
    /// gives none for #19; its definition (the commercial warranty period) says when it applies.
    /// </summary>
    private static readonly Dictionary<int, string> ConditionTexts = new()
    {
        [19] = "Only when the battery has a commercial warranty.",
        [24] = "Not needed when the battery's lead and cadmium are below the thresholds for the symbols.",
        // Decision 140: the Commission's guidance V4 defers the recycled content shares (#49 to #52) past February 2027.
        [49] = "Not needed when the battery contains no nickel. " + RecycledContentLater,
        [50] = "Not needed when the battery contains no cobalt. " + RecycledContentLater,
        [51] = "Not needed when the battery contains no lithium. " + RecycledContentLater,
        [52] = "Not needed when the battery contains no lead. " + RecycledContentLater,
        [71] = "Not needed for non-cycle applications.",
        [72] = "Not needed for non-cycle applications.",
        [74] = "Not needed for non-cycle applications.",
        [82] = "Not needed for non-cycle applications.",
        [83] = "Not needed for non-cycle applications.",
        [84] = "Not needed for non-cycle applications.",
        [85] = "Not needed for non-cycle applications.",
        [1006] = "Optional: the EU takes a region beside the city.",
    };

    /// <summary>
    /// The recycled content shares (#49 to #52): the Commission's guidance V4 (decision 140) says they aren't to be filled
    /// in from February 2027 and come later, as Article 8 sets out. They never block publishing, as before.
    /// </summary>
    public static IReadOnlySet<int> RecycledContentShares { get; } = new HashSet<int> { 49, 50, 51, 52 };

    /// <summary>
    /// The names the external API's <c>name</c> field has always given (an integration contract): the V3 file's own
    /// names, kept where decision 140 gave the pages the Commission's wording. Every other attribute's API name is its
    /// page name, as before.
    /// </summary>
    public static IReadOnlyDictionary<int, string> ApiNames { get; } = new Dictionary<int, string>
    {
        [14] = "Economic operator information",
        [19] = "Warranty period of the battery",
        [21] = "Battery mass",
        [43] = "Materials used in cathode, anode and electrolyte",
        [44] = "Hazardous substances and their impact",
        [45] = "Dismantling information: Manuals for the removal and the disassembly of the battery pack",
        [79] = "Internal resistance increase of pack (cell and module recommended)",
        [85] = "C-rate of relevant cycle-life test",
        [88] = "Temperature range idle state, lower boundary",
        [89] = "Temperature range idle state, upper boundary",
        [92] = "Information on accidents",
        [1005] = "Manufacturing city",
        [1010] = "Test of the idle temperature range",
    };

    /// <summary>The attribute's name in the external API's <c>name</c> field: unchanged by decision 140.</summary>
    public static string ApiName(AttributeDefinition attribute) => ApiNames.GetValueOrDefault(attribute.Number, attribute.Name);

    /// <summary>
    /// The regulation's reference behind a passport value's ⓘ (G1, decision 138a): "#21 · Battery weight", the number
    /// and the page's own name (decision 140), or "E22 · " and the name for a value added beyond the file.
    /// </summary>
    public static string Reference(AttributeDefinition attribute) => $"{attribute.Label} · {attribute.Name}";

    /// <summary>The date note under each recycled content share in the editors (decision 140), after its condition.</summary>
    public const string RecycledContentLater = "Not needed from February 2027; required later, as Article 8 sets out.";

    /// <summary>The condition of a conditional attribute of the file, or of an EU value; null for the others.</summary>
    public static string? ConditionOf(AttributeDefinition attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return ConditionTexts.GetValueOrDefault(attribute.Number);
    }
}
