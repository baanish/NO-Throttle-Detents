using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Config;

/// <summary>Persists one profile per installed or observed aircraft and exposes one compact Configuration Manager editor.</summary>
internal sealed class CustomAircraftProfiles
{
    private const string EditorSection = "Custom Aircraft";
    private const string ProfileSectionPrefix = "Custom Aircraft Profile ";
    private const float SelectorRowHeight = 22f;
    private const float SelectorHeight = 8 * (SelectorRowHeight + 2f);
    private readonly ConfigFile _config;
    private readonly ConfigEntry<string> _detectedAircraft;
    private readonly ConfigEntry<string> _selectedAircraft;
    private readonly Dictionary<string, ProfileEntries> _profiles =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ConfigEntryBase, string> _editBuffers = new();
    private readonly DetectedAircraftCatalog _catalog;
    private Vector2? _selectorScroll;

    public CustomAircraftProfiles(ConfigFile config)
    {
        _config = config;
        _detectedAircraft = config.Bind(
            EditorSection,
            "DetectedAircraft",
            string.Empty,
            Hidden("Aircraft IDs found in the installed catalog or during seat entry."));
        _catalog = new DetectedAircraftCatalog(_detectedAircraft.Value);
        foreach (var identity in _catalog.All)
        {
            _profiles.Add(identity.Id, new ProfileEntries(config, identity.Id, identity.DisplayName));
        }

        _selectedAircraft = config.Bind(
            EditorSection,
            "SelectedAircraftId",
            string.Empty,
            new ConfigDescription(
                "Choose an installed aircraft, then edit only that aircraft's profile.",
                null,
                new ConfigurationManagerAttributes
                {
                    CustomDrawer = DrawEditor,
                    DispName = "Aircraft Profile",
                    HideDefaultButton = true,
                    Order = 100,
                }));

        EnsureSelection();
    }

    public void Register(string id, string displayName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        if (RegisterIdentity(id, displayName))
        {
            _detectedAircraft.Value = _catalog.Serialize();
        }

        _selectedAircraft.Value = id.Trim();
    }

    public void RefreshInstalledAircraft()
    {
        var definitions = Encyclopedia.i?.aircraft;
        if (definitions is null)
        {
            return;
        }

        var changed = false;
        foreach (var definition in definitions)
        {
            if (RuntimeCompatibility.TryGetDefinitionIdentity(definition, out var id, out var displayName))
            {
                changed |= RegisterIdentity(id, displayName);
            }
        }

        if (changed)
        {
            _detectedAircraft.Value = _catalog.Serialize();
        }

        EnsureSelection();
    }

    public CustomAirframeConfig Read(string aircraftId) =>
        _profiles.TryGetValue((aircraftId ?? string.Empty).Trim(), out var profile)
            ? profile.Read()
            : CustomAirframeConfig.Disabled;

