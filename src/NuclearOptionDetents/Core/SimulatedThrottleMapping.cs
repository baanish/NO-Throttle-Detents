using System;

namespace NuclearOptionDetents.Core;

/// <summary>Range used to map vanilla's private throttle accumulator, selected from the player setting or a verified external integrator.</summary>
public enum SimulatedThrottleRange
{
    ZeroToOne = 0,
    NegativeOneToOne = 1,
}

/// <summary>The one place the public 0..1 throttle and vanilla's private accumulator are converted, so both ranges stay in sync.</summary>
public static class SimulatedThrottleMapping
{
    public static double ToPublic(double simulatedThrottle, SimulatedThrottleRange range) =>
        ClampPublic(range == SimulatedThrottleRange.NegativeOneToOne
            ? 0.5 * (simulatedThrottle + 1)
            : simulatedThrottle);

    public static double ToSimulated(double publicThrottle, SimulatedThrottleRange range)
    {
        var normalized = ClampPublic(publicThrottle);
        return range == SimulatedThrottleRange.NegativeOneToOne
            ? (normalized * 2) - 1
            : normalized;
    }

    // Vanilla's private accumulator can travel to -1 even when public throttle
    // uses the zero-to-one mapping and clamps that negative travel to idle.
    public static double ClampSimulated(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1, 1) : -1;

    public static double ClampPublic(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
