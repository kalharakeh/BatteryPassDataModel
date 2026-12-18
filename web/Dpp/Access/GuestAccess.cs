// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Globalization;

namespace BatteryPassWeb.Dpp.Access;

/// <summary>
/// What a guest's open grants reach (R13, decision 77): the named batteries, each with its customer, and the batches and
/// models of those batteries (for their documents). Read from the grants on every request (<see cref="GuestGrants"/>),
/// only while a grant is open and the battery is still in the grant's customer.
/// </summary>
public sealed record GuestReach(
    IReadOnlyDictionary<string, string> Packs,
    IReadOnlyDictionary<string, IReadOnlySet<string>> Batches,
    IReadOnlyDictionary<string, IReadOnlySet<string>> Models);

/// <summary>
/// The guest reader (R13, decision 77): "a third party acting on the purchaser's behalf", the EU's
/// <c>third_party_acting_on_behalf_of_purchaser</c>. On a battery named in one of their open grants a guest reads exactly
/// as the battery's own cluster user (not admin) does; on any other battery, as anyone else they are. The one rule:
/// <see cref="DemoBoundary"/>, the Registry list and the documents ask here, and <see cref="AudienceRules"/> decides.
/// </summary>
public static class GuestAccess
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    /// <summary>The longest a grant may run, from today (the manager's assumption: one year).</summary>
    public const int MaxMonths = 12;

    /// <summary>The most batteries one grant names (review S3); more is refused with a plain message.</summary>
    public const int MaxBatteries = 200;

    public const string EndDateTooSoon = "Choose an end date from tomorrow on.";
    public const string EndDateTooFar = "Choose an end date at most a year ahead.";

    /// <summary>
    /// The app's time zone for an end date: Stockholm, whatever the server's own zone is. A grant is open to the last
    /// minute of its end date there.
    /// </summary>
    public static TimeZoneInfo Zone { get; } = FindStockholm();

    /// <summary>Today's date in Stockholm.</summary>
    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);

    /// <summary>Whether a grant ending on <paramref name="endDate"/> is still open: until midnight after it, in Stockholm.</summary>
    public static bool IsOpen(DateOnly endDate, DateTimeOffset now) => Today(now) <= endDate;

    /// <summary>Null when the end date may be given: from tomorrow to <see cref="MaxMonths"/> ahead; otherwise why not.</summary>
    public static string? EndDateProblem(DateOnly endDate, DateTimeOffset now)
    {
        var today = Today(now);
        return endDate <= today ? EndDateTooSoon
            : endDate > today.AddMonths(MaxMonths) ? EndDateTooFar
            : null;
    }

    /// <summary>A typed end date ("yyyy-MM-dd", as a date field sends it), or null.</summary>
    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>Whether the reader has an open grant on any battery.</summary>
    public static bool IsGuest(Reader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Guest is { Packs.Count: > 0 };
    }

    /// <summary>Whether this battery is named in one of the reader's open grants.</summary>
    public static bool Names(Reader reader, string packId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Guest is { } reach && reach.Packs.ContainsKey(packId);
    }

    /// <summary>The reader as it counts on this battery: its customer's user when the battery is named; otherwise as it is.</summary>
    public static Reader On(Reader reader, string packId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Guest is { } reach && reach.Packs.TryGetValue(packId, out var cluster) ? AsUserOf(reader, [cluster]) : reader;
    }

    /// <summary>The reader as it counts on this batch's documents: a user of the customers of its named batteries.</summary>
    public static Reader OnBatch(Reader reader, string batchId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Guest is { } reach && reach.Batches.TryGetValue(batchId, out var clusters) ? AsUserOf(reader, clusters) : reader;
    }

    /// <summary>The reader as it counts on this model's documents: a user of the customers of its named batteries.</summary>
    public static Reader OnModel(Reader reader, string modelId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.Guest is { } reach && reach.Models.TryGetValue(modelId, out var clusters) ? AsUserOf(reader, clusters) : reader;
    }

    private static Reader AsUserOf(Reader reader, IEnumerable<string> clusters) =>
        reader with
        {
            Roles = reader.Roles.Append(ReaderRole.ClusterUser).ToHashSet(),
            ClusterIds = reader.ClusterIds.Concat(clusters).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };

    private static TimeZoneInfo FindStockholm()
    {
        foreach (var id in new[] { "Europe/Stockholm", "W. Europe Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            {
                return zone;
            }
        }

        // Review N5: never the server's own zone in silence; the app doesn't start (the zone is read in AddDpp).
        throw new InvalidOperationException("The Europe/Stockholm time zone isn't on this server, and guest access ends at midnight in Stockholm.");
    }
}
