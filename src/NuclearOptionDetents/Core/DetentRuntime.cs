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
    internal bool CancelHold => !ControlsEnabled || Paused || AxisModifierHeld;
    internal bool CanHold => !IsBypassed && !CancelHold && !SuspendState;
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
    public DetentRuntimeSnapshot Snapshot { get; private set; }

    internal static int Direction(ThrottleCommand command) => command switch
    {
        ThrottleCommand.Increase => 1,
        ThrottleCommand.Decrease => -1,
        _ => 0,
    };

    internal static double Approach(double boundary, ThrottleCommand command, double margin = 0) =>
        boundary - Direction(command) * (margin + InwardOffset);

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
        : this((idleBoundary, afterburnerBoundary))
    {
        Reconfigure(idleHoldMilliseconds, afterburnerHoldMilliseconds, endpointEpsilon, resetHysteresis,
            idleDoubleTapMilliseconds, afterburnerDoubleTapMilliseconds, idleHoldReleases, afterburnerHoldReleases);
    }

    internal DetentRuntime(in EffectiveSettings settings, double idleBoundary = 0, double afterburnerBoundary = 1)
        : this((idleBoundary, afterburnerBoundary))
    {
        Reconfigure(settings);
    }

    private DetentRuntime((double Idle, double Afterburner) boundaries)
    {
        IdleDetent = new EndpointDetent(DetentDirection.Lower, 0, boundaries.Idle);
        AfterburnerDetent = new EndpointDetent(DetentDirection.Upper, 0, boundaries.Afterburner);
        Snapshot = CreateSnapshot(bypassed: true);
    }

    public EndpointDetent IdleDetent { get; }
    public EndpointDetent AfterburnerDetent { get; }

    /// <summary>Reset state when the local aircraft/control object or scene changes.</summary>
    public void ResetLifecycle()
    {
        IdleDetent.Reset();
        AfterburnerDetent.Reset();
        Snapshot = CreateSnapshot(bypassed: true);
    }

    internal DetentRuntimeSnapshot Update(in DetentRuntimeInput input, in InteriorDetentSnapshot interior) =>
        Update(interior.IsHeld ? input with
        {
            Throttle = (float)interior.EffectiveThrottle,
            SimulatedThrottle = interior.SimulatedThrottle,
            SuspendState = true,
        } : input);

    public DetentRuntimeSnapshot Update(in DetentRuntimeInput input)
    {
        var bypassed = input.IsBypassed;
        var requested = SimulatedThrottleMapping.ClampPublic(input.Throttle);
        if (input.SuspendState && !bypassed)
        {
            return Snapshot = CreateSnapshot(bypassed: false, requested, input.SimulatedThrottle);
        }

        var frame = new EndpointDetentInput(input.SimulationTime, input.Throttle, input.Command, input.CancelHold);
        IdleDetent.Update(frame with { Enabled = !bypassed && input.IdleEnabled });
        AfterburnerDetent.Update(frame with { Enabled = !bypassed && input.AfterburnerEnabled });

        if (input.CanHold)
        {
            var epsilon = IdleDetent.EndpointEpsilon;
            var idle = IdleDetent.Park(requested, input.Command, epsilon);
            var park = idle ?? AfterburnerDetent.Park(requested, input.Command, epsilon);
            if (park is double parked)
            {
                return Snapshot = CreateSnapshot(false, parked, SimulatedThrottleMapping.ToSimulated(parked, input.ThrottleRange),
                    idleHeld: idle.HasValue, afterburnerHeld: !idle.HasValue);
            }
        }

        return Snapshot = CreateSnapshot(bypassed, requested, input.SimulatedThrottle);
    }

    public void CancelPendingHolds()
    {
        IdleDetent.CancelPendingHold();
        AfterburnerDetent.CancelPendingHold();
        Snapshot = CreateSnapshot(Snapshot.IsBypassed);
    }

    internal void Reconfigure(in EffectiveSettings settings) =>
        Reconfigure(settings.IdleHoldMilliseconds, settings.AfterburnerHoldMilliseconds,
            settings.EndpointEpsilon, settings.ResetHysteresis,
            settings.IdleDoubleTapMilliseconds, settings.AfterburnerDoubleTapMilliseconds,
            settings.IdleHoldReleases, settings.AfterburnerHoldReleases);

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
        IdleDetent.Reconfigure(idleHoldMilliseconds / 1000, endpointEpsilon, resetHysteresis,
            idleDoubleTapMilliseconds / 1000, idleHoldReleases);
        AfterburnerDetent.Reconfigure(afterburnerHoldMilliseconds / 1000, endpointEpsilon, resetHysteresis,
            afterburnerDoubleTapMilliseconds / 1000, afterburnerHoldReleases);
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
}

internal struct HoldTimer
{
    private double _lastTime;
    public double Elapsed { get; private set; }

    public HoldTimer(double now) => _lastTime = now;

    public void Advance(double now)
    {
        var delta = now - _lastTime;
        _lastTime = now;
        if (delta > 0)
            Elapsed += delta;
    }
}
