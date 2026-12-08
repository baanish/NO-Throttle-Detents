using System;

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
    ThrottleBoundaryHoldResult BoundaryHold = default);

/// <summary>
/// Pure coordination for the independent lower and upper endpoint detents.
/// The caller remains responsible for scoping input and gates to the local aircraft.
/// </summary>
public sealed class DetentRuntime
{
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
        IdleDetent = new EndpointDetent(
            DetentDirection.Lower,
            Math.Max(0, idleHoldMilliseconds) / 1000.0,
            idleBoundary,
            endpointEpsilon,
            resetHysteresis,
            Math.Max(0, idleDoubleTapMilliseconds) / 1000.0,
            idleHoldReleases);
        AfterburnerDetent = new EndpointDetent(
            DetentDirection.Upper,
            Math.Max(0, afterburnerHoldMilliseconds) / 1000.0,
            afterburnerBoundary,
            endpointEpsilon,
            resetHysteresis,
            Math.Max(0, afterburnerDoubleTapMilliseconds) / 1000.0,
            afterburnerHoldReleases);
        _snapshot = CreateSnapshot(bypassed: true);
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

        return _snapshot = CreateSnapshot(bypassed, ThrottleBoundaryHold.Apply(input,
            IdleDetent.State, AfterburnerDetent.State, IdleDetent.Boundary, AfterburnerDetent.Boundary,
            IdleDetent.EndpointEpsilon));
    }

    public void CancelPendingHolds()
    {
        IdleDetent.CancelPendingHold();
        AfterburnerDetent.CancelPendingHold();
        _snapshot = CreateSnapshot(_snapshot.IsBypassed);
    }

    public void RetargetAfterburnerBoundary(double boundary) =>
        AfterburnerDetent.RetargetBoundary(boundary);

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

    private DetentRuntimeSnapshot CreateSnapshot(bool bypassed, ThrottleBoundaryHoldResult boundaryHold = default) =>
        new(bypassed, IdleDetent.State, IdleDetent.ElapsedHoldSeconds,
            AfterburnerDetent.State, AfterburnerDetent.ElapsedHoldSeconds, boundaryHold);
}
