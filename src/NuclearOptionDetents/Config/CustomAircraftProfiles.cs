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
        _detectedAircraft = config.Bind(EditorSection, "DetectedAircraft", string.Empty,
            Hidden("Aircraft IDs found in the installed catalog or during seat entry."));
        _catalog = new DetectedAircraftCatalog(_detectedAircraft.Value);
        foreach (var identity in _catalog.All)
        {
            _profiles.Add(identity.Id, BindProfile(identity.Id, identity.DisplayName));
        }

        _selectedAircraft = config.Bind(EditorSection, "SelectedAircraftId", string.Empty,
            ModConfig.Describe("Choose an installed aircraft, then edit only that aircraft's profile.",
                "Aircraft Profile", 100, customDrawer: DrawEditor, readOnly: null, hideDefaultButton: true));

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
            _selectorScroll = GUILayout.BeginScrollView(scroll, false, true, GUILayout.Height(SelectorHeight));
            foreach (var identity in _catalog.All)
            {
                if (GUILayout.Button(
                        AircraftLabel(identity.Id, identity.DisplayName),
                        GUILayout.ExpandWidth(true),
                        GUILayout.Height(SelectorRowHeight)))
                {
                    _selectedAircraft.Value = identity.Id;
                    _selectorScroll = null;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        if (_profiles.TryGetValue(_selectedAircraft.Value, out var profile))
        {
            profile.Draw();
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
            profile = BindProfile(id, _catalog.DisplayNameFor(id));
            _profiles.Add(id, profile);
        }
        if (!string.Equals(profile.DisplayName.Value, displayName, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(displayName))
        {
            profile.DisplayName.Value = displayName.Trim();
        }

        return changed;
    }

    private sealed record ProfileEntries(ConfigEntry<string> DisplayName, Func<CustomAirframeConfig> Read, Action Draw);

    private ProfileEntries BindProfile(string id, string displayName)
    {
        var section = ProfileSectionPrefix + Uri.EscapeDataString(id);
        var editable = new List<ConfigEntryBase>();
        ConfigEntry<T> Bind<T>(string key, T defaultValue, string description, AcceptableValueBase? range = null)
        {
            var entry = _config.Bind(section, key, defaultValue, Hidden(description, range));
            editable.Add(entry);
            return entry;
        }

        var defaults = CustomAirframeConfig.Disabled;
        var name = _config.Bind(section, "DisplayName", displayName, Hidden("Last observed aircraft name."));
        var enabled = Bind("Enabled", defaults.Enabled, "Enable this custom profile.");
        var airbrakePath = Bind("AirbrakePath", defaults.AirbrakePath, "Idle airbrake implementation.");
        var hasAfterburner = Bind("HasAfterburner", defaults.HasAfterburner, "Whether this aircraft has afterburner.");
        var afterburnerNozzleCount = Bind("AfterburnerNozzleCount", defaults.AfterburnerNozzleCount,
            "Afterburner nozzle count.", new AcceptableValueRange<int>(1, 16));
        var afterburnerStart = Bind("AfterburnerStart", defaults.AfterburnerStart,
            "Throttle where afterburner begins.", new AcceptableValueRange<float>(0f, 1f));
        var afterburnerEnd = Bind("AfterburnerEnd", defaults.AfterburnerEnd,
            "Throttle where the afterburner stage ends.", new AcceptableValueRange<float>(0f, 1f));
        var dryDetentPercentages = Bind("DryDetentPercentages", defaults.DryDetentPercentages,
            "Cockpit percentages, comma-separated.");
        var dryDetentHoldMilliseconds = Bind("DryDetentHoldMilliseconds", defaults.DryDetentHoldMilliseconds,
            "Hold required to cross custom detents.", new AcceptableValueRange<int>(0, 2000));
        var detectEndpoints = Bind("DetectEndpoints", defaults.DetectEndpoints,
            "Find endpoint detents from the throttle gauge when no preset applies.");

        CustomAirframeConfig Read() => new(enabled.Value, id, airbrakePath.Value, hasAfterburner.Value,
            afterburnerNozzleCount.Value, afterburnerStart.Value, afterburnerEnd.Value,
            dryDetentPercentages.Value, dryDetentHoldMilliseconds.Value, detectEndpoints.Value);

        void Draw()
        {
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            Toggle(enabled, "Enable profile", "Use these custom settings for this aircraft.");
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(
                    new GUIContent("Reset profile", "Restore this aircraft's custom settings to their defaults."),
                    GUILayout.Width(90)))
            {
                foreach (var entry in editable)
                {
                    entry.BoxedValue = entry.DefaultValue;
                    _editBuffers.Remove(entry);
                }
            }
            GUILayout.EndHorizontal();

            Toggle(detectEndpoints, "Detect endpoints from gauge",
                "Use the throttle gauge to find airbrake and afterburner stops when no preset applies.");

            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Airbrake", "How idle airbrake is implemented."), GUILayout.Width(105));
            airbrakePath.Value = (AirbrakePath)GUILayout.SelectionGrid(
                (int)airbrakePath.Value, new[] { "None", "Component", "Split" }, 3, GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            Toggle(hasAfterburner, "Has afterburner", "Validate an afterburner detent for this aircraft.");
            var controlsEnabled = GUI.enabled;
            GUI.enabled = controlsEnabled && hasAfterburner.Value;
            DrawInt("Afterburner nozzles", afterburnerNozzleCount);
            DrawFloat("Afterburner start", afterburnerStart);
            DrawFloat("Afterburner end", afterburnerEnd);
            GUI.enabled = controlsEnabled;

            dryDetentPercentages.Value = DrawField(
                dryDetentPercentages, "Custom detents (%)", dryDetentPercentages.Value);
            DrawInt("Detent hold (ms)", dryDetentHoldMilliseconds);
        }

        return new(name, Read, Draw);
    }

    private static void Toggle(ConfigEntry<bool> entry, string label, string tooltip) =>
        entry.Value = GUILayout.Toggle(entry.Value, new GUIContent(label, tooltip));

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
}
