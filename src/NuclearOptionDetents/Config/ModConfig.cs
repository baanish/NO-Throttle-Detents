using System;
using BepInEx.Configuration;
using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Config;

/// <summary>Binds the BepInEx config entries and reduces them to an <see cref="EffectiveSettings"/> snapshot the runtime can compare.</summary>
internal sealed class ModConfig
{
    private const string StatusSection = "Status";
    private const string GeneralSection = "General";
    private const string IndicatorSection = "Indicator";
    private const string SensitivitySection = "Throttle Sensitivity";
    private const string IdleSection = "Idle / Airbrake Detent";
    private const string AfterburnerSection = "Full Dry / Afterburner Detent";
    private const string AdvancedSection = "Advanced";
    private readonly CustomAircraftProfiles _customAircraftProfiles;

    private readonly ConfigEntry<bool> _enabled;
    private readonly ConfigEntry<bool> _indicatorEnabled;
    private readonly ConfigEntry<float> _throttleSensitivity;
    private readonly ConfigEntry<bool> _idleEnabled;
    private readonly ConfigEntry<int> _idleHoldMilliseconds;
    private readonly ConfigEntry<bool> _afterburnerEnabled;
    private readonly ConfigEntry<int> _afterburnerHoldMilliseconds;
    private readonly ConfigEntry<bool> _doubleTapAfterburner;
    private readonly ConfigEntry<bool> _doubleTapAirbrake;
    private readonly ConfigEntry<bool> _holdToRelease;
    private readonly ConfigEntry<int> _doubleTapMilliseconds;
    private readonly ConfigEntry<float> _endpointEpsilon;
    private readonly ConfigEntry<float> _resetHysteresis;

    public ModConfig(ConfigFile config)
    {
        ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description,
            string displayName, int order, AcceptableValueBase? range = null) =>
            config.Bind(section, key, defaultValue, Describe(description, displayName, order, range));

