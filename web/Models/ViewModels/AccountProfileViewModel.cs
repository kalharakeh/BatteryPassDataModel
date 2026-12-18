// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Models.ViewModels;

public sealed class AccountProfileViewModel
{
    // Battery Pass · Kassem Al-Harakeh
    public string Email { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string RoleLabel { get; init; } = string.Empty;
    public string StatusMessage { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
}
