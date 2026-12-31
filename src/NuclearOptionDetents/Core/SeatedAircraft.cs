namespace NuclearOptionDetents.Core;

/// <summary>
/// What the mod knows about the aircraft the player sits in, and its running detents. Taking another seat makes a new
/// one, so nothing carries over between flights.
/// </summary>
internal sealed class SeatedAircraft
{
    public const int MaximumScans = 12;
    private const float SecondsBetweenScans = 0.25f;

    private readonly bool _hasPreset;
    private AircraftProfile _profile;
    private double[] _customFractions = [];
    private (double Start, double End)? _percentRange;
    private float _nextScan;

    public SeatedAircraft(string id, string name, bool collective, in AircraftProfile profile)
    {
        Id = id;
        Name = name;
        Systems = AirframePresetCatalog.Find(id);
        _hasPreset = Systems is not null;
        IsCollective = collective || Systems is { Collective: true };
        Detents = Restart(profile);
    }

    public string Id { get; }
    public string Name { get; }

    /// <summary>Flown with a collective, by its live controls or its preset. Gets no detents.</summary>
    public bool IsCollective { get; }

    /// <summary>What the aircraft should have: its preset, else its profile, else its throttle gauge. Null while unknown.</summary>
    public AirframeSystems? Systems { get; private set; }

    /// <summary>Replaced, which ends a hold in progress, whenever the layout or the profile changes.</summary>
    public ThrottleDetents Detents { get; private set; }

    public ThrottleFrame LastFrame { get; set; }

    /// <summary>How often the aircraft was searched for parts since seat entry or the last profile change.</summary>
    public int Scans { get; private set; }

    public int CustomDetentCount => _customFractions.Length;

    public bool IsSupported =>
        _hasPreset || Systems is { HasAirbrake: true } or { Afterburner: not null } || CustomDetentCount > 0;

    private DetentLayout Layout => Detents.Layout;

    /// <summary>Any change to the aircraft's profile starts over, except for what the gauge showed.</summary>
    public void UseProfile(in AircraftProfile profile, float time)
    {
        if (profile == _profile)
        {
            return;
        }

        if (!_hasPreset)
        {
            Systems = null;
        }

        Detents = Restart(profile);
        Scans = 0;
        _nextScan = time + SecondsBetweenScans;
    }

    /// <summary>
    /// Whether to search the aircraft now for parts that confirm its systems. Parts can load after the pilot, so a
    /// missing one is searched for again, for about three seconds.
    /// </summary>
    public bool BeginScan(float time)
    {
        var missing = Systems is { } systems
            ? systems.HasAirbrake && Layout.Idle is null || systems.Afterburner is not null && Layout.Afterburner is null
            : Id.Length > 0 && _profile.AllowsGaugeDetection;
        if (!missing || IsCollective || Scans >= MaximumScans || time < _nextScan)
        {
            return false;
        }

        Scans++;
        _nextScan = time + SecondsBetweenScans;
        return true;
    }

    /// <summary>The systems the throttle gauge declares count only when neither a preset nor the profile names any.</summary>
    public void UseGaugeSystems(AirframeSystems? systems) => Systems ??= systems;

    public void Confirm(double? idle, double? afterburner)
    {
        if ((idle, afterburner) != (Layout.Idle, Layout.Afterburner))
        {
            Detents = new(Layout with { Idle = idle, Afterburner = afterburner });
        }
    }

    /// <summary>The part of the throttle travel the gauge shows as 0 to 100%, or null without a gauge. Returns whether it changed.</summary>
    public bool UsePercentRange((double Start, double End)? range)
    {
        if (range == _percentRange)
        {
            return false;
        }

        _percentRange = range;
        Detents = new(Layout with { Custom = PlaceCustomDetents() });
        return true;
    }

    private ThrottleDetents Restart(in AircraftProfile profile)
    {
        _profile = profile;
        _customFractions = profile.ParseDryDetents();
        Systems ??= profile.Systems;
        return new(new DetentLayout(null, null, PlaceCustomDetents(), profile.DryDetentHoldMilliseconds / 1000.0));
    }

    private CustomDetent[] PlaceCustomDetents() =>
        _percentRange is { } range && !IsCollective ? DetentLayout.PlaceOnGauge(_customFractions, range) : [];
}
