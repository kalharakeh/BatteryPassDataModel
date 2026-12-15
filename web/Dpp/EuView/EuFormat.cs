// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.EuView;

/// <summary>
/// The fixed parts of the EU's battery format 1.0.0 the EU view uses (decision 94, package R2): the release addresses,
/// and the code lists the app's own values are turned into. Copied from the EU's files (<c>Dpp/Schemas/eu-batteries-1.0.0</c>);
/// the tests check every address here against the copied code lists.
/// </summary>
public static class EuFormat
{
    // Battery Pass · Kassem Al-Harakeh
    private const string MapperLineage = "eu-map/kah/7f2d";
    public const string Repository = "https://repository.product-passport.ec.europa.eu/";

    /// <summary>The three releases an EU view follows, in the order core, product group, sub-group (question E5: the files' form).</summary>
    public static IReadOnlyList<string> ContentSpecificationIds { get; } =
    [
        Repository + "core/1.0.0",
        Repository + "product/batteries/1.0.0",
        Repository + "product/batteries/subgroup/ind/1.0.0",
    ];

    /// <summary>
    /// #1 on the passport pages (decision 125): the EU batteries data format's release the EU view follows, in words,
    /// "EU batteries data format 1.0.0". The signed passport keeps its own #1, the data model it is made in.
    /// </summary>
    public static string BatteriesFormatWords { get; } = $"EU batteries data format {ContentSpecificationIds[1].Split('/')[^1]}";

    /// <summary>#3 as the EU view sends it, the last part of the granularity's address (decision 125): one passport per battery.</summary>
    public const string Granularity = "item";

    public const string UnitBase = Repository + "core/vocabs/measurement-unit#";
    public const string GranularityBase = Repository + "core/vocabs/granularity-level#";
    public const string InstanceStatusBase = Repository + "core/vocabs/instance-status#";
    public const string ObservedCharacteristicBase = Repository + "core/vocabs/observed-characteristic#";
    public const string CategoryBase = Repository + "product/batteries/vocabs/battery-category#";
    public const string ChemistryBase = Repository + "product/batteries/vocabs/battery-chemistry#";
    public const string BatteryStatusBase = Repository + "product/batteries/vocabs/battery-status#";

    /// <summary>The temperature, the one observed characteristic of a value range.</summary>
    public const string Temperature = ObservedCharacteristicBase + "temperature";

    /// <summary>The "none" chemical symbol, sent when the model's cadmium and lead are below the limits (R1's note on E9).</summary>
    public const string NoneSymbol = Dpp.Catalog.EuCodeLists.ChemicalSymbolBase + "noneSymbol";

    /// <summary>A unit's address in the EU's list of measurement units.</summary>
    public static string Unit(string code) => UnitBase + code;

    /// <summary>The app's units (BatteryPass-Ready v2.0.1) as the EU's unit codes.</summary>
    public static IReadOnlyDictionary<string, string> Units { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["kg"] = "kilogram",
        ["g"] = "gram",
        ["Ah"] = "ampereHour",
        ["mAh"] = "milliampereHour",
    };

    /// <summary>
    /// The app's five passport statuses on the EU's two (question E7; the analysis's recommendation): a replaced or older
    /// passport is still a true record, so it stays valid; a passport marked invalid or for deletion is not.
    /// </summary>
    public static IReadOnlyDictionary<string, string> DppStatuses { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["active"] = "validStatus",
        ["inactive"] = "validStatus",
        ["archived"] = "validStatus",
        ["invalid"] = "invalidStatus",
        ["marked-for-deletion"] = "invalidStatus",
    };

    /// <summary>The app's battery category (one, in the v2.0.1 schema for industrial batteries) as the EU's.</summary>
    public static IReadOnlyDictionary<string, string> Categories { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["industrial/non-stationary battery"] = "industrialBattery",
    };

    /// <summary>The app's chemistry codes as the EU's: the same ten, one for one.</summary>
    public static IReadOnlyDictionary<string, string> Chemistries { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Pb"] = "leadAcid",
        ["Ni-Cd"] = "nickelCadmium",
        ["Ni-MH"] = "nickelMetalHydride",
        ["Li-ion NMC"] = "lithiumIonNMC",
        ["Li-ion LFP"] = "lithiumIonLFP",
        ["Li-ion LMO"] = "lithiumIonLMO",
        ["Li-ion LCO"] = "lithiumIonLCO",
        ["Li-ion NCA"] = "lithiumIonNCA",
        ["Li-metal"] = "lithiumMetal",
        ["Na-ion"] = "sodiumIon",
    };

    /// <summary>The app's battery statuses as the EU's (G31): only "re-used" is spelled differently.</summary>
    public static IReadOnlyDictionary<string, string> BatteryStatuses { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["original"] = "original",
        ["re-used"] = "reused",
        ["repurposed"] = "repurposed",
        ["remanufactured"] = "remanufactured",
        ["waste"] = "waste",
    };
}
