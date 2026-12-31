using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Game;

/// <summary>Reads what an aircraft has: its throttle gauge and its live parts. Changes nothing.</summary>
internal static class AircraftParts
{
    public static Airbrake[] Airbrakes(Aircraft aircraft) =>
        Find<Airbrake>(airbrake => airbrake.aircraft == aircraft || airbrake.attachedAircraft == aircraft);

    public static ControlSurface[] SplitSurfaces(Aircraft aircraft) =>
        Find<ControlSurface>(surface => surface.aircraft == aircraft && surface.maxSplit > 0f);

    public static JetNozzle[] Nozzles(Aircraft aircraft) => Find<JetNozzle>(nozzle => nozzle.aircraft == aircraft);

    public static AfterburnerRange[] AfterburnerRanges(JetNozzle nozzle) => (nozzle.afterburners ?? [])
        .Where(stage => stage is not null)
        .Select(stage => new AfterburnerRange(stage.throttleStart, stage.throttleEnd))
        .ToArray();

    /// <summary>The systems the gauge declares on a fixed-wing aircraft, or null when there is no gauge to read.</summary>
    public static AirframeSystems? ReadGaugeSystems(Aircraft aircraft)
    {
        var parameters = aircraft.GetAircraftParameters();
        var extras = parameters.takeoffDistance > 0f ? parameters.HUDExtras : null;
        var gauge = extras != null ? extras.GetComponentInChildren<ThrottleGauge>(true) : null;
        if (gauge == null)
        {
            return null;
        }

        // The gauge's last region is the afterburner's.
        var region = gauge.afterburner ? gauge.throttleRegions?.LastOrDefault() : null;
        var usable = region is not null && region.start > EndpointDetent.ParkOffset && region.start < region.end && region.end <= 1f;
        return new AirframeSystems(gauge.airbrake, gauge.airbrake, usable ? new ExpectedAfterburner(region!.start) : null);
    }

    /// <summary>The part of the throttle travel the gauge shows as 0 to 100% dry thrust, or null when it shows none.</summary>
    public static (double Start, double End)? ReadPercentRange(ThrottleGauge gauge)
    {
        // A gauge without regions, such as the C-75's, shows the whole travel.
        if (gauge.throttleRegions is { Length: 0 })
        {
            return (0, 1);
        }

        var region = gauge.throttleRegions?.FirstOrDefault(region =>
            region is { showPercent: true, start: <= 0.5f, end: >= 0.5f } && region.end > region.start);
        return region is null ? null : (Math.Max(0, region.start), Math.Min(1, region.end));
    }

    // The game can unparent a part, so its owner field counts and not its place in the hierarchy.
    private static T[] Find<T>(Func<T, bool> isOwned) where T : UnityEngine.Object =>
        Resources.FindObjectsOfTypeAll<T>().Where(isOwned).ToArray();
}
