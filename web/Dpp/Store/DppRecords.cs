// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Values;
using MongoDB.Bson.Serialization.Attributes;

namespace BatteryPassWeb.Dpp.Store;

// The records of design section 4.1 that a passport is built from. Values are keyed by v2.0.1 property name
// and kept in the schema's own form. Passport versions and documents come in plan 2b and 2c.

/// <summary>A battery's serial number, battery ID and marks, read alone (<c>DppStore.ListSerialsOfBatchesAsync</c>).</summary>
public sealed record PackSerial(string? SerialNumber, string? BatteryId, bool IsDemo, string? SuccessorOf);

/// <summary>A stored record; <see cref="Id"/> is its MongoDB _id.</summary>
public interface IDppRecord
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    string Id { get; }
}

/// <summary>Groups battery models. Holds no passport data.</summary>
public sealed class BatteryFamily : IDppRecord
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string Name { get; set; }

    /// <summary>The family's picture (decision 20): a file in the dpp_files bucket, shown on the public summary. Not passport data.</summary>
    public string? PictureFileId { get; set; }

    public string? PictureContentType { get; set; }
}

/// <summary>The 32 model attributes, plus the starting values of the 5 re-stated ones (#59, #69, #74, #79, #81).</summary>
public sealed class BatteryModel : IDppRecord
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string FamilyId { get; init; }

    public required string Name { get; set; }

    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);

    /// <summary>What the model's modules are, in a few words (decision 31). App data, not passport data; null when not typed.</summary>
    public string? ModuleDescription { get; set; }

    /// <summary>The model's own picture, shown instead of its family's (redesign R2); null to show the family's. Not passport data.</summary>
    public string? PictureFileId { get; set; }

    public string? PictureContentType { get; set; }

    /// <summary>
    /// The demo's example documents it was copied with (decision 70); a document attribute that still links one is an
    /// example file. Uploading a real file links a new document. Empty for anything not copied from the demo.
    /// </summary>
    public List<string> ExampleDocumentIds { get; set; } = [];

    /// <summary>Does this battery come with a commercial warranty? (R01, decides #19.) Null: not answered yet. App data, not passport data.</summary>
    public bool? HasCommercialWarranty { get; set; }

    /// <summary>Is this battery made for cycling use? (R01, decides #71, #72, #74, #82 to #85.) Null: not answered yet. App data.</summary>
    public bool? MadeForCyclingUse { get; set; }

    /// <summary>Is its cadmium or lead above the limit for the symbols? (R01, decides #24.) Null: not answered yet. App data.</summary>
    public bool? CadmiumOrLeadAboveLimit { get; set; }

    /// <summary>
    /// The form its batteries' serial numbers have (decision 81): letters, digits and dashes as they must appear and # for
    /// a digit, such as "VPC8C05s-#####" (<see cref="Identifiers.SerialFormats"/>). Null: any serial number, as every model
    /// before decision 81. App data, not passport data, not published.
    /// </summary>
    public string? SerialFormat { get; set; }
}

/// <summary>
/// One software version of a model (the owner's decision of 7 Dec 2026, package SV1): the battery system's main software,
/// ACO, such as "01.32.07", which the battery system's export calls <c>mappingVersion</c>. It holds the model's whole
/// Performance and durability block (#57, #59, #64 to #67, #69 to #72, #74, #78, #79, #81, #82, #84, #85, #88, #89 and
/// E10); each battery points to one version of its model. A version is a copy, not a link: once saved it keeps its own
/// values, and a later change of another version never changes it.
/// </summary>
public sealed class SoftwareVersion : IDppRecord
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string ModelId { get; init; }

    /// <summary>The version's number as the battery system shows it, such as "01.32.07"; unique within its model.</summary>
    public required string Number { get; init; }

    /// <summary>The Performance and durability values, keyed by v2.0.1 property name, as on the other records.</summary>
    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The version whose values it was copied from when it was made; null for a first version or a moved model's.</summary>
    public string? CreatedFrom { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime CreatedAtUtc { get; init; }

    /// <summary>Who made it: a person's e-mail, or the app's one-off step.</summary>
    public string? CreatedBy { get; init; }
}

/// <summary>
/// One line of a battery's software history (package SV1): its software version was set or changed, or an export showed
/// another version without changing it. App data, not passport data; entries are never changed or removed.
/// </summary>
public sealed class SoftwareChange
{
    // Author: Kassem Al-Harakeh.
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime AtUtc { get; init; }

