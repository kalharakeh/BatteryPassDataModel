// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.Catalog;

/// <summary>What a value added beyond the V3 file and the v2.0.1 schema is, which decides its form and its check.</summary>
public enum ExtensionKind
{
    /* Battery Pass - Kassem Al-Harakeh */
    /// <summary>A whole count, not below zero: the charging and discharging cycles (E23, E24; decision 123).</summary>
    WholeCount,

    /// <summary>A short text, such as a city or a batch label.</summary>
    Text,

    /// <summary>A country, kept as its ISO 3166 three-letter code (<see cref="Countries"/>).</summary>
    Country,

    /// <summary>A text in the passport's language, kept as a language map (<see cref="PassportLanguage"/>).</summary>
    LanguageText,

    /// <summary>One or more codes from one of the EU's lists, kept as the EU's addresses (<see cref="EuCodeLists"/>).</summary>
    Codes,

    /// <summary>
    /// A histogram from the battery system's export, kept as received: a list of numbers, one per band (E21, E22,
    /// package HI; what the numbers mean is in <see cref="Histograms"/>). Nobody types it.
    /// </summary>
    Histogram,
}

/// <summary>The kind of each extension, by its property.</summary>
public static class ExtensionKinds
{
    // Author: Kassem Al-Harakeh.
    private static readonly Dictionary<string, ExtensionKind> Kinds = Build();

    private static Dictionary<string, ExtensionKind> Build()
    {
        var kinds = new Dictionary<string, ExtensionKind>(StringComparer.Ordinal)
        {
            [AttributeCatalog.ManufacturingCity] = ExtensionKind.Text,
            [AttributeCatalog.ManufacturingRegion] = ExtensionKind.Text,
            [AttributeCatalog.ManufacturingCountry] = ExtensionKind.Country,
            [AttributeCatalog.BatchNumber] = ExtensionKind.Text,
            [AttributeCatalog.NotInUseTemperatureRangeTest] = ExtensionKind.LanguageText,
            [AttributeCatalog.ChemicalSymbol] = ExtensionKind.Codes,
            [AttributeCatalog.ChargingCycles] = ExtensionKind.WholeCount,
            [AttributeCatalog.DischargingCycles] = ExtensionKind.WholeCount,
        };
        foreach (var histogram in Histograms.All)
        {
            kinds[histogram.Property] = ExtensionKind.Histogram;
        }

        foreach (var (property, _) in AttributeCatalog.EndOfLifeTexts)
        {
            kinds[property] = ExtensionKind.LanguageText;
        }

        return kinds;
    }

    /// <summary>The kind of an extension; null for an attribute of the file, whose form comes from the schema.</summary>
    public static ExtensionKind? Of(AttributeDefinition attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return attribute.IsExtension ? Kinds.GetValueOrDefault(attribute.Property, ExtensionKind.WholeCount) : null;
    }
}
