// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.RegularExpressions;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>One line of a pasted export: its number in the paste, its UPI and registry ID, or why it can't be read.</summary>
public sealed record PastedLine(int Number, string? Upi, string? RegistryId, string? Problem);

/// <summary>What became of one pasted line.</summary>
public enum RegistryPasteOutcome
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>The battery got the registry ID.</summary>
    Set,

    /// <summary>The battery already had this very ID: nothing to do.</summary>
    Unchanged,

    /// <summary>Nothing changed for this line, and the reason says why.</summary>
    NotChanged,
}

public sealed record RegistryPasteLine(int Number, string Upi, string? RegistryId, RegistryPasteOutcome Outcome, string Message);

/// <summary>The paste's result: a problem that stopped all of it, or what became of each line.</summary>
public sealed record RegistryPasteResult(string? Problem, IReadOnlyList<RegistryPasteLine> Lines)
{
    // Designed and written by Kassem Al-Harakeh.
    public int Set => Lines.Count(line => line.Outcome == RegistryPasteOutcome.Set);

    public int Unchanged => Lines.Count(line => line.Outcome == RegistryPasteOutcome.Unchanged);

    public int NotChanged => Lines.Count(line => line.Outcome == RegistryPasteOutcome.NotChanged);
}

/// <summary>The "Paste the Registry IDs" page (R4c): the form's text, its day and, after a paste, its result.</summary>
public sealed record RegistryIdsPage(string Today, string Pasted, RegistryPasteResult? Result);

/// <summary>
/// The registry ID of a battery (R4c, G42): the URI the EU's registry returns per battery in its dashboard
/// (<c>uniqueRegistryIdentifier</c>, only when the whole submission succeeds), and the reading of a pasted export of
/// them: lines of UPI and URI, separated by a tab, a semicolon or a comma, an optional header line first.
/// </summary>
public static partial class RegistryIdPaste
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    /// <summary>The longest registry ID (characters).</summary>
    public const int LongestId = 200;

    /// <summary>The most lines one paste may hold (the EU takes 100 batteries a file).</summary>
    public const int MostLines = 1000;

    public const string TypeAnId = "Type the Registry ID the Registry gave: an https://, http:// or urn: address, up to 200 characters.";

    public const string NothingPasted = "Paste the lines of the dashboard's export first: a UPI and a Registry ID on each line.";

    public const string TooManyLines = "Paste at most 1000 lines at a time. Nothing was changed.";

    public const string NeedsTwoParts = "Needs a UPI and a Registry ID on one line, separated by a tab, a semicolon or a comma.";

    public const string NotAUri = "The Registry ID isn't an https://, http:// or urn: address with no spaces, up to 200 characters.";

    public const string MoreThanTwoParts = "Has more than two parts, so it was not cut. If the Registry ID contains a comma, paste the lines separated by a tab.";

    public const string RecordedAMomentAgo = "Already recorded a moment ago, so it was not overwritten. Nothing changed.";

    public const string DemoBattery = "A demo battery is never registered.";

    public const string NoActivePassport = "Only a battery with a published, active passport is registered.";

    public const string IdOnAnotherBattery = "This Registry ID is already recorded for another battery. Nothing changed.";

    /// <summary>
    /// True for a registry ID the app takes: a URI whose scheme is https, http or urn (in any capitals), no space or
    /// control character, up to <see cref="LongestId"/> characters. Text without a scheme, such as "EU-REG-1" or a path, and
    /// any other scheme (javascript:, data:, file:, …) isn't one.
    /// </summary>
    public static bool IsRegistryId(string? text) =>
        text is { Length: > 0 and <= LongestId }
        && Scheme().IsMatch(text)
        && Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http" or "urn";

    /// <summary>
    /// The lines of a pasted export, numbered as pasted: blank lines are skipped; a first line with no web address in it
    /// is a header and is skipped (a first line that starts with a web address or a battery ID this app knows is a
    /// battery's); for each other line the first two parts (split by a tab, else a semicolon, else a comma; quotes and
    /// spaces around a part dropped; a trailing empty part ignored) are the UPI and the registry ID. A tab or semicolon
    /// line may have more parts, which are ignored; a comma line with more than two isn't cut but listed as not used,
    /// since the ID may hold a comma.
    /// </summary>
    public static IReadOnlyList<PastedLine> Parse(string? text)
    {
        var lines = new List<PastedLine>();
        var first = true;
        var number = 0;
        foreach (var raw in (text ?? string.Empty).TrimStart('\uFEFF').Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            number++;
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var separator = line.Contains('\t', StringComparison.Ordinal) ? '\t' : line.Contains(';', StringComparison.Ordinal) ? ';' : ',';
            var cells = line.Split(separator).Select(part => part.Trim().Trim('"').Trim()).ToList();
            while (cells.Count > 0 && cells[^1].Length == 0)
            {
                cells.RemoveAt(cells.Count - 1);
            }

            var parts = cells.ToArray();

            // A first line is the header (column names) unless its first cell is a web address or a battery ID this app
            // knows: "UN778474481-VPC8C05-00001,EU-REG-1" is a battery's line, listed as not used if its ID is bad.
            var header = first && !(parts.Length > 0 && (parts[0].Contains("://", StringComparison.Ordinal) || Identifiers.IdentifierForms.IsAppId(parts[0])));
            first = false;
            if (header)
            {
                continue;
            }

            if (separator == ',' && parts.Length > 2)
            {
                lines.Add(new PastedLine(number, parts[0], null, MoreThanTwoParts));
            }
            else if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0)
            {
                lines.Add(new PastedLine(number, parts.Length > 0 && parts[0].Length > 0 ? parts[0] : null, null, NeedsTwoParts));
            }
            else if (!IsRegistryId(parts[1]))
            {
                lines.Add(new PastedLine(number, parts[0], parts[1], NotAUri));
            }
            else
            {
                lines.Add(new PastedLine(number, parts[0], parts[1], null));
            }
        }

        return lines;
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]+:[^\s\p{C}]+$")]
    private static partial Regex Scheme();
}