    private void DrawEditor(ConfigEntryBase _)
    {
        if (_catalog.Count == 0)
        {
            GUILayout.Label("No aircraft found. Enter a flight once to retry.", GUILayout.ExpandWidth(true));
            return;
        }

        EnsureSelection();
        var selectedId = _selectedAircraft.Value;
        var selectedLabel = AircraftLabel(selectedId, _catalog.DisplayNameFor(selectedId));

        GUILayout.BeginVertical();
        var disclosure = _selectorScroll.HasValue ? "▲" : "▼";
        if (GUILayout.Button(
                new GUIContent($"{selectedLabel}  {disclosure}", "Select a detected aircraft profile."),
                GUILayout.ExpandWidth(true)))
        {
            if (_selectorScroll is null)
            {
                _selectorScroll = Vector2.zero;
                RefreshInstalledAircraft();
            }
            else
            {
                _selectorScroll = null;
            }
        }

        if (_selectorScroll is Vector2 scroll)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            _selectorScroll = GUILayout.BeginScrollView(
                scroll,
                false,
                true,
                GUILayout.Height(SelectorHeight));
            foreach (var identity in _catalog.All)
            {
                if (GUILayout.Button(
                        AircraftLabel(identity.Id, identity.DisplayName),
                        GUILayout.ExpandWidth(true),
                        GUILayout.Height(SelectorRowHeight)))
                {
                    _selectedAircraft.Value = identity.Id;
                    _selectorScroll = null;
                    selectedId = identity.Id;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        if (_profiles.TryGetValue(selectedId, out var profile))
        {
            DrawProfile(profile);
        }
        GUILayout.EndVertical();
    }

    private static string AircraftLabel(string id, string displayName) =>
        $"{displayName} ({id})" +
        (string.Equals(id, RuntimeController.Current?.CurrentAircraftId, StringComparison.OrdinalIgnoreCase)
            ? "  [CURRENT]"
            : string.Empty);

    private bool RegisterIdentity(string id, string displayName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        id = id.Trim();
        var changed = _catalog.Register(id, displayName);
        if (!_profiles.TryGetValue(id, out var profile))
        {
            profile = new ProfileEntries(_config, id, _catalog.DisplayNameFor(id));
            _profiles.Add(id, profile);
        }
        if (!string.Equals(profile.DisplayName.Value, displayName, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(displayName))
        {
            profile.DisplayName.Value = displayName.Trim();
        }

        return changed;
    }

    private void DrawProfile(ProfileEntries profile)
    {
        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        profile.Enabled.Value = GUILayout.Toggle(
            profile.Enabled.Value,
            new GUIContent("Enable profile", "Use these custom settings for this aircraft."));
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(
                new GUIContent("Reset profile", "Restore this aircraft's custom settings to their defaults."),
                GUILayout.Width(90)))
        {
            profile.Reset(_editBuffers);
        }
        GUILayout.EndHorizontal();

        profile.DetectEndpoints.Value = GUILayout.Toggle(
            profile.DetectEndpoints.Value,
            new GUIContent("Detect endpoints from gauge", "Use the throttle gauge to find airbrake and afterburner stops when no preset applies."));

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent("Airbrake", "How idle airbrake is implemented."), GUILayout.Width(105));
        profile.AirbrakePath.Value = (AirbrakePath)GUILayout.SelectionGrid(
            (int)profile.AirbrakePath.Value,
            new[] { "None", "Component", "Split" },
            3,
            GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();

        profile.HasAfterburner.Value = GUILayout.Toggle(
            profile.HasAfterburner.Value,
            new GUIContent("Has afterburner", "Validate an afterburner detent for this aircraft."));
        var controlsEnabled = GUI.enabled;
        GUI.enabled = controlsEnabled && profile.HasAfterburner.Value;
        DrawInt("Afterburner nozzles", profile.AfterburnerNozzleCount);
        DrawFloat("Afterburner start", profile.AfterburnerStart);
        DrawFloat("Afterburner end", profile.AfterburnerEnd);
        GUI.enabled = controlsEnabled;

        profile.DryDetentPercentages.Value = DrawField(
            profile.DryDetentPercentages, "Custom detents (%)", profile.DryDetentPercentages.Value);
        DrawInt("Detent hold (ms)", profile.DryDetentHoldMilliseconds);
    }

    private void DrawInt(string label, ConfigEntry<int> entry)
    {
        var text = DrawField(entry, label, entry.Value.ToString(CultureInfo.InvariantCulture));
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            entry.Value = value;
        }
    }

    private void DrawFloat(string label, ConfigEntry<float> entry)
    {
        var text = DrawField(entry, label, entry.Value.ToString("0.####", CultureInfo.InvariantCulture));
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
            float.IsFinite(value))
        {
            entry.Value = value;
        }
    }

