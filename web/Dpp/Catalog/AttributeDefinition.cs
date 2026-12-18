// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.Catalog;

/// <summary>Where an attribute belongs (design section 4).</summary>
public enum AttributeLevel
{
    /* Battery Pass - Kassem Al-Harakeh */
    PassportSystem,
    Pack,
    Batch,
    Site,
    Model,
    ModelRestatedPerPack,
}

/// <summary>Who may see an attribute, from the file's access column (design section 5.1).</summary>
public enum Audience
{
    // This type belongs to Battery Pass (Kassem Al Harakeh).
    Public,
    Purchaser,
    Shared,
    Authorities,
}

/// <summary>The legitimate-interest roles that see a shared attribute (decision 6).</summary>
[Flags]
public enum LegitimateInterestGroups
{
    // Battery Pass · Kassem Al-Harakeh
    None = 0,
    Repair = 1,
    Recycling = 2,
    Treatment = 4,
}

/// <summary>Who may change an attribute (design section 6.1).</summary>
[Flags]
public enum AttributeEditors
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    None = 0,
    System = 1,
    Team = 2,
    BatteryClusterAdmins = 4,
    BatterySystemFeed = 8,
    MarketSurveillance = 16,
}

/// <summary>When an attribute's value changes (design Appendix A, column "Changes").</summary>
public enum ChangeRule
{
    // Author: Kassem Al-Harakeh.
    Fixed,
    Lifecycle,
    OnPublishedOrLiveUpdate,
    NewPerVersion,
    OnStatusChange,
    RestatedOnStatusChange,
    Live,
    IfProviderChanges,
}

/// <summary>The file's requirement for Other industrial batteries: M (Battery Regulation), (M) (ESPR and JTC-24) or C (conditional).</summary>
public enum Requirement
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    Mandatory,
    MandatoryEspr,
    Conditional,
}

/// <summary>Which stored record holds an attribute's value.</summary>
public enum StorageLocation
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    System,
    Pack,
    Operator,
    Batch,
    Site,
    Model,

    /// <summary>The battery's software version (package SV1): the model's Performance and durability block.</summary>
    Version,

    /// <summary>The battery's own re-stated value wins, then its software version's (#59, #69, #74, #79, #81).</summary>
    VersionWithPackOverride,
}

/// <summary>One row of the attribute catalogue (design Appendix A).</summary>
/// <param name="Section">"dppHeader", or a section of batteryPassportData in the v2.0.1 schema.</param>
/// <param name="Property">The v2.0.1 property name. Property names are unique across sections.</param>
/// <param name="Unit">The file's unit for this battery category, or null.</param>
/// <param name="Code">For an attribute added beyond the file (decision 28), its label such as "E1"; null for the file's own.</param>
public sealed record AttributeDefinition(
    int Number,
    string Name,
    string Section,
    string Property,
    AttributeLevel Level,
    Audience Audience,
    LegitimateInterestGroups SharedWith,
    AttributeEditors Editors,
    ChangeRule Change,
    string? Unit,
    Requirement Requirement,
    bool MandatoryFromFeb2027,
    string? Code = null)
{
    // Battery Pass · Kassem Al-Harakeh
    public const string HeaderSection = "dppHeader";
    public const string DataRoot = "batteryPassportData";

    /// <summary>How pages and messages name the attribute: "#21" for the file's attributes, "E1" for an extension.</summary>
    public string Label => Code ?? $"#{Number}";

    /// <summary>Added beyond the V3 file and the v2.0.1 schema (decision 28): its form and checks don't come from the schema.</summary>
    public bool IsExtension => Code is not null;

    /// <summary>Dotted path in the assembled passport, e.g. batteryPassportData.performanceAndDurability.capacityFade.</summary>
    public string Path => Section == HeaderSection ? $"{HeaderSection}.{Property}" : $"{DataRoot}.{Section}.{Property}";

    /// <summary>The section of the model's Performance and durability block, which a software version holds (package SV1).</summary>
    public const string PerformanceSection = "performanceAndDurability";

    /// <summary>
    /// The record that stores the value. #7 and #14 are per pack in the file, but entered once per economic operator
    /// (design 4.1). The model's Performance and durability values live on its software versions (package SV1): the file's
    /// granularity stays "Battery model", as <see cref="Level"/> says, and a version is a sub-classification of the model.
    /// </summary>
    public StorageLocation Storage => Number is 7 or 14
        ? StorageLocation.Operator
        : Section == PerformanceSection && Level == AttributeLevel.Model ? StorageLocation.Version
        : Section == PerformanceSection && Level == AttributeLevel.ModelRestatedPerPack ? StorageLocation.VersionWithPackOverride
        : Level switch
        {
            AttributeLevel.PassportSystem => StorageLocation.System,
            AttributeLevel.Pack => StorageLocation.Pack,
            AttributeLevel.Batch => StorageLocation.Batch,
            AttributeLevel.Site => StorageLocation.Site,
            AttributeLevel.Model => StorageLocation.Model,
            AttributeLevel.ModelRestatedPerPack => StorageLocation.VersionWithPackOverride,
            _ => throw new InvalidOperationException($"Unknown level {Level}."),
        };
}