        config.Bind(
            StatusSection,
            "RuntimeStatus",
            "Open the in-game Configuration Manager to see the live check.",
            Describe(
                "Detected capabilities and enabled custom detents for the current aircraft.",
                "Current Aircraft",
                100,
                customDrawer: DrawRuntimeStatus,
                readOnly: true,
                hideDefaultButton: true));
        _enabled = Bind(GeneralSection, "Enabled", true,
            "Enables all detents; off restores Nuclear Option's normal behavior.",
            "Enable Mod", 100);
        DebugLogging = config.Bind(
            GeneralSection,
            "DebugLogging",
            false,
            Describe(
                "Logs aircraft attachment and lifecycle resets to BepInEx\\LogOutput.log.",
                "Debug Logging",
                90));
        NetworkValidation = config.Bind(
            GeneralSection,
            "NetworkValidation",
            false,
            Describe(
                "With Debug Logging, samples the local aircraft and one selected remote for multiplayer checks.",
                "Network Validation",
                80));
        NetworkValidationOwner = Bind(GeneralSection, "NetworkValidationOwner", -1,
            "Remote session player index; -1 samples only the local aircraft and lists available owners.",
            "Network Validation Owner", 70, new AcceptableValueRange<int>(-1, 255));
        _doubleTapAfterburner = Bind(GeneralSection, "DoubleTapAfterburner", false,
            "A quick second tap of Increase Throttle at full dry goes straight into afterburner.",
            "Double Tap to Afterburner", 96);
        _doubleTapAirbrake = Bind(GeneralSection, "DoubleTapAirbrake", false,
            "A quick second tap of Decrease Throttle at idle goes straight into the airbrake.",
            "Double Tap to Airbrake", 95);
        _holdToRelease = Bind(GeneralSection, "HoldToRelease", true,
            "Holding the key at a stop passes it after the hold time. Off: only a double tap passes a stop that has double tap on, unless its hold time is 0.",
            "Hold to Release", 94);
        _doubleTapMilliseconds = Bind(GeneralSection, "DoubleTapMilliseconds", 200,
            "Time from releasing the first tap to pressing the second.",
            "Double Tap Window (ms)", 93, new AcceptableValueRange<int>(50, 500));
        // Configuration Manager copies Browsable when the F1 window opens, so these settings
        // appear or hide the next time the menu opens, not while it stays open.
        var holdToReleaseAttributes = (ConfigurationManagerAttributes)_holdToRelease.Description.Tags[0];
        var doubleTapWindowAttributes = (ConfigurationManagerAttributes)_doubleTapMilliseconds.Description.Tags[0];
        void ShowDoubleTapSettings(object? sender, EventArgs args)
        {
            var doubleTapOn = _doubleTapAfterburner.Value || _doubleTapAirbrake.Value;
            holdToReleaseAttributes.Browsable = doubleTapOn;
            doubleTapWindowAttributes.Browsable = doubleTapOn;
        }
        _doubleTapAfterburner.SettingChanged += ShowDoubleTapSettings;
        _doubleTapAirbrake.SettingChanged += ShowDoubleTapSettings;
        ShowDoubleTapSettings(null, EventArgs.Empty);
        _indicatorEnabled = Bind(IndicatorSection, "Enabled", true,
            "Shows the active detent below the HUD throttle gauge.",
            "Show Detent Indicator", 100);
        _throttleSensitivity = Bind(SensitivitySection, "Multiplier", 1f,
            "Scales relative throttle on aircraft with a supported detent. Use PauelsRandomFixes for other aircraft.",
            "Throttle Sensitivity", 100, new AcceptableValueRange<float>(0.25f, 4f));
        _idleEnabled = Bind(IdleSection, "Enabled", true,
            "Holds at idle before airbrake; off restores normal idle behavior.",
            "Enable Idle Detent", 100);
        _idleHoldMilliseconds = Bind(IdleSection, "HoldMilliseconds", 200,
            "Continuous Decrease Throttle hold required at idle; releasing early resets it.",
            "Idle Hold Time (ms)", 90, new AcceptableValueRange<int>(0, 2000));
        _afterburnerEnabled = Bind(AfterburnerSection, "Enabled", true,
            "Holds at this aircraft's captured full-dry boundary before afterburner.",
            "Enable Afterburner Detent", 100);
        _afterburnerHoldMilliseconds = Bind(AfterburnerSection, "HoldMilliseconds", 200,
            "Hold Increase at the full-dry boundary; releasing early resets it.",
            "Afterburner Hold Time (ms)", 90, new AcceptableValueRange<int>(0, 2000));
        _customAircraftProfiles = new CustomAircraftProfiles(config);
        _endpointEpsilon = Bind(AdvancedSection, "EndpointEpsilon", 0.001f,
            "Distance from a preset boundary that can start a hold.",
            "Endpoint Tolerance", 90, new AcceptableValueRange<float>(0.00001f, 0.05f));
        _resetHysteresis = Bind(AdvancedSection, "ResetHysteresis", 0.02f,
            "Inward travel before relock; uses at least Endpoint Tolerance.",
            "Relock Distance", 80, new AcceptableValueRange<float>(0.001f, 0.10f));
    }

    public ConfigEntry<bool> DebugLogging { get; }
    public ConfigEntry<bool> NetworkValidation { get; }
    public ConfigEntry<int> NetworkValidationOwner { get; }

    internal static ConfigDescription Describe(
        string description,
        string displayName,
        int order,
        AcceptableValueBase? acceptableValues = null,
        Action<ConfigEntryBase>? customDrawer = null,
        bool? readOnly = false,
        bool hideDefaultButton = false) =>
        new(
            description,
            acceptableValues,
            new ConfigurationManagerAttributes
            {
                CustomDrawer = customDrawer,
                DispName = displayName,
                HideDefaultButton = hideDefaultButton,
                Order = order,
                ReadOnly = readOnly,
            });

    private static void DrawRuntimeStatus(ConfigEntryBase _)
    {
        var runtime = RuntimeController.Current;
        var readiness = runtime?.BestEffortReadiness ?? "WAITING - Mod is starting";
        var id = runtime?.CurrentAircraftId ?? string.Empty;
        var name = runtime?.CurrentAircraftDisplayName ?? "No aircraft";
        var aircraft = string.IsNullOrWhiteSpace(id) ? name : $"{name} ({id})";
        GUILayout.Label($"{aircraft} | {readiness}", GUILayout.ExpandWidth(true));
    }

    public void RegisterDetectedAircraft(string id, string displayName) =>
        _customAircraftProfiles.Register(id, displayName);

    public void RefreshInstalledAircraft() =>
        _customAircraftProfiles.RefreshInstalledAircraft();

    public EffectiveSettings ReadEffective(string aircraftId = "")
    {
        var epsilon = _endpointEpsilon.Value;
        return new EffectiveSettings(
            _enabled.Value,
            DebugLogging.Value,
            _indicatorEnabled.Value,
            _throttleSensitivity.Value,
            _idleEnabled.Value,
            _idleHoldMilliseconds.Value,
            _afterburnerEnabled.Value,
            _afterburnerHoldMilliseconds.Value,
            _doubleTapAfterburner.Value,
            _doubleTapAirbrake.Value,
            _holdToRelease.Value,
            _doubleTapMilliseconds.Value,
            epsilon,
            Math.Max(epsilon, _resetHysteresis.Value),
            _customAircraftProfiles.Read(aircraftId));
    }
}
