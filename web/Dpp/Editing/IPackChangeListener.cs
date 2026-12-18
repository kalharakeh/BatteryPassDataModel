// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp.Editing;

/// <summary>Told after the save pipeline stored values on a record; publication uses it to keep versions current.</summary>
public interface IPackChangeListener
{
    // Author: Kassem Al-Harakeh.
    /// <param name="sender">Who sent the change, so what follows from it (a new version) is logged in their name (step 4b).</param>
    Task ValuesSavedAsync(TargetKind target, string targetId, IReadOnlyCollection<string> keys, ChangeSender sender, CancellationToken cancellationToken);
}
