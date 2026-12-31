using BepInEx.Configuration;
using NuclearOptionDetents.Core;
using NuclearOptionDetents.Game;
using UnityEngine;

namespace NuclearOptionDetents.Config;

/// <summary>The settings in the config file and the F1 menu, except for the aircraft profiles.</summary>
internal sealed class ModConfig
{
    private const string General = "General";
    private const string IdleSection = "Idle / Airbrake Detent";
    private const string AfterburnerSection = "Full Dry / Afterburner Detent";

    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<bool> _doubleTapAfterburner;
    private readonly ConfigEntry<bool> _doubleTapAirbrake;
    private readonly ConfigEntry<bool> _holdToRelease;
    private readonly ConfigEntry<int> _doubleTapMilliseconds;
    private readonly ConfigEntry<bool> _indicatorEnabled;
    private readonly ConfigEntry<float> _sensitivity;
    private readonly ConfigEntry<bool> _idleEnabled;
    private readonly ConfigEntry<int> _idleHoldMilliseconds;
    private readonly ConfigEntry<bool> _afterburnerEnabled;
    private readonly ConfigEntry<int> _afterburnerHoldMilliseconds;
    private readonly ConfigEntry<float> _endpointEpsilon;
    private readonly ConfigEntry<float> _resetHysteresis;

    public ModConfig(ConfigFile config)
    {
        config.Bind("Status", "RuntimeStatus", "Open the in-game Configuration Manager to see the live check.",
            Describe("Detected capabilities and enabled custom detents for the current aircraft.", "Current Aircraft", 100,
                drawer: _ => DrawStatus(), hideDefaultButton: true, readOnly: true));

        // The entries of a section appear in the config file in the order they are bound here.
        _enabled = config.Bind(General, "Enabled", true,
            Describe("Enables all detents; off restores Nuclear Option's normal behavior.", "Enable Mod", 100));
        DebugLogging = config.Bind(General, "DebugLogging", false,
            Describe("Logs aircraft attachment and lifecycle resets to BepInEx\\LogOutput.log.", "Debug Logging", 90));
        NetworkValidation = config.Bind(General, "NetworkValidation", false,
            Describe("With Debug Logging, samples the local aircraft and one selected remote for multiplayer checks.",
                "Network Validation", 80));
        NetworkValidationOwner = config.Bind(General, "NetworkValidationOwner", -1,
            Describe("Remote session player index; -1 samples only the local aircraft and lists available owners.",
                "Network Validation Owner", 70, new AcceptableValueRange<int>(-1, 255)));
        _doubleTapAfterburner = config.Bind(General, "DoubleTapAfterburner", false,
            Describe("A quick second tap of Increase Throttle at full dry goes straight into afterburner.",
                "Double Tap to Afterburner", 96));
        _doubleTapAirbrake = config.Bind(General, "DoubleTapAirbrake", false,
            Describe("A quick second tap of Decrease Throttle at idle goes straight into the airbrake.",
                "Double Tap to Airbrake", 95));
        _holdToRelease = config.Bind(General, "HoldToRelease", true,
            Describe("Holding the key at a stop passes it after the hold time. Off: only a double tap passes a stop that has double tap on, unless its hold time is 0.",
                "Hold to Release", 94));
        _doubleTapMilliseconds = config.Bind(General, "DoubleTapMilliseconds", 200,
            Describe("Time from releasing the first tap to pressing the second.",
                "Double Tap Window (ms)", 93, new AcceptableValueRange<int>(50, 500)));
        _doubleTapAfterburner.SettingChanged += (_, _) => ShowDoubleTapSettings();
        _doubleTapAirbrake.SettingChanged += (_, _) => ShowDoubleTapSettings();
        ShowDoubleTapSettings();

        _indicatorEnabled = config.Bind("Indicator", "Enabled", true,
            Describe("Shows the active detent below the HUD throttle gauge.", "Show Detent Indicator", 100));
        _sensitivity = config.Bind("Throttle Sensitivity", "Multiplier", 1f,
            Describe("Scales relative throttle on aircraft with a supported detent. Use PauelsRandomFixes for other aircraft.",
                "Throttle Sensitivity", 100, new AcceptableValueRange<float>(0.25f, 4f)));
        _idleEnabled = config.Bind(IdleSection, "Enabled", true,
            Describe("Holds at idle before airbrake; off restores normal idle behavior.", "Enable Idle Detent", 100));
        _idleHoldMilliseconds = config.Bind(IdleSection, "HoldMilliseconds", 200,
            Describe("Continuous Decrease Throttle hold required at idle; releasing early resets it.",
                "Idle Hold Time (ms)", 90, new AcceptableValueRange<int>(0, 2000)));
        _afterburnerEnabled = config.Bind(AfterburnerSection, "Enabled", true,
            Describe("Holds at this aircraft's captured full-dry boundary before afterburner.", "Enable Afterburner Detent", 100));
        _afterburnerHoldMilliseconds = config.Bind(AfterburnerSection, "HoldMilliseconds", 200,
            Describe("Hold Increase at the full-dry boundary; releasing early resets it.",
                "Afterburner Hold Time (ms)", 90, new AcceptableValueRange<int>(0, 2000)));
        Profiles = new AircraftProfiles(config);
        _endpointEpsilon = config.Bind("Advanced", "EndpointEpsilon", 0.001f,
            Describe("Distance from a preset boundary that can start a hold.",
                "Endpoint Tolerance", 90, new AcceptableValueRange<float>(0.00001f, 0.05f)));
        _resetHysteresis = config.Bind("Advanced", "ResetHysteresis", 0.02f,
            Describe("Inward travel before relock; uses at least Endpoint Tolerance.",
                "Relock Distance", 80, new AcceptableValueRange<float>(0.001f, 0.10f)));
    }

