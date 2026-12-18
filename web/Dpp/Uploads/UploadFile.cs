// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Uploads;

/// <summary>
/// One battery's entry in an upload, whatever the file's format: how the file names the battery, when its values were
/// measured, and the values by the schema's property names (design 8.2).
/// </summary>
/// <param name="Number">The entry's place in the file, from 1.</param>
/// <param name="NamedAs">The battery ID (#6) or serial number (#11) the file names the battery by.</param>
/// <param name="MeasuredAtUtc">When every value of the entry was generated; the upload time when null.</param>
/// <param name="Problem">Why the entry can't be used as it is; null when it can.</param>
/// <param name="Modules">The battery's module list, when the file has one (the battery system's export, decision 31).</param>
/// <param name="Notes">What the file's adapter wants the sender to know, e.g. a value it couldn't read.</param>
/// <param name="FillOnly">Keys that only fill a battery without a value, left out silently otherwise (the export's #17).</param>
/// <param name="Status">A status change the entry asks for (step 5d); null for values only.</param>
/// <param name="RemainingCapacityAh">The measured remaining capacity, kept as app data for the fade suggestion (J-11).</param>
/// <param name="Derived">
/// Fill-only values the file doesn't state but its adapter worked out (the export's month as #17, package ME), with what to
/// say when one is used and when it isn't (null: nothing, and no "isn't used" note either).
/// </param>
/// <param name="SoftwareVersion">The software version the file shows the battery runs (the export's mappingVersion, package SV1); null when it shows none.</param>
public sealed record UploadEntry(
    int Number,
    string NamedAs,
    DateTime? MeasuredAtUtc,
    IReadOnlyDictionary<string, JsonNode?> Values,
    string? Problem = null,
    IReadOnlyList<BatteryModule>? Modules = null,
    IReadOnlyList<string>? Notes = null,
    IReadOnlyCollection<string>? FillOnly = null,
    decimal? RemainingCapacityAh = null,
    UploadStatus? Status = null,
    IReadOnlyDictionary<string, DerivedFill>? Derived = null,
    string? SoftwareVersion = null);

/// <summary>What an upload says about a fill-only value its adapter worked out (package ME): when it is used, and when it isn't.</summary>
public sealed record DerivedFill(string Used, string? Unused);

/// <summary>
/// A status change in an upload entry (design 8.2, decision 35 Q20): what happened. No repair since decision 135: an
/// entry with <c>"reason": "repair"</c> is refused with <see cref="NativeUploadFormat.RepairIsNoStatus"/>.
/// </summary>
public sealed record UploadStatus(StatusEvent What);

/// <summary>A file read by its format's adapter: the format, its entries, or why it can't be read at all.</summary>
public sealed record UploadDocument(string? Format, IReadOnlyList<UploadEntry> Entries, string? Problem = null)
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    public static UploadDocument Unreadable(string problem, string? format = null) => new(format, [], problem);
}

/// <summary>
/// Turns one file format into upload entries (design 8.1): the native format here, the battery system's export in
/// step 5b. Every entry then goes through the same save pipeline.
/// </summary>
public interface IUploadAdapter
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>True when the file is in this adapter's format.</summary>
    bool Reads(JsonObject file);

    UploadDocument Read(JsonObject file);
}

