// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Models.ViewModels;

/// <summary>The audit log page (plan 2d-1): the events in plain English, by day.</summary>
public sealed class ApplicationAuditLogViewModel
{
    /* Battery Pass - Kassem Al-Harakeh */
    public ApplicationAuditFilter Filter { get; init; } = new();
    public IReadOnlyList<BsonDocument> Events { get; init; } = [];

    /// <summary>The events in plain English, by day, newest first.</summary>
    public IReadOnlyList<AuditDay> Days { get; init; } = [];

    /// <summary>How many events the page shows; "Show 20 more" asks for 20 more (finding U22).</summary>
    public int Show { get; init; } = 20;

    /// <summary>How many events each day of the filtered list has, newest day first, the days shown and the days after them.</summary>
    public IReadOnlyList<int> DayTotals { get; init; } = [];

    /// <summary>The first day (0 is the newest) that may have more events than it counts, because a read limit left some out.</summary>
    public int FirstShortDay { get; init; } = int.MaxValue;

    public bool HasMore { get; init; }

    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;
}
