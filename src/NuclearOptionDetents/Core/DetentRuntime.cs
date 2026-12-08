using NuclearOptionDetents.Config;

namespace NuclearOptionDetents.Core;

/// <summary>One local-player throttle observation consumed by the dry and endpoint detents.</summary>
public readonly record struct DetentRuntimeInput(
    double SimulationTime,
    double Throttle,
    ThrottleCommand Command,
    bool MasterEnabled = true,
    bool IdleEnabled = true,
    bool AfterburnerEnabled = true,
    bool ControlsEnabled = true,
    bool Paused = false,
    bool AxisModifierHeld = false,
    bool RelativeThrottleMode = true,
    bool SuspendState = false,
    double SimulatedThrottle = 0,
    SimulatedThrottleRange ThrottleRange = SimulatedThrottleRange.NegativeOneToOne)
{
    internal bool IsBypassed => !MasterEnabled || !RelativeThrottleMode;
    internal bool CanHold => !IsBypassed && ControlsEnabled && !Paused && !AxisModifierHeld && !SuspendState;
}

/// <summary>Read-only result of one coordinated detent update.</summary>
public readonly record struct DetentRuntimeSnapshot(
    bool IsBypassed,
    EndpointDetentState IdleState,
    double IdleElapsedSeconds,
    EndpointDetentState AfterburnerState,
    double AfterburnerElapsedSeconds,
    double EffectiveThrottle = 0,
    double SimulatedThrottle = 0,
    bool IdleHeld = false,
    bool AfterburnerHeld = false)
{
    public bool IsHeld => IdleHeld || AfterburnerHeld;
}

/// <summary>
/// Pure coordination for the independent lower and upper endpoint detents.
/// The caller remains responsible for scoping input and gates to the local aircraft.
/// </summary>
public sealed class DetentRuntime
{
    // A float-sized offset avoids equality-triggered consumers without a visible gap.
    public const double InwardOffset = 0.0001;
    private const double ParkedValueTolerance = 0.00005;
    private DetentRuntimeSnapshot _snapshot;

    public DetentRuntime(
        double idleHoldMilliseconds = 200,
        double afterburnerHoldMilliseconds = 200,
        double endpointEpsilon = 0.001,
        double resetHysteresis = 0.02,
        double idleBoundary = 0,
        double afterburnerBoundary = 1,
        double idleDoubleTapMilliseconds = 0,
        double afterburnerDoubleTapMilliseconds = 0,
        bool idleHoldReleases = true,
        bool afterburnerHoldReleases = true)
    {
        IdleDetent = new EndpointDetent(DetentDirection.Lower, 0, idleBoundary);
        AfterburnerDetent = new EndpointDetent(DetentDirection.Upper, 0, afterburnerBoundary);
        Reconfigure(
            idleHoldMilliseconds,
            afterburnerHoldMilliseconds,
            endpointEpsilon,
            resetHysteresis,
            idleDoubleTapMilliseconds,
            afterburnerDoubleTapMilliseconds,
            idleHoldReleases,
            afterburnerHoldReleases);
        _snapshot = CreateSnapshot(bypassed: true);
    }

    internal DetentRuntime(in EffectiveSettings settings, double idleBoundary = 0, double afterburnerBoundary = 1)
        : this(
            settings.IdleHoldMilliseconds,
            settings.AfterburnerHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis,
            idleBoundary,
            afterburnerBoundary,
            settings.IdleDoubleTapMilliseconds,
            settings.AfterburnerDoubleTapMilliseconds,
            settings.IdleHoldReleases,
            settings.AfterburnerHoldReleases)
    {
    }

    public EndpointDetent IdleDetent { get; }
    public EndpointDetent AfterburnerDetent { get; }
    public DetentRuntimeSnapshot Snapshot => _snapshot;

    /// <summary>Reset state when the local aircraft/control object or scene changes.</summary>
    public void ResetLifecycle()
    {
        IdleDetent.Reset();
        AfterburnerDetent.Reset();
        _snapshot = CreateSnapshot(bypassed: true);
    }

