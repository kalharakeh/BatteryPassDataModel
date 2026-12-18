// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Uploads;

/// <summary>
/// The battery system's JSON export, mapping <c>BMS2_ACO</c> (design 8.3, decisions 17, 28 and 31; step 5b). One export is
/// one battery: its serial number and export time from <c>metadata</c>, its live values from <c>values</c>, and its
/// module list from <c>metadata.identifiers.deviceIdentifiers.childrenIdentifiers</c>. Everything else in the export
/// isn't in the passport and is ignored.
/// </summary>
public sealed partial class BmsExportFormat : IUploadAdapter
{
    // Designed and written by Kassem Al-Harakeh.
    public const string Mapping = "BMS2_ACO";

    /// <summary>The mapping version the adapter was checked against; another version is read the same way, with a note.</summary>
    public const string CheckedVersion = "01.32.07";

    /// <summary>The earliest production month the export's date is taken for (decision 63).</summary>
    public const string EarliestProductionMonth = "2015-01";

    /// <summary>Why the export's production date isn't taken as #17 (decision 63).</summary>
    public static string ProductionDateCantBeRight(string produced) => $"the export's production date {produced} can't be right, so #17 is left as it is; type it";

    /// <summary>
    /// The owner's decision of 2 Dec 2026 (package ME): #17 taken from the export's own month, as the export has no
    /// production date that can be used.
    /// </summary>
    public static string ManufacturingDateFromExport(string month) => $"{TakenFromTheExport}{month}, as the export has no production date that can be used; correct it on the battery's page before publishing if it's wrong";

    /// <summary>True for the note <see cref="ManufacturingDateFromExport"/> gives.</summary>
    public static bool TookTheExportsMonth(string note) => note.StartsWith(TakenFromTheExport, StringComparison.Ordinal);

    private const string TakenFromTheExport = "the manufacturing date was taken from the export's date, ";

    public bool Reads(JsonObject file) => file["metadata"] is JsonObject metadata && metadata["mappingName"] is JsonValue;

