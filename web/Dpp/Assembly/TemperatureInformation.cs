// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Assembly;

/// <summary>
/// #87 "Temperature information" (the owner's decision of 10 Dec 2026, decision 120, package ET): the passport pages
/// show the battery system's temperature histogram (E21, the time at each temperature) as #87. The four
/// extreme-temperature times (E1–E4) of package T87 are no longer kept: they aren't in the regulation's passport list nor
/// in the EU format. Nobody types #87. A battery whose #87 was typed as a temperature before keeps that value, shown as
/// the old reading, until its histogram comes.
/// </summary>
public static class TemperatureInformation
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>What the pages call a temperature typed before the decision of 7 Dec 2026.</summary>
    public const string OldReadingLabel = "Old temperature reading";

    /// <summary>
    /// #87 in the passport's data for a battery with these stored values: a temperature typed before, as it was, even
    /// beside a temperature histogram, so the v2.0.1 file's required #87 stays (the pages show E21 in its place);
    /// otherwise none. Stored extreme-temperature times (E1–E4) are left in the database and no longer read.
    /// </summary>
    public static AttributeValue? Of(IReadOnlyDictionary<string, AttributeValue>? values) =>
        values?.GetValueOrDefault(AttributeCatalog.TemperatureInformation) is { } stored && IsOldReading(stored.Value) ? stored : null;

    /// <summary>True for a temperature typed before the decision of 7 Dec 2026, in the v2.0.1 file's shape (°C).</summary>
    public static bool IsOldReading(JsonNode? value) => value is JsonObject reading && reading.ContainsKey("celsiusValue");
}
