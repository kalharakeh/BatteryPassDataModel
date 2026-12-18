// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Dpp;

/// <summary>
/// Decision 127 (package SVS): the software versions of package SV1 are shown only when the setting
/// DPP_SOFTWARE_VERSIONS (or BatteryPass:SoftwareVersions) is <c>on</c>; missing or anything else is off. Read once at
/// start-up. Off changes only what the pages show and where a Performance value typed on a model goes: the data stays
/// SV1's (every battery runs a version of its model, which holds the Performance and durability values), so turning
/// it on later needs no step.
/// </summary>
public sealed class SoftwareVersionsSwitch
{
    // K. Al-Harakeh / Battery Pass
    /// <summary>The setting's name.</summary>
    public const string Setting = "DPP_SOFTWARE_VERSIONS";

    /// <summary>The same setting in appsettings.json.</summary>
    public const string ConfigurationKey = "BatteryPass:SoftwareVersions";

    private SoftwareVersionsSwitch(bool isOn) => IsOn = isOn;

    public static SoftwareVersionsSwitch On { get; } = new(true);

    public static SoftwareVersionsSwitch Off { get; } = new(false);

    /// <summary>True when the software versions are shown (SV1 as it is).</summary>
    public bool IsOn { get; }

    /// <summary>False when they are hidden: the model page edits its one version's values behind the scenes.</summary>
    public bool IsOff => !IsOn;

    /// <summary>On only for an explicit on (on, true, yes, 1); a missing or other value is off.</summary>
    public static SoftwareVersionsSwitch From(IConfiguration? configuration)
    {
        var value = configuration?[Setting] ?? configuration?[ConfigurationKey];
        return value?.Trim().ToLowerInvariant() is "on" or "true" or "yes" or "1" ? On : Off;
    }
}
