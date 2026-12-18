// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>One battery in the EU's registration file: its UPI and, when the passport has them, its model and batch identifier.</summary>
public sealed record RegistrationItem(string UniqueProductIdentifier, string? ModelIdentifier, string? BatchIdentifier);

/// <summary>
/// The batteries the team can register now and how many it can't: those whose battery ID isn't an https address, which
/// the EU's registry refuses (and one such item refuses the whole file).
/// </summary>
public sealed record RegistrationBatch(IReadOnlyList<RegistrationItem> Items, int Skipped);

/// <summary>
/// The EU's registration file (package R4, decision 94): the JSON body of the registry's <c>BatteriesSubmissionRequest</c>
/// (<c>openapi-dpp-registry-public.yml</c>, schemas DPPRegistrationSubmissionRequest, BatteriesSubmissionRequest and
/// SubmissionItem), which the team uploads on the EU's website. The portal's own template file isn't in the EU folder,
/// so this class is the one place that knows the shape: adjust it here when the real template from the EU's test site
/// differs. Nothing is sent to the EU by the app.
/// </summary>
public static class EuRegistrationFile
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>The registry's product group for batteries (<c>productGroup</c>).</summary>
    public const string ProductGroup = "BATTERIES";

    /// <summary>
    /// The registry's sub-group for industrial batteries (<c>productSubGroup</c>, mandatory for batteries). The registry
    /// gives its codes through <c>GET /api/v1/dpp/product-groups</c>, which isn't in the EU folder; "IND" is the code
    /// the EU's battery category list and sub-group release use for "Industrial battery >2 kWh". Confirm it on the EU's
    /// test site.
    /// </summary>
    public const string ProductSubGroup = "IND";

    /// <summary>The level of registration: one passport per battery.</summary>
    public const string Granularity = "item";

    /// <summary>The batteries the app puts in one file; the EU takes at most <see cref="MostPerFile"/>.</summary>
    public const int ItemsPerFile = 50;

    /// <summary>The most the EU takes in one file ("The file exceeds the maximum of 100 registration requests").</summary>
    public const int MostPerFile = 100;

    /// <summary>The longest UPI the EU takes (characters).</summary>
    public const int LongestUpi = 2000;

    /// <summary>Said when no battery can go in a file.</summary>
    public const string NothingToRegister = "No battery is waiting to be registered with an ID the EU accepts.";

    /// <summary>Why a published battery can't go in the file.</summary>
    public const string NotAnHttpsAddress = "its battery ID isn't a web address starting with https://";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The file's text for these batteries: the request body, indented, UTF-8 without a byte order mark when written.</summary>
    public static string Json(IEnumerable<RegistrationItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = new JsonArray();
        foreach (var item in items)
        {
            var entry = new JsonObject
            {
                ["uniqueProductIdentifier"] = item.UniqueProductIdentifier,
                ["granularity"] = Granularity,
            };
            if (item.BatchIdentifier is { Length: > 0 } batch)
            {
                entry["batchIdentifier"] = batch;
            }

            if (item.ModelIdentifier is { Length: > 0 } model)
            {
                entry["modelIdentifier"] = model;
            }

            list.Add(entry);
        }

        return new JsonObject
        {
            ["productGroup"] = ProductGroup,
            ["productSubGroup"] = ProductSubGroup,
            ["submissionItems"] = list,
        }.ToJsonString(Options);
    }

    /// <summary>The batteries cut into files of <see cref="ItemsPerFile"/>, in the order given.</summary>
    public static IReadOnlyList<IReadOnlyList<RegistrationItem>> Split(IReadOnlyList<RegistrationItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Chunk(ItemsPerFile).Select(chunk => (IReadOnlyList<RegistrationItem>)chunk).ToArray();
    }

    /// <summary>
    /// A file's name: letters, digits, dot, underscore and hyphen only (the EU refuses others). One file has the day;
    /// a part of several says which it is: <c>eu-registration-2026-12-07-part-1-of-2.json</c>.
    /// </summary>
    public static string FileName(DateOnly day, int part = 1, int parts = 1) =>
        parts <= 1
            ? $"eu-registration-{Stamp(day)}.json"
            : $"eu-registration-{Stamp(day)}-part-{part}-of-{parts}.json";

    /// <summary>The zip that holds several files, as <see cref="FileName"/> names them.</summary>
    public static string ZipName(DateOnly day) => $"eu-registration-{Stamp(day)}.zip";

    /// <summary>The zip: one file per <see cref="ItemsPerFile"/> batteries, in order, named by their part.</summary>
    public static byte[] Zip(IReadOnlyList<RegistrationItem> items, DateOnly day)
    {
        var files = Split(items);
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var index = 0; index < files.Count; index++)
            {
                var entry = zip.CreateEntry(FileName(day, index + 1, files.Count), CompressionLevel.Optimal);
                using var stream = entry.Open();
                stream.Write(new UTF8Encoding(false).GetBytes(Json(files[index])));
            }
        }

        return memory.ToArray();
    }

    /// <summary>
    /// A published battery's item, read from its published static core: its UPI (#6) exactly as the passport serves it,
    /// and the model identifier (#10) and batch label as published, each left out when there is none. Null when the UPI
    /// isn't an https address of at most <see cref="LongestUpi"/> characters, which the EU refuses.
    /// </summary>
    public static RegistrationItem? ItemOf(JsonNode staticCore)
    {
        ArgumentNullException.ThrowIfNull(staticCore);
        var upi = Published(staticCore, 6);
        return IsRegistrable(upi) ? new RegistrationItem(upi!, Published(staticCore, 10), Published(staticCore, BatchLabelNumber)) : null;
    }

    /// <summary>True for an https address the EU's registry takes as a UPI.</summary>
    public static bool IsRegistrable(string? upi) =>
        upi is { Length: >= 8 and <= LongestUpi }
        && upi.All(letter => letter > ' ' && letter != '\u007f')
        && Uri.TryCreate(upi, UriKind.Absolute, out var address)
        && address.Scheme == Uri.UriSchemeHttps
        && address.Host.Length > 0;

    /// <summary>The catalogue's number of the batch label (1008, the EU's batch number).</summary>
    private const int BatchLabelNumber = 1008;

    private static string? Published(JsonNode core, int number)
    {
        JsonNode? node = core;
        foreach (var part in AttributeCatalog.ByNumber(number).Path.Split('.'))
        {
            node = node is JsonObject json ? json[part] : null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
    }

    private static string Stamp(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
