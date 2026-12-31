using System.Globalization;
using BepInEx.Configuration;
using NuclearOptionDetents.Core;
using NuclearOptionDetents.Game;
using UnityEngine;

namespace NuclearOptionDetents.Config;

/// <summary>
/// One saved profile for every aircraft the mod has seen, in a config section of its own, and the F1 editor for them.
/// The selection in the editor only decides which profile is shown. In flight the seated aircraft's own profile counts.
/// </summary>
internal sealed class AircraftProfiles
{
    private const string EditorSection = "Custom Aircraft";
    private const float RowHeight = 22f;
    private const float ListHeight = 8 * (RowHeight + 2f);

    private readonly ConfigFile _config;
    private readonly ConfigEntry<string> _detected;
    private readonly ConfigEntry<string> _selected;
    private readonly Dictionary<string, Entries> _profiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the player typed into each field, which can be a value the entry does not accept yet.</summary>
    private readonly Dictionary<ConfigEntryBase, string> _typed = new();

    /// <summary>Scroll position of the open aircraft list, or null while it is closed.</summary>
    private Vector2? _listScroll;

    public AircraftProfiles(ConfigFile config)
    {
        _config = config;
        _detected = config.Bind(EditorSection, "DetectedAircraft", string.Empty,
            Hidden("Aircraft IDs found in the installed catalog or during seat entry."));
        foreach (var (id, name) in DetectedAircraftList.Parse(_detected.Value))
        {
            _profiles[id] = new Entries(config, id, name);
        }

        _selected = config.Bind(EditorSection, "SelectedAircraftId", string.Empty,
            ModConfig.Describe("Choose an installed aircraft, then edit only that aircraft's profile.", "Aircraft Profile", 100,
                drawer: _ => DrawEditor(), hideDefaultButton: true));
        SelectKnownAircraft();
    }

    public AircraftProfile Read(string id) => _profiles.TryGetValue(id, out var profile) ? profile.Read() : default;

    /// <summary>Lists the aircraft the player just entered and shows its profile.</summary>
    public void AddSeated(string id, string name)
    {
        Add(id, name);
        SaveDetected();
        _selected.Value = id.Trim();
    }

    /// <summary>Lists every aircraft installed in the game, including the ones other mods added.</summary>
    public void AddInstalled()
    {
        if (Encyclopedia.i?.aircraft is not { } installed)
        {
            return;
        }

        foreach (var definition in installed)
        {
            if (definition != null && !string.IsNullOrWhiteSpace(definition.jsonKey))
            {
                Add(definition.jsonKey, definition.unitName);
            }
        }

        SaveDetected();
        SelectKnownAircraft();
    }

    private void Add(string id, string? name)
    {
        id = id.Trim();
        name = string.IsNullOrWhiteSpace(name) ? id : name.Trim();
        if (!_profiles.TryGetValue(id, out var profile))
        {
            _profiles[id] = profile = new Entries(_config, id, name);
        }

        profile.Name.Value = name;
    }

    private void SelectKnownAircraft()
    {
        if (!_profiles.ContainsKey(_selected.Value))
        {
            _selected.Value = ByName().FirstOrDefault()?.Id ?? string.Empty;
        }
    }

    private IEnumerable<Entries> ByName() => _profiles.Values
        .OrderBy(profile => profile.Name.Value, StringComparer.OrdinalIgnoreCase)
        .ThenBy(profile => profile.Id, StringComparer.OrdinalIgnoreCase);

    private void SaveDetected() =>
        _detected.Value = DetectedAircraftList.Serialize(_profiles.Values.Select(profile => (profile.Id, profile.Name.Value)));

    private void DrawEditor()
    {
        if (_profiles.Count == 0)
        {
            GUILayout.Label("No aircraft found. Enter a flight once to retry.", GUILayout.ExpandWidth(true));
            return;
        }

        SelectKnownAircraft();
        GUILayout.BeginVertical();
        var arrow = _listScroll.HasValue ? "▲" : "▼";
        if (GUILayout.Button(
                new GUIContent($"{Label(_selected.Value, _profiles[_selected.Value])}  {arrow}", "Select a detected aircraft profile."),
                GUILayout.ExpandWidth(true)))
        {
            _listScroll = _listScroll.HasValue ? null : Vector2.zero;
            if (_listScroll.HasValue)
            {
                AddInstalled();
            }
        }

        if (_listScroll is { } scroll)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            _listScroll = GUILayout.BeginScrollView(scroll, false, true, GUILayout.Height(ListHeight));
            foreach (var profile in ByName())
            {
                if (GUILayout.Button(Label(profile.Id, profile), GUILayout.ExpandWidth(true), GUILayout.Height(RowHeight)))
                {
                    _selected.Value = profile.Id;
                    _listScroll = null;
                }
            }

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        DrawProfile(_profiles[_selected.Value]);
        GUILayout.EndVertical();
    }

    private static string Label(string id, Entries profile)
    {
        var seated = string.Equals(id, DetentController.Current?.AircraftId, StringComparison.OrdinalIgnoreCase);
        return $"{profile.Name.Value} ({id})" + (seated ? "  [CURRENT]" : string.Empty);
    }

