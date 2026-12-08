using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Services;
using MongoDB.Bson;

namespace BatteryPassWeb.Models.ViewModels;

/// <summary>The audit log page (plan 2d-1): the events in plain English, by day.</summary>
public sealed class ApplicationAuditLogViewModel
{
    public ApplicationAuditFilter Filter { get; init; } = new();
    public IReadOnlyList<BsonDocument> Events { get; init; } = [];

    /// <summary>The events in plain English, by day, newest first.</summary>
    public IReadOnlyList<AuditDay> Days { get; init; } = [];

    /// <summary>How many events the page shows; "Show 20 more" asks for 20 more (finding U22).</summary>
    public int Show { get; init; } = 20;

    /// <summary>How many events each day of the filtered list has, newest day first, the days shown and the days after them.</summary>
    public IReadOnlyList<int> DayTotals { get; init; } = [];

    /// <summary>The list is as long as it can be, so the oldest day may have more events than it counts.</summary>
    public bool CutOff { get; init; }

    public bool HasMore { get; init; }

    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;
}
