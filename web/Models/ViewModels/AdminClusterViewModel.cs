// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Services;

namespace BatteryPassWeb.Models.ViewModels;

public sealed class AdminClusterViewModel
{
    // K. Al-Harakeh / Battery Pass
    public string SelectedTab { get; init; } = "clusters";
    public string SelectedCredentialTab { get; init; } = "api-tokens";
    public IReadOnlyList<ClusterViewModel> Clusters { get; init; } = [];
    public IReadOnlyList<UserViewModel> Users { get; init; } = [];
    public IReadOnlyList<ClusterMembershipViewModel> Memberships { get; init; } = [];
    public IReadOnlyList<ApiTokenViewModel> ApiTokens { get; init; } = [];
    public string StatusMessage { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public string GeneratedCredential { get; init; } = string.Empty;
    public IReadOnlyList<DemoToken> GeneratedCredentials { get; init; } = [];
    public bool HasDemoData { get; init; }
    public bool DemoAccountsPossible { get; init; }
    public int DemoBatteryCount { get; init; }
    public int SessionTimeoutMinutes { get; init; } = 180;
}

public sealed class ClusterViewModel
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    public string ClusterId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string CreatedAt { get; init; } = string.Empty;
    public string UpdatedAt { get; init; } = string.Empty;

    /// <summary>The cluster's written authorisation to update passport data (finding R20); null while it has none.</summary>
    public BatteryPassWeb.Dpp.Access.ClusterAuthorisation? Authorisation { get; init; }
}

public sealed class ClusterMembershipViewModel
{
    // (Battery Pass; K. Al-Harakeh)
    public string Email { get; init; } = string.Empty;
    public string ClusterId { get; init; } = string.Empty;
    public string Role { get; init; } = "member";
    public string CreatedAt { get; init; } = string.Empty;
    public string UpdatedAt { get; init; } = string.Empty;
}

public sealed class UserViewModel
{
    // K. Al-Harakeh / Battery Pass
    public string Email { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>The account's invitation in words ("Invitation expired"), or null once the person chose a password (G5a).</summary>
    public string? Invitation { get; init; }

    /// <summary>Whether "Make a new one-time password" applies: the person hasn't chosen a password yet.</summary>
    public bool InvitationOpen { get; init; }
}

public sealed class ApiTokenViewModel
{
    // Kassem Al-Harakeh, Battery Pass, 2026.
    public string TokenId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string AccessMode { get; init; } = "read";
    public bool GlobalAccess { get; init; }
    public bool AllowUnassigned { get; init; }
    public bool IsActive { get; init; } = true;
    public bool IsSample { get; init; }
    public string ClusterIdsLabel { get; init; } = string.Empty;
    public IReadOnlyList<string> ClusterIds { get; init; } = [];
    public IReadOnlyList<string> ClusterScopeNames { get; init; } = [];
    public string CreatedAt { get; init; } = string.Empty;
    public string UpdatedAt { get; init; } = string.Empty;
    public string LastUsedAt { get; init; } = string.Empty;
}
