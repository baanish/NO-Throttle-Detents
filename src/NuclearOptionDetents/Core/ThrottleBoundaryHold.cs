using System;

namespace NuclearOptionDetents.Core;

public readonly record struct ThrottleBoundaryHoldResult(
    double EffectiveThrottle,
    double SimulatedThrottle,
    bool IdleHeld = false,
    bool AfterburnerHeld = false)
{
    public bool IsHeld => IdleHeld || AfterburnerHeld;
    public bool ShouldPinSimulatedThrottle => IsHeld;
}

public static class ThrottleBoundaryHold
{
    // A float-sized offset avoids equality-triggered consumers without a visible gap.
    public const double InwardOffset = 0.0001;
    private const double ParkedValueTolerance = 0.00005;

    /// <summary>Parks the public throttle and relative accumulator on the same side of the changeover.</summary>
    internal static ThrottleBoundaryHoldResult Apply(
        in DetentRuntimeInput input,
        EndpointDetentState idleState,
        EndpointDetentState afterburnerState,
        double idleBoundary,
        double afterburnerBoundary,
        double endpointEpsilon)
    {
        var requested = SimulatedThrottleMapping.ClampPublic(input.Throttle);
        if (!input.CanHold)
        {
            return new(requested, input.SimulatedThrottle);
        }

        var epsilon = Math.Max(0, endpointEpsilon);
        var idle = idleBoundary + InwardOffset;
        var dry = afterburnerBoundary - InwardOffset;
        if (input.IdleEnabled && idleState != EndpointDetentState.Unlocked &&
            requested <= idleBoundary + epsilon && PushesInto(input.Command, ThrottleCommand.Decrease, requested, idle))
        {
            var throttle = SimulatedThrottleMapping.ClampPublic(Math.Max(requested, idle));
            return new(throttle, SimulatedThrottleMapping.ToSimulated(throttle, input.ThrottleRange), IdleHeld: true);
        }

        if (input.AfterburnerEnabled && afterburnerState != EndpointDetentState.Unlocked &&
            requested >= afterburnerBoundary - epsilon && PushesInto(input.Command, ThrottleCommand.Increase, requested, dry))
        {
            var throttle = SimulatedThrottleMapping.ClampPublic(Math.Min(requested, dry));
            return new(throttle, SimulatedThrottleMapping.ToSimulated(throttle, input.ThrottleRange), AfterburnerHeld: true);
        }

        return new(requested, input.SimulatedThrottle);
    }

    private static bool PushesInto(ThrottleCommand command, ThrottleCommand toward, double requested, double parked) =>
        command == toward || command == ThrottleCommand.Neutral && Math.Abs(requested - parked) <= ParkedValueTolerance;
}
