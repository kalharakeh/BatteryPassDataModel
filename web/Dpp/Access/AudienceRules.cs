using BatteryPassWeb.Dpp.Catalog;

namespace BatteryPassWeb.Dpp.Access;

/// <summary>The roles of design 5.2. A reader with no roles is anonymous.</summary>
public enum ReaderRole
{
    ClusterUser,
    ClusterAdmin,
    Team,
    NotifiedBody,
    MarketSurveillance,
    Commission,
    LiRepair,
    LiRecycling,
    LiTreatment,

    /// <summary>
    /// The EU's DPP Registry reading with a valid token (R3, decision 94): all four levels, as the EU's combined example
    /// carries them, until the EU says which views it reads (E3). No account can hold it; only the token check gives it.
    /// </summary>
    EuRegistry,
}

/// <summary>Someone reading passport data: their roles and the clusters they belong to. Step 3 maps sign-ins and tokens to readers.</summary>
public sealed record Reader(IReadOnlySet<ReaderRole> Roles, IReadOnlySet<string> ClusterIds, string Who)
{
    /// <summary>A demo account or demo token: its roles count only on demo batteries (finding R03, <see cref="DemoScope"/>).</summary>
    public bool DemoOnly { get; init; }

    /// <summary>A guest's open grants (R13): the named batteries they read as their customer's user (<see cref="GuestAccess"/>); null for none.</summary>
    public GuestReach? Guest { get; init; }

    public static Reader Anonymous { get; } = new(new HashSet<ReaderRole>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), "anonymous");

    public static Reader With(string who, ReaderRole role, params string[] clusterIds) =>
        new(new HashSet<ReaderRole> { role }, clusterIds.ToHashSet(StringComparer.OrdinalIgnoreCase), who);
}

/// <summary>Who may see an attribute (design 5.1 and 5.2): the one rule behind pages, the API, exports and documents.</summary>
public static class AudienceRules
{
    /// <param name="batteryClusterIds">
    /// The clusters of the published packs the value belongs to: one for a pack value; every cluster owning a published
    /// pack of the model or batch for a model or batch value; empty when there is none (drafts count for nobody, J-6).
    /// </param>
    public static bool MaySee(Reader reader, AttributeDefinition attribute, IReadOnlyCollection<string> batteryClusterIds)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(batteryClusterIds);
        if (attribute.Audience == Audience.Public
            || reader.Roles.Contains(ReaderRole.Team)
            || reader.Roles.Contains(ReaderRole.MarketSurveillance)
            || reader.Roles.Contains(ReaderRole.EuRegistry))
        {
            return true;
        }

        var ownsTheBattery = (reader.Roles.Contains(ReaderRole.ClusterUser) || reader.Roles.Contains(ReaderRole.ClusterAdmin))
            && batteryClusterIds.Any(reader.ClusterIds.Contains);
        return attribute.Audience switch
        {
            Audience.Purchaser => ownsTheBattery,
            Audience.Authorities => reader.Roles.Contains(ReaderRole.NotifiedBody) || reader.Roles.Contains(ReaderRole.Commission),
            // R05 (the owner, 11 Nov 2026): notified bodies also see the model's restricted data, as Article 77(2)(b) says.
            Audience.Shared => ownsTheBattery
                || reader.Roles.Contains(ReaderRole.NotifiedBody)
                || reader.Roles.Contains(ReaderRole.Commission)
                || (reader.Roles.Contains(ReaderRole.LiRepair) && attribute.SharedWith.HasFlag(LegitimateInterestGroups.Repair))
                || (reader.Roles.Contains(ReaderRole.LiRecycling) && attribute.SharedWith.HasFlag(LegitimateInterestGroups.Recycling))
                || (reader.Roles.Contains(ReaderRole.LiTreatment) && attribute.SharedWith.HasFlag(LegitimateInterestGroups.Treatment)),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the reader may see app data kept for the battery's purchaser, such as its module IDs (decision 31): the
    /// team, market surveillance and the battery's cluster, the same readers as a purchaser attribute's.
    /// </summary>
    public static bool MaySeePurchaserData(Reader reader, IReadOnlyCollection<string> batteryClusterIds)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(batteryClusterIds);
        return reader.Roles.Contains(ReaderRole.Team)
            || reader.Roles.Contains(ReaderRole.MarketSurveillance)
            || ((reader.Roles.Contains(ReaderRole.ClusterUser) || reader.Roles.Contains(ReaderRole.ClusterAdmin))
                && batteryClusterIds.Any(reader.ClusterIds.Contains));
    }

    /// <summary>
    /// Whether the reader may see the battery's repair history (design 7.9; decision 121): the purchaser data's readers,
    /// and the 'Repair, repurposing and remanufacturing' accounts, who see it read only. Recyclers, treatment facilities,
    /// notified bodies, the Commission and the public don't.
    /// </summary>
    public static bool MaySeeRepairHistory(Reader reader, IReadOnlyCollection<string> batteryClusterIds)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(batteryClusterIds);
        return MaySeePurchaserData(reader, batteryClusterIds) || reader.Roles.Contains(ReaderRole.LiRepair);
    }
}
