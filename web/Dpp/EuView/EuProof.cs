// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>
/// The detached proof over the EU public view (G08, G44; package R2, item 5). The EU's format has no place for a
/// signature, and the EU's shapes reject unknown fields, so the proof is served beside the view, never inside it.
/// </summary>
public static class EuProof
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>
    /// The part of the EU public view the proof signs: the view without the passport status and the last update, which
    /// change without a new version (as the BatteryPass-Ready public proof leaves out #2 and #4).
    /// </summary>
    public static JsonObject SignedPart(JsonObject publicView)
    {
        ArgumentNullException.ThrowIfNull(publicView);
        var part = publicView.DeepClone().AsObject();
        part.Remove("dppStatus");
        part.Remove("lastUpdate");
        return part;
    }
}
