// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Dpp.Assembly;

/// <summary>
/// The one lookup of a stored passport value (package SV1): the record the catalogue names, and for the model's
/// Performance and durability block the battery's software version, after the battery's own re-stated value. Nothing else
/// reads a Performance value from a model: a model holds none since the versions came (SourceValuesTests guards it).
/// </summary>
public static class SourceValues
{
    // Author: Kassem Al-Harakeh.
    /// <summary>True for the values a software version holds: the model's Performance and durability block.</summary>
    public static bool IsVersionValue(AttributeDefinition attribute)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        return attribute.Storage is StorageLocation.Version or StorageLocation.VersionWithPackOverride;
    }

    /// <summary>The Performance and durability attributes a software version holds, in catalogue order.</summary>
    public static IReadOnlyList<AttributeDefinition> VersionAttributes { get; } = AttributeCatalog.All.Where(IsVersionValue).ToArray();

    /// <summary>
    /// The stored value of a pack's passport attribute, from the record that holds it; null when none is stored. A
    /// system attribute (#1 to #5) is the passport version's own and has no stored value.
    /// </summary>
    public static AttributeValue? Of(AttributeDefinition attribute, PassportSources sources)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(sources);
        return attribute.Storage switch
        {
            StorageLocation.System => null,
            StorageLocation.Pack => sources.Pack.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Operator => sources.Operator.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Batch => sources.Batch.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Site => sources.Site.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Model => sources.Model.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Version or StorageLocation.VersionWithPackOverride => Performance(attribute, sources.Pack, sources.Version),
            _ => throw new InvalidOperationException($"Unknown storage for {attribute.Label}."),
        };
    }

    /// <summary>The stored value of the property's attribute (see <see cref="Of(AttributeDefinition, PassportSources)"/>); null for a property the catalogue doesn't know.</summary>
    public static AttributeValue? Of(string property, PassportSources sources) =>
        AttributeCatalog.FindByProperty(property) is { } attribute ? Of(attribute, sources) : null;

    /// <summary>
    /// A Performance and durability value: the battery's own re-stated one for #59, #69, #74, #79 and #81, then its
    /// software version's. Null when the battery has no version and no value of its own.
    /// </summary>
    public static AttributeValue? Performance(AttributeDefinition attribute, BatteryPack pack, SoftwareVersion? version)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        ArgumentNullException.ThrowIfNull(pack);
        return attribute.Storage switch
        {
            StorageLocation.VersionWithPackOverride => pack.Values.GetValueOrDefault(attribute.Property) ?? version?.Values.GetValueOrDefault(attribute.Property),
            StorageLocation.Version => version?.Values.GetValueOrDefault(attribute.Property),
            _ => throw new InvalidOperationException($"{attribute.Label} isn't a software version's value."),
        };
    }

    /// <summary>
    /// A model's own values: everything it stores except a Performance and durability value, which belongs to a software
    /// version (a model from before the one-off step may still hold one until the step moves it).
    /// </summary>
    public static IReadOnlyDictionary<string, AttributeValue> ModelOwn(BatteryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Values
            .Where(pair => AttributeCatalog.FindByProperty(pair.Key) is not { } attribute || !IsVersionValue(attribute))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }
}