    /// <summary>The version number before; null when the battery had none.</summary>
    public string? From { get; init; }

    /// <summary>The version number after, or the number an export showed when nothing changed.</summary>
    public string? To { get; init; }

    /// <summary>True when the battery's version changed; false for a line that only records what an export showed.</summary>
    public bool Changed { get; init; }

    /// <summary>The person's e-mail, the token's name, or the app.</summary>
    public required string Who { get; init; }

    /// <summary>The sender's kind (<c>SenderKind</c>), or "system" for the app's own steps.</summary>
    public required string WhoAs { get; init; }

    /// <summary>What the line says, in words: "Set when the battery was created", "export showed 01.33.00".</summary>
    public required string Note { get; init; }
}

/// <summary>Manufacturer identifier and information, and the manufacturing place (#12, #15, #16).</summary>
public sealed class ManufacturingSite : IDppRecord
{
    // (Battery Pass; K. Al-Harakeh)
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string Name { get; set; }

    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>One model × calendar year × manufacturing site (decision 3), holding the 16 batch attributes.</summary>
public sealed class ProductionBatch : IDppRecord
{
    // (Battery Pass; K. Al-Harakeh)
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string ModelId { get; init; }

    public required string SiteId { get; init; }

    public required int Year { get; init; }

    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The demo's example documents it was copied with (decision 70), as on <see cref="BatteryModel"/>.</summary>
    public List<string> ExampleDocumentIds { get; set; } = [];
}

/// <summary>An economic operator's identifier and information (#7, #14), entered once and linked from packs.</summary>
public sealed class EconomicOperator : IDppRecord
{
    // Battery Pass · Kassem Al-Harakeh
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string Name { get; set; }

    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>One battery pack, the subject of one passport (decision 16).</summary>
public sealed class BatteryPack : IDppRecord
{
    // Original work of Kassem Al-Harakeh.
    [BsonId]
    public required string Id { get; init; }

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }

    public required string BatchId { get; init; }

    public required string OperatorId { get; set; }

    /// <summary>
    /// Its battery ID's item part with only its letters and digits, in capitals (<see cref="Identifiers.IdentifierForms.ItemKey"/>,
    /// "UN778474481VBC1R1"): two batteries never share one (S1 round two), and a unique index makes the database refuse
    /// the second even when two requests arrive together. Written with the ID, wherever it is set; a pack from before
    /// gets it when the app starts (<see cref="DppStore.EnsureIndexesAsync"/>). Not passport data.
    /// </summary>
    [BsonIgnoreIfNull]
    public string? ItemKey { get; set; }

    /// <summary>The cluster the pack belongs to (the purchaser); null until assigned.</summary>
    public string? ClusterId { get; set; }

    /// <summary>Pack attributes, the live values and the pack's own re-stated values.</summary>
    public Dictionary<string, AttributeValue> Values { get; init; } = new(StringComparer.Ordinal);

    /// <summary>The pack's modules, by position (decision 31). App data, not passport data; empty until listed.</summary>
    public List<BatteryModule> Modules { get; set; } = [];

    /// <summary>
    /// The pack's old repair history (design 7.9, decisions 19 and 34). Storage only: kept so that old documents with a
    /// "Repairs" array still load; not read since decision 135 (a repair isn't a status change, and the regulation asks
    /// for no repair record). Nothing adds to it any more; a removed pack is emptied with it.
    /// </summary>
    public List<RepairEntry> Repairs { get; set; } = [];

    /// <summary>
    /// The software version of its model it runs (package SV1): its Performance and durability values come from it, apart
    /// from those the battery re-states. Null for a battery from before the versions until the one-off step gives it one;
    /// a battery without one can't be published.
    /// </summary>
    [BsonIgnoreIfNull]
    public string? SoftwareVersionId { get; set; }

    /// <summary>The battery's software history (package SV1), oldest first. App data, not passport data; never changed.</summary>
    public List<SoftwareChange> SoftwareHistory { get; set; } = [];

    /// <summary>The latest remaining capacity its battery system exported (step 5b); null when none was.</summary>
    public RemainingCapacityReading? RemainingCapacity { get; set; }

    /// <summary>
    /// Placed on the market again (design 7.5, step 4c-1): what the status was, and the battery's new passport, Scania's
    /// (a new pack) or another operator's. Null while the battery isn't waiting for a new passport. App data.
    /// </summary>
    public Succession? Succession { get; set; }