/// <summary>
/// The app's own upload format (design 8.2): <c>{"format": "dpp-v3-upload/1", "batteries": [...]}</c>, each battery named
/// by <c>uniqueProductIdentifier</c> or <c>batterySerialNumber</c>, with an optional <c>measuredAt</c> and its
/// <c>values</c> by the schema's property names.
/// </summary>
public sealed class NativeUploadFormat : IUploadAdapter
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public const string Format = "dpp-v3-upload/1";

    /// <summary>
    /// Why an entry with <c>"reason": "repair"</c> is refused (decision 135): a repair isn't a status change, and the
    /// regulation asks for no repair record.
    /// </summary>
    public const string RepairIsNoStatus = "a repair isn't a status change; leave reason out, and if a value changed, the team corrects it with \"Correct the values\" on the battery's page";

    /// <summary>Why an entry with any other reason is refused: no reason is read since decision 135.</summary>
    public const string NoReason = "an entry gives no reason; leave reason out";

    public bool Reads(JsonObject file) => file["format"] is JsonValue;

    public UploadDocument Read(JsonObject file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file["format"] is not JsonValue value || !value.TryGetValue<string>(out var format) || format != Format)
        {
            return UploadDocument.Unreadable($"the format {file["format"]?.ToJsonString()} isn't one this app reads; use \"{Format}\"");
        }

        if (file["batteries"] is not JsonArray batteries || batteries.Count == 0)
        {
            return UploadDocument.Unreadable("the file lists no batteries (\"batteries\": [...])", Format);
        }

        if (batteries.Count > UploadService.MaxBatteries)
        {
            return UploadDocument.Unreadable($"the file lists {batteries.Count} batteries; one upload takes at most {UploadService.MaxBatteries}", Format);
        }

        return new UploadDocument(Format, batteries.Select((battery, index) => Entry(index + 1, battery)).ToArray());
    }

    private static UploadEntry Entry(int number, JsonNode? battery)
    {
        if (battery is not JsonObject entry)
        {
            return Broken(number, string.Empty, "the entry isn't a JSON object");
        }

        var namedAs = Text(entry["uniqueProductIdentifier"]) ?? Text(entry["batterySerialNumber"]);
        if (namedAs is null)
        {
            return Broken(number, string.Empty, "name the battery by uniqueProductIdentifier or batterySerialNumber");
        }

        DateTime? measuredAt = null;
        if (entry["measuredAt"] is { } moment)
        {
            // Without an offset the time is UTC, on every server (H1 round two).
            if (Text(moment) is not { } stamp || !BatteryPassWeb.Services.MeasuredAtRule.TryReadSent(stamp, out var parsed))
            {
                return Broken(number, namedAs, "measuredAt isn't a time, such as 2026-10-27T10:02:59Z");
            }

            measuredAt = parsed;
        }

        // Decision 135: a repair is no status change, so the file's reason is refused, "repair" with its own plain words.
        if (entry["reason"] is { } reason)
        {
            return Broken(number, namedAs, string.Equals(Text(reason), "repair", StringComparison.OrdinalIgnoreCase) ? RepairIsNoStatus : NoReason);
        }

        if (entry["values"] is not JsonObject values || values.Count == 0)
        {
            return Broken(number, namedAs, "the entry has no values (\"values\": {...})");
        }

        var given = values.ToDictionary(pair => pair.Key, pair => pair.Value?.DeepClone(), StringComparer.Ordinal);
        UploadStatus? status = null;
        var named = given.Remove(StatusProperty, out var statusValue) ? StatusText(statusValue) : null;
        if (statusValue is not null)
        {
            StatusEvent? what = named switch
            {
                "waste" => StatusEvent.Waste,
                "re-used" => StatusEvent.PlacedOnMarketAgain,
                "remanufactured" => StatusEvent.Remanufactured,
                "repurposed" => StatusEvent.Repurposed,
                _ => null,
            };
            if (what is null)
            {
                return Broken(number, namedAs, $"batteryStatus \"{named}\" can't be set by upload; it takes waste, re-used, remanufactured or repurposed");
            }

            status = new UploadStatus(what.Value);
        }

        return new UploadEntry(number, namedAs, measuredAt, given, Status: status);
    }

    private const string StatusProperty = "batteryStatus";

    /// <summary>The battery status as a bare word or in the schema's own form.</summary>
    private static string? StatusText(JsonNode? value) => Text(value) ?? Text(value?["batteryStatusValues"]);

    private static UploadEntry Broken(int number, string namedAs, string problem) =>
        new(number, namedAs, null, new Dictionary<string, JsonNode?>(), problem);

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>().Trim() is { Length: > 0 } text ? text : null;
}
