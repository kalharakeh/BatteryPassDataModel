// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Values;
using MongoDB.Driver;

namespace BatteryPassWeb.Dpp.Editing;

/// <summary>
/// Package SVS (decision 127): while the software versions are hidden, a model's Performance and durability values sit
/// on its one software version behind the scenes. That is its newest version; a model without one gets
/// <see cref="SoftwareVersionStep.Number"/>, the version every battery got at the one-off step, the first time it needs
/// one (a Performance value saved, a battery created). Its id is fixed per model, so two saves at once make one.
/// </summary>
public static class ModelSoftwareVersion
{
    // (Battery Pass; K. Al-Harakeh)
    /// <summary>Who a version made behind the scenes names as its maker, when no person is known.</summary>
    public const string Maker = "app (software versions hidden)";

    /// <summary>The model's newest software version, or null when it has none yet.</summary>
    public static async Task<SoftwareVersion?> CurrentAsync(DppStore store, string modelId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        return (await store.ListSoftwareVersionsAsync(modelId, cancellationToken)).FirstOrDefault();
    }

    /// <summary>
    /// The model's newest software version; when it has none, one made now: number 01.32.07, empty but for the values
    /// the schema allows one way only, demo data when the model is. No audit line: nothing about it is shown.
    /// </summary>
    public static async Task<SoftwareVersion> EnsureAsync(DppStore store, AttributeForms? forms, BatteryModel model, string? who, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(model);
        if (await CurrentAsync(store, model.Id, cancellationToken) is { } current)
        {
            return current;
        }

        var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        foreach (var form in forms is null ? [] : RecordEditor.AttributesOf(TargetKind.Version).Select(forms.For).Where(form => form.Kind == FormKind.Fixed))
        {
            values[form.Attribute.Property] = new AttributeValue { Value = FormValues.Read(form, _ => null)!, GeneratedAtUtc = nowUtc, Source = "system", Who = who ?? Maker };
        }

        var version = new SoftwareVersion
        {
            Id = SoftwareVersionStep.IdFor(model.Id),
            ModelId = model.Id,
            Number = SoftwareVersionStep.Number,
            Values = values,
            CreatedAtUtc = nowUtc,
            CreatedBy = who ?? Maker,
            IsDemo = model.IsDemo,
        };
        try
        {
            await store.InsertAsync(version, cancellationToken);
            return version;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // Made at the same moment by another save: that one is the model's version.
            return await CurrentAsync(store, model.Id, cancellationToken) ?? throw new InvalidOperationException($"Model {model.Name}'s software version couldn't be made.", exception);
        }
    }
}