    /// <summary>The pack whose passport this one replaces (design 7.5); null for a battery placed on the market new.</summary>
    public string? SuccessorOf { get; set; }

    /// <summary>
    /// Finding D17 (decision 138, point 4): the other packs whose passports this new passport replaces, when a battery is
    /// remanufactured from more than one ("the battery passport or passports of the original battery or batteries").
    /// <see cref="SuccessorOf"/> stays the first; null, and never written, when there is none, so every record from before
    /// and every pack with one earlier passport or none is stored as it was. App data: no passport JSON reads it.
    /// </summary>
    [BsonIgnoreIfNull]
    public List<string>? EarlierPacks { get; set; }

    /// <summary>Why the passport is invalid or marked for deletion, by whom and when (step 4c-2); null otherwise.</summary>
    public PassportMark? Mark { get; set; }

    /// <summary>
    /// When a saved change was first held back from this battery's published passport (round three, 1); null when its
    /// passport shows its saved data. A marker for the team's list and for live saves; the battery's page checks the
    /// truth and puts it right. Old records have none.
    /// </summary>
    public DateTime? ChangesWaitingSinceUtc { get; set; }

    /// <summary>
    /// A new value at every set of the marker (round four, 1 and 2): a publish attempt clears the marker only while it
    /// still holds the token the attempt saw when it started, so a change marked meanwhile stays marked.
    /// </summary>
    public string? ChangesWaitingToken { get; set; }

    /// <summary>
    /// The battery's registration in the EU's DPP Registry, as the team recorded it (finding R02); null until then. App
    /// data, not passport data: never published, never shown outside the team. Old records have none.
    /// </summary>
    public RegistryRecord? Registry { get; set; }
}

/// <summary>
/// The marker a removed passport leaves (finding R08): the IDs it answered to (the pack, the battery ID in both forms,
/// every version's passport ID), so that none is used again and each answers 410. No passport data.
/// </summary>
public sealed class RemovedPassport : IDppRecord
{
    // (Battery Pass; K. Al-Harakeh)
    /// <summary>The removed pack's ID.</summary>
    public required string Id { get; init; }

    /// <summary>The battery ID (#6) as it was stored.</summary>
    public required string BatteryId { get; init; }

    public required List<string> Ids { get; init; }

    public required DateTime RemovedAtUtc { get; init; }

    public required string RemovedBy { get; init; }

    /// <summary>A demo battery's marker: clearing the demo data removes it, so the demo's IDs are made again.</summary>
    public bool IsDemo { get; init; }

    /// <summary>The pack whose removal took this one: itself, or the newest passport of the same battery (decision 73).</summary>
    public string? Newest { get; init; }

    /// <summary>
    /// Round three: what the removal will do, written down before anything is deleted, the same in every marker of the
    /// chain, so that any one of them finishes the whole removal. The chain's members with their IDs.
    /// </summary>
    public List<RemovalMember> Members { get; init; } = [];

    /// <summary>Every ID and the serial number the battery answered to, to find what names it (refused upload lines, audit rows).</summary>
    public List<string> Names { get; init; } = [];

    /// <summary>The documents it takes, withdrawn accident reports included (their audit rows are found by these IDs).</summary>
    public List<string> DocumentIds { get; init; } = [];

    /// <summary>The upload records whose lines it takes; only those it empties are deleted.</summary>
    public List<string> UploadIds { get; init; } = [];

    /// <summary>Other records only the audit log still names: drafts a cancelled successor left.</summary>
    public List<string> OtherEntityIds { get; init; } = [];

    /// <summary>The one audit entry the removal owes (decision 72); null on a marker from before round three.</summary>
    public RemovalAudit? Audit { get; init; }

    /// <summary>Whether the one audit entry is written; a finish writes it while it isn't.</summary>
    public bool AuditWritten { get; init; }
}

/// <summary>One passport of a removed battery's chain: its pack, its battery ID and every ID it answered to.</summary>
public sealed class RemovalMember
{
    // Original work of Kassem Al-Harakeh.
    public required string PackId { get; init; }

    public required string BatteryId { get; init; }

    public List<string> Ids { get; init; } = [];

    public bool IsDemo { get; init; }
}

/// <summary>The one audit entry a removal writes: who, its message, the battery ID, the earlier IDs and the counts.</summary>
public sealed class RemovalAudit
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    public required string Who { get; init; }