    public UploadDocument Read(JsonObject file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var metadata = (JsonObject)file["metadata"]!;
        var mapping = Text(metadata["mappingName"]);
        if (mapping != Mapping)
        {
            return UploadDocument.Unreadable($"the export's mapping \"{mapping}\" isn't one this app reads; it reads {Mapping}");
        }

        var format = $"{Mapping} {Text(metadata["mappingVersion"]) ?? "(no version)"}";
        var device = metadata["identifiers"]?["deviceIdentifiers"] as JsonObject;
        var serial = Text(device?["serialNumber"]);
        if (serial is null)
        {
            return new UploadDocument(format, [new UploadEntry(1, string.Empty, null, new Dictionary<string, JsonNode?>(), "the export has no serial number (metadata.identifiers.deviceIdentifiers.serialNumber)")]);
        }

        DateTime? measuredAt = null;
        if (metadata["exportedAt"] is { } exported)
        {
            // Without an offset the time is UTC, on every server (H1 round two).
            if (Text(exported) is not { } stamp || !BatteryPassWeb.Services.MeasuredAtRule.TryReadSent(stamp, out var parsed))
            {
                return new UploadDocument(format, [new UploadEntry(1, serial, null, new Dictionary<string, JsonNode?>(), "the export's exportedAt isn't a time")]);
            }

            measuredAt = parsed;
        }

        var notes = new List<string>();
        if (Text(metadata["mappingVersion"]) != CheckedVersion)
        {
            notes.Add($"read as mapping version {CheckedVersion}, the one this app was checked against");
        }

        var values = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        var exportValues = file["values"] as JsonObject ?? new JsonObject();

        // #63: the readable text, e.g. "27.1 %", as a whole percent; the raw number is on another scale.
        if (Formatted(exportValues, "stateOfCharge") is { } charge)
        {
            if (PercentText().Match(charge) is { Success: true } percent)
            {
                values["stateOfChargeSoC"] = (int)Math.Round(double.Parse(percent.Groups[1].Value, CultureInfo.InvariantCulture), MidpointRounding.AwayFromZero);
            }
            else
            {
                notes.Add($"the export's state of charge \"{charge}\" isn't a percentage, so #63 is left as it is");
            }
        }

        // #83: whole cycles completed; E23 and E24 (decision 123): the charging and the discharging cycles, each whole.
        // #83 stays the export's combined count, which the pages and the EU view fall back on when a count is missing.
        foreach (var (exportName, property) in new[]
        {
            ("equivalentChargeAndDischargeCycles", AttributeCatalog.FullCycles),
            ("equivalentChargeCycles", AttributeCatalog.ChargingCycles),
            ("equivalentDischargeCycles", AttributeCatalog.DischargingCycles),
        })
        {
            if (Raw(exportValues, exportName) is { } cycles)
            {
                values[property] = (int)Math.Floor(cycles);
            }
        }

        // The export's extreme-temperature times (timeSpentInExtreme…) are no longer read: E1–E4 aren't kept (decision 120).

        // E21 and E22 (package HI): the two histograms, kept as received, one number per band. A list of the wrong length
        // or with a number below zero is left out with a note, as a state of charge that isn't a percentage is. An entry that
        // isn't an object with a raw list gets the same kind of note (review fix 3).
        foreach (var histogram in Histograms.All)
        {
            if (exportValues[histogram.ExportName] is not { } sent)
            {
                continue;
            }

            var label = AttributeCatalog.FindByProperty(histogram.Property)!.Label;
            if (sent is not JsonObject entry || entry["raw"] is not JsonArray raw)
            {
                notes.Add($"the export's {histogram.What} {Histograms.NotAList}, so {label} is left as it is");
            }
            else if (Histograms.Problem(histogram, raw) is { } wrong)
            {
                notes.Add($"the export's {histogram.What} {wrong}, so {label} is left as it is");
            }
            else
            {
                values[histogram.Property] = raw.DeepClone();
            }
        }

        // #17: year and month (decision 18), readable only when the export has it. It only fills a battery that has none
        // (a new draft): once set, the team corrects it on the battery's page (decision 35, Q15). Taken only when it can
        // be true: not before 2015-01 and not after the export's own month; a real core's export carried the placeholder
        // 2000-01 (decision 63, round three 6).
        var thisMonth = DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string? cantBeRight = null;
        if (Formatted(exportValues, "productionDate") is { } produced && YearMonth().IsMatch(produced))
        {
            // The upper limit is the earlier of the export's month and this month: an exportedAt in 2099 lifts nothing (round four, 7).
            var now = DateTime.UtcNow;
            var latest = (measuredAt is { } exportMonth && exportMonth < now ? exportMonth : now).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (Believable(produced, latest))
            {
                values["manufacturingDate"] = produced;
            }
            else
            {
                cantBeRight = ProductionDateCantBeRight(produced);
            }
        }

        // Package ME (the owner's decision of 2 Dec 2026): without a production date that can be used (the real exports
        // carry the all-zeros array), #17 takes the month of the export's own date, in UTC, when that month can be true
        // itself. It fills the same drafts only; the note says so when it does, and nothing new is said when it doesn't.
        Dictionary<string, DerivedFill>? derived = null;
        if (!values.ContainsKey("manufacturingDate") && measuredAt is { } exportedAt
            && exportedAt.ToString("yyyy-MM", CultureInfo.InvariantCulture) is var month && Believable(month, thisMonth))
        {
            values["manufacturingDate"] = month;
            derived = new Dictionary<string, DerivedFill>(StringComparer.Ordinal) { ["manufacturingDate"] = new DerivedFill(ManufacturingDateFromExport(month), cantBeRight) };
        }
        else if (cantBeRight is not null)
        {
            notes.Add(cantBeRight);
        }

        // The remaining capacity isn't passport data; it is kept to suggest the capacity fade (J-11, Q16).
        decimal? remaining = null;
        if (Formatted(exportValues, "remainingCapacityAh") is { } capacity && AmpereHours().Match(capacity) is { Success: true } ah)
        {
            remaining = decimal.Parse(ah.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        IReadOnlyList<BatteryModule> modules = [];
        string? problem = null;
        if (device is not null)
        {
            (modules, problem) = ModuleList.FromDevice(device);
        }

        // Decision 146: modules show nowhere, so a module list the export couldn't give gets no note; an empty list never
        // overwrites the stored one.
        _ = problem;

        return new UploadDocument(format, [new UploadEntry(1, serial, measuredAt, values, Modules: modules, Notes: notes, FillOnly: ["manufacturingDate"], RemainingCapacityAh: remaining, Derived: derived, SoftwareVersion: SoftwareShown(metadata))]);
    }

    private static bool Believable(string month, string latest) =>
        string.CompareOrdinal(month, EarliestProductionMonth) >= 0 && string.CompareOrdinal(month, latest) <= 0;

    private static string? Formatted(JsonObject values, string name) => Text(values[name]?["formatted"]);

    private static double? Raw(JsonObject values, string name) =>
        values[name]?["raw"] is JsonValue raw && raw.GetValueKind() == JsonValueKind.Number
            && double.Parse(raw.ToJsonString(), CultureInfo.InvariantCulture) is var number && number >= 0
            ? number
            : null;

    /// <summary>
    /// The software version the export shows (package SV1): its mappingVersion, e.g. "01.32.07", which is ACO's version
    /// (decision 1); the last word when it is given with the mapping's name, e.g. "BMS2_ACO 01.32.07".
    /// </summary>
    public static string? SoftwareShown(JsonObject metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return Text(metadata["mappingVersion"])?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[^1];
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Trim() is { Length: > 0 } text ? text : null;

    [GeneratedRegex(@"^([0-9]{1,3}(?:\.[0-9]+)?)\s*%$")] // 0 to 9 only: double.Parse reads no other digits (round four, 6)
    private static partial Regex PercentText();

    [GeneratedRegex(@"^[0-9]{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex YearMonth();

    [GeneratedRegex(@"^([0-9]{1,6}(?:\.[0-9]+)?)\s*Ah$")]
    private static partial Regex AmpereHours();
}
