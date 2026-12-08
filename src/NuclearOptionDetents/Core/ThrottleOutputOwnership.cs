using System;

namespace NuclearOptionDetents.Core;

/// <summary>Detects when another patch is actively publishing throttle outside vanilla's relative accumulator.</summary>
public static class ThrottleOutputOwnership
{
    private const double AlignmentTolerance = 0.001;

    public static bool IsForeignControlActive(
        bool foreignThrottlePatchPresent,
        double publicThrottle,
        double simulatedThrottle,
        SimulatedThrottleRange range,
        bool invertOutput = false)
    {
        if (!foreignThrottlePatchPresent || !double.IsFinite(publicThrottle) || !double.IsFinite(simulatedThrottle))
        {
            return false;
        }

        var expected = SimulatedThrottleMapping.ToPublic(simulatedThrottle, range);
        return Math.Abs(publicThrottle - (invertOutput ? 1 - expected : expected)) > AlignmentTolerance;
    }
}