    private string DrawField(ConfigEntryBase entry, string label, string currentValue)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(105));
        var buffered = GUILayout.TextField(_editBuffers.GetValueOrDefault(entry, currentValue),
            GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();
        _editBuffers[entry] = buffered;
        return buffered;
    }

    private void EnsureSelection()
    {
        if (_catalog.Contains(_selectedAircraft.Value))
        {
            return;
        }

        _selectedAircraft.Value = _catalog.Count == 0 ? string.Empty : _catalog.All[0].Id;
    }

    private static ConfigDescription Hidden(
        string description,
        AcceptableValueBase? acceptableValues = null) =>
        new(
            description,
            acceptableValues,
            new ConfigurationManagerAttributes { Browsable = false });

    private sealed class ProfileEntries
    {
        private readonly string _id;
        private readonly List<ConfigEntryBase> _editable = new();
        public ConfigEntry<string> DisplayName { get; }
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<AirbrakePath> AirbrakePath { get; }
        public ConfigEntry<bool> HasAfterburner { get; }
        public ConfigEntry<int> AfterburnerNozzleCount { get; }
        public ConfigEntry<float> AfterburnerStart { get; }
        public ConfigEntry<float> AfterburnerEnd { get; }
        public ConfigEntry<string> DryDetentPercentages { get; }
        public ConfigEntry<int> DryDetentHoldMilliseconds { get; }
        public ConfigEntry<bool> DetectEndpoints { get; }

        public ProfileEntries(ConfigFile config, string id, string displayName)
        {
            _id = id;
            var section = ProfileSectionPrefix + Uri.EscapeDataString(id);
            ConfigEntry<T> Bind<T>(string key, T defaultValue, string description, AcceptableValueBase? range = null, bool editable = true)
            {
                var entry = config.Bind(section, key, defaultValue, Hidden(description, range));
                if (editable)
                {
                    _editable.Add(entry);
                }
                return entry;
            }

            var defaults = CustomAirframeConfig.Disabled;
            DisplayName = Bind("DisplayName", displayName, "Last observed aircraft name.", editable: false);
            Enabled = Bind("Enabled", defaults.Enabled, "Enable this custom profile.");
            AirbrakePath = Bind("AirbrakePath", defaults.AirbrakePath, "Idle airbrake implementation.");
            HasAfterburner = Bind("HasAfterburner", defaults.HasAfterburner, "Whether this aircraft has afterburner.");
            AfterburnerNozzleCount = Bind("AfterburnerNozzleCount", defaults.AfterburnerNozzleCount,
                "Afterburner nozzle count.", new AcceptableValueRange<int>(1, 16));
            AfterburnerStart = Bind("AfterburnerStart", defaults.AfterburnerStart,
                "Throttle where afterburner begins.", new AcceptableValueRange<float>(0f, 1f));
            AfterburnerEnd = Bind("AfterburnerEnd", defaults.AfterburnerEnd,
                "Throttle where the afterburner stage ends.", new AcceptableValueRange<float>(0f, 1f));
            DryDetentPercentages = Bind("DryDetentPercentages", defaults.DryDetentPercentages,
                "Cockpit percentages, comma-separated.");
            DryDetentHoldMilliseconds = Bind("DryDetentHoldMilliseconds", defaults.DryDetentHoldMilliseconds,
                "Hold required to cross custom detents.", new AcceptableValueRange<int>(0, 2000));
            DetectEndpoints = Bind("DetectEndpoints", defaults.DetectEndpoints,
                "Find endpoint detents from the throttle gauge when no preset applies.");
        }

        public void Reset(Dictionary<ConfigEntryBase, string> editBuffers)
        {
            foreach (var entry in _editable)
            {
                entry.BoxedValue = entry.DefaultValue;
                editBuffers.Remove(entry);
            }
        }

        public CustomAirframeConfig Read() =>
            new(
                Enabled.Value,
                _id,
                AirbrakePath.Value,
                HasAfterburner.Value,
                AfterburnerNozzleCount.Value,
                AfterburnerStart.Value,
                AfterburnerEnd.Value,
                DryDetentPercentages.Value,
                DryDetentHoldMilliseconds.Value,
                DetectEndpoints.Value);
    }
}
