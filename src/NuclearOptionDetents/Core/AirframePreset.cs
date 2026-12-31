namespace NuclearOptionDetents.Core;

/// <summary>How an aircraft opens its airbrake at idle. The config file stores these names.</summary>
internal enum AirbrakePath
{
    None = 0,
    Component = 1,
    Split = 2,
}

/// <summary>The throttle range of one afterburner stage.</summary>
internal readonly record struct AfterburnerRange(float Start, float End)
{
    public bool Matches(AfterburnerRange other) =>
        Start < End && Math.Abs(Start - other.Start) <= 0.0005f && Math.Abs(End - other.End) <= 0.0005f;
}

/// <summary>An afterburner an aircraft should have.</summary>
/// <param name="Stop">Where the detent goes. A nozzle that starts earlier moves it down.</param>
/// <param name="NozzleCount">The exact number of nozzles, or null for any.</param>
/// <param name="Range">The range every nozzle must have, or null when they only have to agree with each other.</param>
internal sealed record ExpectedAfterburner(float Stop, int? NozzleCount = null, AfterburnerRange? Range = null)
{
    /// <summary>The detent's boundary, or null when any live nozzle does not fit. One list of stages per nozzle.</summary>
    public float? Confirm(IReadOnlyList<AfterburnerRange[]> nozzles)
    {
        var stages = nozzles.SelectMany(nozzle => nozzle).ToArray();
        if (stages.Length == 0 || nozzles.Any(nozzle => nozzle.Length == 0) || nozzles.Count != (NozzleCount ?? nozzles.Count) ||
            !stages.All(stage => stage.Matches(Range ?? stages[0])))
        {
            return null;
        }

        var start = stages.Min(stage => stage.Start);
        var usable = Range.HasValue || start > EndpointDetent.ParkOffset && stages.Max(stage => stage.End) <= 1f;
        return usable ? Math.Min(Stop, start) : null;
    }
}

/// <summary>
/// What an aircraft should have at the ends of its dry range, according to a preset, a player's profile or its throttle
/// gauge. An endpoint gets a detent only once the aircraft's live parts confirm it.
/// </summary>
/// <param name="AirbrakeComponent">An owned Airbrake component confirms the idle detent.</param>
/// <param name="SplitAirbrake">An owned control surface that splits open confirms the idle detent.</param>
internal sealed record AirframeSystems(
    bool AirbrakeComponent, bool SplitAirbrake, ExpectedAfterburner? Afterburner = null, bool Collective = false)
{
    public bool HasAirbrake => AirbrakeComponent || SplitAirbrake;

    public static AirframeSystems With(AirbrakePath airbrake, ExpectedAfterburner? afterburner = null) =>
        new(airbrake == AirbrakePath.Component, airbrake == AirbrakePath.Split, afterburner);

    /// <summary>The idle detent's boundary, or null when no live part fits.</summary>
    public float? ConfirmIdle(int airbrakes, int splitSurfaces) =>
        AirbrakeComponent && airbrakes > 0 || SplitAirbrake && splitSurfaces > 0 ? 0f : null;
}

/// <summary>The aircraft the mod knows, by UnitDefinition.jsonKey. docs/AIRFRAME-PRESETS.md records the evidence for each.</summary>
internal static class AirframePresetCatalog
{
    private static readonly AirframeSystems Neither = AirframeSystems.With(AirbrakePath.None);
    private static readonly AirframeSystems Collective = Neither with { Collective = true };
    private static readonly AirframeSystems ComponentAirbrake = AirframeSystems.With(AirbrakePath.Component);
    private static readonly AirframeSystems SplitAirbrake = AirframeSystems.With(AirbrakePath.Split);

    // The game emits some keys with different casing at runtime.
    private static readonly Dictionary<string, AirframeSystems> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1509_palafighter1"] = ComponentAirbrake with { Afterburner = Nozzles(1) }, // KR-33 Agni
        ["AttackHelo1"] = Collective, // SAH-46 Chicane
        ["Aryx_CargoPlane1"] = SplitAirbrake, // MC-260 Chimera
        ["Aryx_F16M_KingViper"] = ComponentAirbrake with { Afterburner = Nozzles(1) }, // F-16M King Viper
        // F-22E Strike Raptor. Stops at the HUD's military power limit, below where its nozzles start.
        ["Aryx_F22E_StrikeRaptor"] = ComponentAirbrake with { Afterburner = Nozzles(2, start: 0.95f) with { Stop = 0.9f } },
        ["Aryx_Interceptor1"] = ComponentAirbrake with { Afterburner = Nozzles(2) }, // FS-41 Eclipse
        ["Aryx_LightFighter1"] = ComponentAirbrake with { Afterburner = Nozzles(2) }, // F-99 Shrike
        ["Aryx_PropAttacker1"] = SplitAirbrake, // OA-27 Cavalier
        ["baanish_centurion"] = SplitAirbrake, // MRB-100 Centurion
        ["baanish_icarus"] = ComponentAirbrake with { Afterburner = Nozzles(1) }, // F-204 Icarus II
        ["CAS1"] = SplitAirbrake, // A-19 Brawler
        ["COIN"] = Neither, // CI-22 Cricket
        ["Darkreach"] = SplitAirbrake, // SFB-81 Darkreach
        ["EW1"] = Neither, // EW-25 Medusa
        ["FastBomber1"] = SplitAirbrake with { Afterburner = Nozzles(4) }, // Alkyon AB-4
        ["Multirole1"] = SplitAirbrake with { Afterburner = Nozzles(2) }, // KR-67 Ifrit
        ["P_Trisurface1"] = SplitAirbrake with { Afterburner = Nozzles(2) }, // FS-3 Ternion
        ["PB22Trident"] = SplitAirbrake with { Afterburner = Nozzles(2) }, // PB-22 Trident
        ["QuadVTOL1"] = Collective, // VL-49 Tarantula
        ["Fighter1"] = ComponentAirbrake with { Afterburner = Nozzles(1) }, // FS-12 Revoker
        ["SmallFighter1"] = ComponentAirbrake with { Afterburner = Nozzles(1) }, // FS-20 Vortex
        ["trainer"] = ComponentAirbrake, // T/A-30 Compass
        ["UtilityHelo1"] = Collective, // UH-90 Ibis
        ["VTOLTrainer1"] = ComponentAirbrake, // VT-7 Vagrant
    };

    public static AirframeSystems? Find(string id) => Presets.GetValueOrDefault(id);

    private static ExpectedAfterburner Nozzles(int count, float start = 0.9f) => new(start, count, new(start, 1f));
}