    public required string Message { get; init; }

    public required string BatteryId { get; init; }

    public List<string> EarlierBatteryIds { get; init; } = [];

    public int Versions { get; init; }

    public int Documents { get; init; }

    public int UploadLines { get; init; }
}

/// <summary>A battery's registration in the EU's DPP Registry (finding R02): when, its ID there, who recorded it and when.</summary>
public sealed class RegistryRecord
{
    // (Battery Pass; K. Al-Harakeh)
    /// <summary>The day it was registered, yyyy-MM-dd.</summary>
    public required string RegisteredOn { get; init; }

    /// <summary>The Registry's own ID for the registration, as typed.</summary>
    public required string RegistrationId { get; init; }

    public required string RecordedBy { get; init; }

    public required DateTime RecordedAtUtc { get; init; }
}

/// <summary>An invalid or marked-for-deletion passport's mark (design 7.6 and 7.7): its reason is seen by the team and market surveillance only.</summary>
public sealed class PassportMark
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    /// <summary>invalid or marked-for-deletion.</summary>
    public required string Status { get; init; }

    public string? Reason { get; init; }

    public required string By { get; init; }

    /// <summary>The sender's kind: Team or MarketSurveillance.</summary>
    public required string ByRole { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime AtUtc { get; init; }
}

/// <summary>A battery placed on the market again, and its new passport (design 7.5).</summary>
public sealed class Succession
{
    // Designed and written by Kassem Al-Harakeh.
    /// <summary>The status before (to put back if the team cancels, decision 34).</summary>
    public required string StatusBefore { get; init; }

    /// <summary>The status it was placed on the market again with: re-used, remanufactured or repurposed.</summary>
    public required string Status { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime StartedAtUtc { get; init; }

    /// <summary>Scania's new pack, once the team made it.</summary>
    public string? SuccessorPackId { get; set; }

    /// <summary>Another operator's identifier (#7), as typed.</summary>
    public string? OtherOperatorId { get; set; }

    /// <summary>Another operator's name and contact (#14), as typed.</summary>
    public string? OtherOperatorInfo { get; set; }

    /// <summary>Another operator's new passport: its ID or web address.</summary>
    public string? OtherPassport { get; set; }

    /// <summary>When the new passport was published or linked, which made this one inactive.</summary>
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? LinkedAtUtc { get; set; }
}

/// <summary>The states of a hand-over (design 7.8).</summary>
public static class HandOverStates
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    public const string Waiting = "waiting";
    public const string Accepted = "accepted";
    public const string Declined = "declined";
    public const string Cancelled = "cancelled";
}

/// <summary>
/// A battery's hand-over from one cluster to another (design 4.1 and 7.8, step 4d): asked by the sending cluster's admin,
/// answered by the receiving cluster's, or cancelled. App data, not passport data.
/// </summary>
public sealed class HandOver : IDppRecord
{
    // K. Al-Harakeh / Battery Pass
    [BsonId]
    public required string Id { get; init; }

    public required string PackId { get; init; }

    public required string FromClusterId { get; init; }

    public required string ToClusterId { get; init; }

    /// <summary>One of <see cref="HandOverStates"/>.</summary>
    public required string State { get; set; }

