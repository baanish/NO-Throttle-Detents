using System;

namespace NuclearOptionDetents.Core;

/// <summary>
/// Scales vanilla's relative-throttle integration on detented aircraft. Vanilla steps its private
/// accumulator by deltaTime toward the axis direction each frame; this recomputes that step with a
/// multiplied deltaTime, and only when it can prove vanilla just took the step it expected.
/// </summary>
public static class RelativeThrottleSensitivity
{
    // Slack for the float accumulator round-tripping through double arithmetic.
    private const double ObservationTolerance = 0.0001;

    public static bool ShouldApply(
        bool enabled,
        bool relativeThrottleMode,
        bool detentedAircraft,
        bool controlsEnabled,
        bool paused,
        bool axisModifierHeld,
        bool externalIntegratorActive,
        bool hasPreviousValue) =>
        enabled && relativeThrottleMode && detentedAircraft && controlsEnabled &&
        !paused && !axisModifierHeld && !externalIntegratorActive && hasPreviousValue;

    public static double Apply(
        double previousSimulatedThrottle,
        double observedSimulatedThrottle,
        double rawThrottle,
        double deltaTime,
        double multiplier,
        bool enabled)
    {
        if (!enabled || multiplier == 1 ||
            !double.IsFinite(previousSimulatedThrottle) || !double.IsFinite(observedSimulatedThrottle) ||
            !double.IsFinite(rawThrottle) || !double.IsFinite(deltaTime) || deltaTime <= 0 ||
            !double.IsFinite(multiplier) || multiplier <= 0 ||
            Math.Abs(rawThrottle) <= ThrottleCommands.VanillaInputDeadzone)
        {
            return observedSimulatedThrottle;
        }

        var delta = Math.Sign(rawThrottle) - previousSimulatedThrottle;
        var expectedObserved = previousSimulatedThrottle + Math.Clamp(delta, -deltaTime, deltaTime);
        if (Math.Abs(observedSimulatedThrottle - expectedObserved) > ObservationTolerance)
        {
            return observedSimulatedThrottle;
        }

        var step = deltaTime * multiplier;
        return SimulatedThrottleMapping.ClampSimulated(previousSimulatedThrottle + Math.Clamp(delta, -step, step));
    }
}
