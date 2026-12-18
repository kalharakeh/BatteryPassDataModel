// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Store;

namespace BatteryPassWeb.Dpp.Pages;

/// <summary>
/// The cards the team's battery page and the cluster admin's share (step 4a): live values, modules, accident reports
/// and versions, drawn by one partial view each. Forms post to <see cref="Href"/> plus "/live" or "/accidents"; the
/// team's page also edits the modules.
/// </summary>
/// <param name="ForTeam">The team's page: it edits the module list and links the model's module description.</param>
/// <param name="ModuleDescriptionHref">Where the team types the model's module description; null on the cluster admin's page.</param>
/// <param name="FrozenAs">The DPP status (#2) of a passport that is no longer active (inactive, invalid or marked for
/// deletion); null while it is active or a draft.</param>
/// <param name="NewPassportHref">An inactive passport's new passport, where the battery's reports go now (redesign R5); null otherwise.</param>
/// <param name="Locked">Why the reader changes nothing on an active passport (finding R20: no written authorisation); null otherwise.</param>
public sealed record BatteryCards(
    BatteryPack Pack,
    string Href,
    RecordEditorView Live,
    IReadOnlyList<DppDocument> AccidentReports,
    IReadOnlyList<VersionRow> Versions,
    IReadOnlyList<string> Languages,
    bool ForTeam,
    string? ModuleDescriptionHref = null,
    bool HasModuleDescription = false,
    string? FrozenAs = null,
    string? NewPassportHref = null,
    string? Locked = null)
{
    // (Battery Pass; K. Al-Harakeh)
    /// <summary>
    /// A temperature typed in #87 before the owner's decision of 7 Dec 2026, which the team may remove from its page
    /// while the passport can change (T87 review, 3); null otherwise, and always on the cluster admin's page.
    /// </summary>
    public Values.AttributeValue? OldTemperature =>
        ForTeam && FrozenNote is null
        && Pack.Values.GetValueOrDefault(Catalog.AttributeCatalog.TemperatureInformation) is { } stored
        && Assembly.TemperatureInformation.IsOldReading(stored.Value)
            ? stored
            : null;

    /// <summary>Whether nothing on the passport changes any more (step 4c).</summary>
    public bool Frozen => FrozenAs is not null;

    /// <summary>An earlier passport, replaced by a newer one: kept as it was, its modules too (redesign R7).</summary>
    public bool Replaced => FrozenAs == DppStatuses.Inactive;

    /// <summary>Why nothing on the passport changes, in words that fit its status (redesign R1); null while it can change.</summary>
    public string? FrozenNote => FrozenAs switch
    {
        null => Locked,
        DppStatuses.Invalid => $"The passport is invalid: nothing on it changes until {Team} undoes it.",
        DppStatuses.MarkedForDeletion => $"The passport is marked for deletion: nothing on it changes until {Team} undoes it.",
        _ => "The passport is no longer active: nothing on it changes any more. The battery's data continue on its new passport.",
    };

    /// <summary>Who the team is, in the reader's words.</summary>
    public string Team => ForTeam ? "your team" : "the team";

    /// <summary>A file size in plain words.</summary>
    public static string Size(long bytes) => bytes < 1024
        ? $"{bytes} bytes"
        : bytes < 1048576
            ? $"{(bytes / 1024.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} KB"
            : $"{(bytes / 1048576.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} MB";

    /// <summary>
    /// " by …" after where a value came from: the person's e-mail, or nothing for an API token, whose ID
    /// ("api-token:…") is the app's own key; "from the battery system" already says who sent it (step 5's review).
    /// </summary>
    public static string By(string? who) =>
        string.IsNullOrEmpty(who) || who.StartsWith("api-token:", StringComparison.Ordinal) ? string.Empty : $" by {who}";

    /// <summary>Where a stored value came from, in plain words.</summary>
    public static string Source(string? source) => source switch
    {
        "form" => "typed on a battery page",
        "upload" => "from an upload",
        "feed" => "from the battery system",
        "system" => "set by the app",
        "seed" => "test data",
        _ => source ?? "not recorded",
    };
}