    public required string AskedBy { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime AskedAtUtc { get; init; }

    /// <summary>Who accepted, declined or cancelled it.</summary>
    public string? AnsweredBy { get; set; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? AnsweredAtUtc { get; set; }
}

/// <summary>
/// One upload (design 6.2 step 8 and 8.1, step 5a): a file of many batteries sent on the upload page or to the API's
/// upload endpoint, with what happened to each battery and each value. App data, not passport data. Previews aren't
/// logged: they change nothing.
/// </summary>
public sealed class UploadRecord : IDppRecord
{
    /* Battery Pass - Kassem Al-Harakeh */
    [BsonId]
    public required string Id { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime AtUtc { get; init; }

    /// <summary>The person's e-mail or the token's name.</summary>
    public required string Who { get; init; }

    /// <summary>The sender's kind (<c>SenderKind</c>): Team, ClusterAdmin or BatterySystemFeed.</summary>
    public required string SentAs { get; init; }

    /// <summary>The clusters a cluster admin or a battery system's token sent for; empty for the team.</summary>
    public List<string> ClusterIds { get; init; } = [];

    /// <summary>"page" or "api".</summary>
    public required string Channel { get; init; }

    public string? FileName { get; init; }

    /// <summary>The file's format, e.g. "dpp-v3-upload/1".</summary>
    public required string Format { get; init; }

    public List<UploadedBattery> Batteries { get; init; } = [];

    /// <summary>Made by the demo data seed (decision 32); clearing the demo data removes it.</summary>
    public bool IsDemo { get; set; }
}

/// <summary>
/// A file checked on a battery's page and kept for an hour (step 5c), so "Save" doesn't need it again. Only the person
/// who checked it saves it, for that battery; the database drops it when it expires.
/// </summary>
public sealed class UploadCheck : IDppRecord
{
    // Designed and written by Kassem Al-Harakeh.
    [BsonId]
    public required string Id { get; init; }

    public required string PackId { get; init; }

    public required string Who { get; init; }

    /// <summary>The sender's kind (<c>SenderKind</c>) when the file was checked.</summary>
    public required string SentAs { get; init; }

    public required string FileName { get; init; }

    /// <summary>The file's JSON text.</summary>
    public required string Json { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime ExpiresAtUtc { get; init; }
}

/// <summary>What happened to one battery of an upload: found or not, refused or not, and each value's outcome.</summary>
public sealed class UploadedBattery
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    /// <summary>The battery's place in the file, from 1.</summary>
    public int Entry { get; init; }

    /// <summary>The battery ID or serial number the file names it by.</summary>
    public required string NamedAs { get; init; }

    /// <summary>The battery found; null when none was.</summary>
    public string? PackId { get; init; }

    /// <summary>The battery's cluster when the upload ran (step 5c).</summary>
    public string? ClusterId { get; init; }

    /// <summary>"saved", "nothing saved" or "refused".</summary>
    public required string Outcome { get; init; }

    /// <summary>Why the battery was refused as a whole; null when it wasn't.</summary>
    public string? Problem { get; init; }

    public List<UploadedValue> Values { get; init; } = [];

    /// <summary>What happened to the battery's module list, when the file had one (step 5b).</summary>
    public string? Modules { get; init; }

    /// <summary>What the file's adapter wanted the sender to know, e.g. a value it couldn't read (step 5b).</summary>
    public List<string> Notes { get; init; } = [];

    /// <summary>The status change the upload made, in words (step 5d; an old upload's repair too); null when it made none.</summary>
    public string? Status { get; init; }
}

/// <summary>One value of an upload: its key, its outcome ("Saved", "KeptEmpty", "Ignored", "Rejected") and why.</summary>
public sealed class UploadedValue
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    public required string Key { get; init; }

    /// <summary>The value as the file sent it (JSON text), shown in the battery's upload history (step 5c).</summary>
    public string? Value { get; init; }

    /// <summary>A re-stated value the file left out, taken from the battery's current one (step 5d, Q8).</summary>
    public bool Kept { get; init; }

    public required string Outcome { get; init; }

    public string? Message { get; init; }
}

/// <summary>
/// The battery's latest measured remaining capacity from its battery system's export (decision 35, step 5b). App data,
/// not passport data: the status window offers it to suggest the capacity fade (#59, J-11).
/// </summary>
public sealed class RemainingCapacityReading
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public decimal Ah { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime MeasuredAtUtc { get; init; }
}

/// <summary>
/// One repair of a pack (design 7.9): when, what was repaired, and who recorded it when. Storage only: kept so that old
/// documents load; not read since decision 135.
/// </summary>
public sealed class RepairEntry
{
    // Original work of Kassem Al-Harakeh.
    /// <summary>The day of the repair, as yyyy-MM-dd.</summary>
    public required string Date { get; init; }

    public required string Description { get; init; }

    public required string RecordedBy { get; init; }

    /// <summary>The team or the battery's cluster (a <c>SenderKind</c>): the detail page says which, not who.</summary>
    public string RecordedAs { get; init; } = "Team";

    /// <summary>A note that corrects the history (decision 34): entries are never changed, so a mistake gets one of these.</summary>
    public bool IsCorrection { get; init; }

    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public required DateTime RecordedAtUtc { get; init; }
}

/// <summary>One module of a pack, as the battery system's export lists it: its position and its IDs (decision 31).</summary>
public sealed class BatteryModule
{
    // Designed and written by Kassem Al-Harakeh.
    public int Position { get; init; }

    public string? SerialNumber { get; init; }

    public string? ConnectivityId { get; init; }
}
