using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Assembly;

/// <summary>
/// #87 "Temperature information" as the BatteryPass data model has it (its Performance part 1.2.0,
/// <c>TemperatureConditionsEntity</c>; the owner's decision of 7 Dec 2026, package T87): the four extreme-temperature times
/// in minutes (E1–E4, from the battery system's export) and when they were measured. The app makes it whenever a passport
/// is put together; nobody types it. A battery whose #87 was typed as a temperature before keeps that value, shown as
/// the old reading, until the four times come.
/// </summary>
public static class TemperatureInformation
{
    /// <summary>The data model's name for the measurement time.</summary>
    public const string LastUpdate = "lastUpdate";

    /// <summary>What the pages call a temperature typed before the decision.</summary>
    public const string OldReadingLabel = "Old temperature reading";

    /// <summary>The data model's name of each time, with the extension it is kept in (E1–E4), in the data model's order.</summary>
    public static IReadOnlyList<(string Part, AttributeDefinition Time)> Parts { get; } =
    [
        ("timeExtremeHighTemp", AttributeCatalog.TemperatureTimes[0]),
        ("timeExtremeLowTemp", AttributeCatalog.TemperatureTimes[1]),
        ("timeExtremeHighTempCharging", AttributeCatalog.TemperatureTimes[2]),
        ("timeExtremeLowTempCharging", AttributeCatalog.TemperatureTimes[3]),
    ];

    /// <summary>
    /// #87 for a battery with these stored values: the four times and the latest of their measurement times when all four
    /// are stored (the data model wants all four); otherwise a temperature typed before, as it was; otherwise none. Its
    /// time and source are those of the newest of the four.
    /// </summary>
    public static AttributeValue? Of(IReadOnlyDictionary<string, AttributeValue>? values)
    {
        if (values is null)
        {
            return null;
        }

        var times = Parts.Select(part => (part.Part, Stored: values.GetValueOrDefault(part.Time.Property))).ToArray();
        if (times.Any(time => time.Stored is null))
        {
            return values.GetValueOrDefault(AttributeCatalog.TemperatureInformation);
        }

        var newest = times.Select(time => time.Stored!).MaxBy(stored => stored.GeneratedAtUtc)!;
        var value = new JsonObject();
        foreach (var (part, stored) in times)
        {
            value[part] = stored!.Value.DeepClone();
        }

        value[LastUpdate] = PassportAssembler.FormatTimestamp(newest.GeneratedAtUtc);
        return new AttributeValue { Value = value, GeneratedAtUtc = newest.GeneratedAtUtc, Source = newest.Source, Who = newest.Who };
    }

    /// <summary>True for #87 made from the four times.</summary>
    public static bool IsTimes(JsonNode? value) => value is JsonObject times && times.ContainsKey(Parts[0].Part);

    /// <summary>True for a temperature typed before the decision, in the v2.0.1 file's shape (°C).</summary>
    public static bool IsOldReading(JsonNode? value) => value is JsonObject reading && reading.ContainsKey("celsiusValue");
}
