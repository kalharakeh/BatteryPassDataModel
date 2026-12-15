// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Models.ViewModels;

public sealed class ExternalApiHelpViewModel
{
    // Original work of Kassem Al-Harakeh.
    public string BasePath { get; init; } = "/api/external/v1";
    public string PublicBaseUrl { get; init; } = string.Empty;

    /// <summary>A published battery's ID (#6), to try the reading calls on; empty when none is published yet.</summary>
    public string ExampleBatteryId { get; init; } = string.Empty;
}