    // Build.ps1 finds the defaults of these two in this file and fails when either is on.
    public ConfigEntry<bool> DebugLogging { get; }
    public ConfigEntry<bool> NetworkValidation { get; }
    public ConfigEntry<int> NetworkValidationOwner { get; }
    public bool IndicatorEnabled => _indicatorEnabled.Value;
    public AircraftProfiles Profiles { get; }

    /// <summary>The current values. Cheap enough to read every frame, which is how a change applies in flight.</summary>
    public DetentSettings ReadDetents() => new(
        _enabled.Value,
        _sensitivity.Value,
        EndpointSettings.From(_idleEnabled.Value, _idleHoldMilliseconds.Value,
            _doubleTapAirbrake.Value, _doubleTapMilliseconds.Value, _holdToRelease.Value),
        EndpointSettings.From(_afterburnerEnabled.Value, _afterburnerHoldMilliseconds.Value,
            _doubleTapAfterburner.Value, _doubleTapMilliseconds.Value, _holdToRelease.Value),
        _endpointEpsilon.Value,
        Math.Max(_endpointEpsilon.Value, _resetHysteresis.Value));

    /// <summary>Describes an entry for the config file and for the F1 menu.</summary>
    public static ConfigDescription Describe(
        string description, string displayName, int order, AcceptableValueBase? range = null,
        Action<ConfigEntryBase>? drawer = null, bool hideDefaultButton = false, bool? readOnly = null) =>
        new(description, range, new ConfigurationManagerAttributes
        {
            CustomDrawer = drawer,
            DispName = displayName,
            HideDefaultButton = hideDefaultButton,
            Order = order,
            ReadOnly = readOnly,
        });

    /// <summary>
    /// Lists the two settings that only matter with double tap on. Configuration Manager reads Browsable when its
    /// window opens, so a change shows the next time.
    /// </summary>
    private void ShowDoubleTapSettings()
    {
        foreach (var entry in new ConfigEntryBase[] { _holdToRelease, _doubleTapMilliseconds })
        {
            ((ConfigurationManagerAttributes)entry.Description.Tags[0]).Browsable =
                _doubleTapAfterburner.Value || _doubleTapAirbrake.Value;
        }
    }

    private static void DrawStatus() =>
        GUILayout.Label(DetentController.Current?.StatusLine ?? "No aircraft | WAITING - Mod is starting", GUILayout.ExpandWidth(true));
}

/// <summary>
/// Display hints for BepInEx Configuration Manager, which finds this class and its fields by name. Declaring it here
/// avoids a dependency on that plugin.
/// </summary>
internal sealed class ConfigurationManagerAttributes
{
    public bool? Browsable;
    public Action<ConfigEntryBase>? CustomDrawer;
    public string? DispName;
    public bool? HideDefaultButton;
    public int? Order;
    public bool? ReadOnly;
}