    public DetentRuntimeSnapshot Update(in DetentRuntimeInput input)
    {
        var bypassed = input.IsBypassed;
        if (!input.SuspendState || bypassed)
        {
            var command = input.AxisModifierHeld ? ThrottleCommand.Neutral : input.Command;
            IdleDetent.Update(new EndpointDetentInput(input.SimulationTime, input.Throttle, command,
                input.ControlsEnabled, input.Paused, input.AxisModifierHeld, !bypassed && input.IdleEnabled));
            AfterburnerDetent.Update(new EndpointDetentInput(input.SimulationTime, input.Throttle, command,
                input.ControlsEnabled, input.Paused, input.AxisModifierHeld, !bypassed && input.AfterburnerEnabled));
        }

        var requested = SimulatedThrottleMapping.ClampPublic(input.Throttle);
        var effectiveThrottle = requested;
        var simulatedThrottle = input.SimulatedThrottle;
        var idleHeld = false;
        var afterburnerHeld = false;
        if (input.CanHold)
        {
            var epsilon = IdleDetent.EndpointEpsilon;
            var idlePark = IdleDetent.Boundary + InwardOffset;
            var dryPark = AfterburnerDetent.Boundary - InwardOffset;
            if (input.IdleEnabled && IdleDetent.State != EndpointDetentState.Unlocked &&
                requested <= IdleDetent.Boundary + epsilon &&
                PushesInto(input.Command, ThrottleCommand.Decrease, requested, idlePark))
            {
                effectiveThrottle = SimulatedThrottleMapping.ClampPublic(Math.Max(requested, idlePark));
                simulatedThrottle = SimulatedThrottleMapping.ToSimulated(effectiveThrottle, input.ThrottleRange);
                idleHeld = true;
            }
            else if (input.AfterburnerEnabled && AfterburnerDetent.State != EndpointDetentState.Unlocked &&
                     requested >= AfterburnerDetent.Boundary - epsilon &&
                     PushesInto(input.Command, ThrottleCommand.Increase, requested, dryPark))
            {
                effectiveThrottle = SimulatedThrottleMapping.ClampPublic(Math.Min(requested, dryPark));
                simulatedThrottle = SimulatedThrottleMapping.ToSimulated(effectiveThrottle, input.ThrottleRange);
                afterburnerHeld = true;
            }
        }

        return _snapshot = CreateSnapshot(bypassed, effectiveThrottle, simulatedThrottle, idleHeld, afterburnerHeld);
    }

    public void CancelPendingHolds()
    {
        IdleDetent.CancelPendingHold();
        AfterburnerDetent.CancelPendingHold();
        _snapshot = CreateSnapshot(_snapshot.IsBypassed);
    }

    internal void Reconfigure(in EffectiveSettings settings) =>
        Reconfigure(
            settings.IdleHoldMilliseconds,
            settings.AfterburnerHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis,
            settings.IdleDoubleTapMilliseconds,
            settings.AfterburnerDoubleTapMilliseconds,
            settings.IdleHoldReleases,
            settings.AfterburnerHoldReleases);

    /// <summary>Updates live timing settings without replacing endpoint state.</summary>
    public void Reconfigure(
        double idleHoldMilliseconds,
        double afterburnerHoldMilliseconds,
        double endpointEpsilon,
        double resetHysteresis,
        double idleDoubleTapMilliseconds = 0,
        double afterburnerDoubleTapMilliseconds = 0,
        bool idleHoldReleases = true,
        bool afterburnerHoldReleases = true)
    {
        IdleDetent.Reconfigure(
            Math.Max(0, idleHoldMilliseconds) / 1000.0,
            endpointEpsilon,
            resetHysteresis,
            Math.Max(0, idleDoubleTapMilliseconds) / 1000.0,
            idleHoldReleases);
        AfterburnerDetent.Reconfigure(
            Math.Max(0, afterburnerHoldMilliseconds) / 1000.0,
            endpointEpsilon,
            resetHysteresis,
            Math.Max(0, afterburnerDoubleTapMilliseconds) / 1000.0,
            afterburnerHoldReleases);
    }

    private DetentRuntimeSnapshot CreateSnapshot(
        bool bypassed,
        double effectiveThrottle = 0,
        double simulatedThrottle = 0,
        bool idleHeld = false,
        bool afterburnerHeld = false) =>
        new(bypassed, IdleDetent.State, IdleDetent.ElapsedHoldSeconds,
            AfterburnerDetent.State, AfterburnerDetent.ElapsedHoldSeconds,
            effectiveThrottle, simulatedThrottle, idleHeld, afterburnerHeld);

    private static bool PushesInto(ThrottleCommand command, ThrottleCommand toward, double requested, double parked) =>
        command == toward || command == ThrottleCommand.Neutral && Math.Abs(requested - parked) <= ParkedValueTolerance;
}