    private void DrawProfile(Entries profile)
    {
        GUILayout.Space(4);
        GUILayout.BeginHorizontal();
        DrawToggle(profile.Enabled, "Enable profile", "Use these custom settings for this aircraft.");
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(
                new GUIContent("Reset profile", "Restore this aircraft's custom settings to their defaults."),
                GUILayout.Width(90)))
        {
            foreach (var entry in profile.Editable)
            {
                entry.BoxedValue = entry.DefaultValue;
                _typed.Remove(entry);
            }
        }

        GUILayout.EndHorizontal();
        DrawToggle(profile.DetectEndpoints, "Detect endpoints from gauge",
            "Use the throttle gauge to find airbrake and afterburner stops when no preset applies.");

        GUILayout.BeginHorizontal();
        GUILayout.Label(new GUIContent("Airbrake", "How idle airbrake is implemented."), GUILayout.Width(105));
        profile.Airbrake.Value = (AirbrakePath)GUILayout.SelectionGrid(
            (int)profile.Airbrake.Value, new[] { "None", "Component", "Split" }, 3, GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();

        DrawToggle(profile.HasAfterburner, "Has afterburner", "Validate an afterburner detent for this aircraft.");
        var enabled = GUI.enabled;
        GUI.enabled = enabled && profile.HasAfterburner.Value;
        DrawField(profile.NozzleCount, "Afterburner nozzles");
        DrawField(profile.AfterburnerStart, "Afterburner start");
        DrawField(profile.AfterburnerEnd, "Afterburner end");
        GUI.enabled = enabled;

        DrawField(profile.DryDetents, "Custom detents (%)");
        DrawField(profile.DryDetentHold, "Detent hold (ms)");
    }

    private static void DrawToggle(ConfigEntry<bool> entry, string label, string tooltip) =>
        entry.Value = GUILayout.Toggle(entry.Value, new GUIContent(label, tooltip));

    private void DrawField(ConfigEntryBase entry, string label)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(105));
        if (!_typed.TryGetValue(entry, out var text))
        {
            text = string.Format(CultureInfo.InvariantCulture, "{0:0.####}", entry.BoxedValue);
        }

        _typed[entry] = text = GUILayout.TextField(text, GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();

        switch (entry)
        {
            case ConfigEntry<int> number
                when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value):
                number.Value = value;
                break;
            case ConfigEntry<float> number
                when float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && float.IsFinite(value):
                number.Value = value;
                break;
            case ConfigEntry<string> line:
                line.Value = text;
                break;
        }
    }

    private static ConfigDescription Hidden(string description, AcceptableValueBase? range = null) =>
        new(description, range, new ConfigurationManagerAttributes { Browsable = false });

    /// <summary>One aircraft's section in the config file.</summary>
    private sealed class Entries
    {
        public Entries(ConfigFile config, string id, string name)
        {
            Id = id;
            var section = "Custom Aircraft Profile " + Uri.EscapeDataString(id);
            ConfigEntry<T> Bind<T>(string key, T defaultValue, string description, AcceptableValueBase? range = null)
            {
                var entry = config.Bind(section, key, defaultValue, Hidden(description, range));
                Editable.Add(entry);
                return entry;
            }

            Name = config.Bind(section, "DisplayName", name, Hidden("Last observed aircraft name."));
            Enabled = Bind("Enabled", false, "Enable this custom profile.");
            Airbrake = Bind("AirbrakePath", AirbrakePath.None, "Idle airbrake implementation.");
            HasAfterburner = Bind("HasAfterburner", false, "Whether this aircraft has afterburner.");
            NozzleCount = Bind("AfterburnerNozzleCount", 1, "Afterburner nozzle count.", new AcceptableValueRange<int>(1, 16));
            AfterburnerStart = Bind("AfterburnerStart", 0.9f, "Throttle where afterburner begins.", new AcceptableValueRange<float>(0f, 1f));
            AfterburnerEnd = Bind("AfterburnerEnd", 1f, "Throttle where the afterburner stage ends.", new AcceptableValueRange<float>(0f, 1f));
            DryDetents = Bind("DryDetentPercentages", string.Empty, "Cockpit percentages, comma-separated.");
            DryDetentHold = Bind("DryDetentHoldMilliseconds", 200, "Hold required to cross custom detents.", new AcceptableValueRange<int>(0, 2000));
            DetectEndpoints = Bind("DetectEndpoints", true, "Find endpoint detents from the throttle gauge when no preset applies.");
        }

        public string Id { get; }
        public ConfigEntry<string> Name { get; }
        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<AirbrakePath> Airbrake { get; }
        public ConfigEntry<bool> HasAfterburner { get; }
        public ConfigEntry<int> NozzleCount { get; }
        public ConfigEntry<float> AfterburnerStart { get; }
        public ConfigEntry<float> AfterburnerEnd { get; }
        public ConfigEntry<string> DryDetents { get; }
        public ConfigEntry<int> DryDetentHold { get; }
        public ConfigEntry<bool> DetectEndpoints { get; }

        /// <summary>Everything Reset profile restores, which leaves out the name.</summary>
        public List<ConfigEntryBase> Editable { get; } = new();

        public AircraftProfile Read() => new(
            Enabled.Value, Airbrake.Value, HasAfterburner.Value, NozzleCount.Value, AfterburnerStart.Value,
            AfterburnerEnd.Value, DryDetents.Value.Trim(), DryDetentHold.Value, DetectEndpoints.Value);
    }
}
