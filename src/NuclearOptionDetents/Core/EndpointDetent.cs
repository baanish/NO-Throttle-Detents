using System;

namespace NuclearOptionDetents.Core;

public enum DetentDirection
{
    Lower = 0,
    Upper = 1,
}

public enum EndpointDetentState
{
    Locked = 0,
    Holding = 1,
    Unlocked = 2,
}

/// <summary>Inputs to one endpoint detent. Time is simulation time, in seconds.</summary>
public readonly record struct EndpointDetentInput(
    double SimulationTime,
    double Throttle,
    ThrottleCommand Command,
    bool ControlsEnabled = true,
    bool Paused = false,
    bool CancelHold = false,
    bool Enabled = true);

/// <summary>
/// Pure state machine for one virtual endpoint detent.
/// The dwell is accumulated from elapsed simulation time, never from update count.
/// </summary>
public sealed class EndpointDetent
{
    private readonly DetentDirection _direction;
    private double _holdDurationSeconds;
    private double _doubleTapWindowSeconds;
    private bool _holdReleases;
    private double _tapReleaseTime = double.NaN;
    private double _elapsedSeconds;
    private double _lastSimulationTime;
    private bool _wasDisabled;

    public EndpointDetent(
        DetentDirection direction,
        double holdDurationSeconds,
        double boundary,
        double endpointEpsilon = 0.001,
        double resetHysteresis = 0.02,
        double doubleTapWindowSeconds = 0,
        bool holdReleases = true)
    {
        _direction = direction;
        Boundary = boundary;
        Reconfigure(holdDurationSeconds, endpointEpsilon, resetHysteresis, doubleTapWindowSeconds, holdReleases);
    }

    public double Boundary { get; }
    public double EndpointEpsilon { get; private set; }
    public double ResetHysteresis { get; private set; }
    public EndpointDetentState State { get; private set; } = EndpointDetentState.Locked;
    public bool IsLocked => State == EndpointDetentState.Locked;
    public bool IsHolding => State == EndpointDetentState.Holding;
    public bool IsUnlocked => State == EndpointDetentState.Unlocked;
    public double ElapsedHoldSeconds => State == EndpointDetentState.Holding ? _elapsedSeconds : 0;

    /// <summary>Updates live timing settings without changing the endpoint state.</summary>
    public void Reconfigure(
        double holdDurationSeconds,
        double endpointEpsilon,
        double resetHysteresis,
        double doubleTapWindowSeconds = 0,
        bool holdReleases = true)
    {
        _holdDurationSeconds = Math.Max(0, holdDurationSeconds);
        _doubleTapWindowSeconds = Math.Max(0, doubleTapWindowSeconds);
        _holdReleases = holdReleases;
        EndpointEpsilon = Math.Max(0, endpointEpsilon);
        ResetHysteresis = Math.Max(EndpointEpsilon, resetHysteresis);
    }

    /// <summary>Advance the state machine by one simulation observation.</summary>
    public EndpointDetentState Update(in EndpointDetentInput input)
    {
        if (!input.Enabled)
        {
            // Disabled detents are deliberately transparent to vanilla behavior.
            State = EndpointDetentState.Unlocked;
            _elapsedSeconds = 0;
            _wasDisabled = true;
            return State;
        }

        if (_wasDisabled)
        {
            _wasDisabled = false;
            Reset();
        }

        var lower = _direction == DetentDirection.Lower;
        var atEndpoint = lower ? input.Throttle <= Boundary + EndpointEpsilon : input.Throttle >= Boundary - EndpointEpsilon;
        var movedAway = lower ? input.Throttle > Boundary + ResetHysteresis : input.Throttle < Boundary - ResetHysteresis;
        var outward = lower ? ThrottleCommand.Decrease : ThrottleCommand.Increase;
        var inward = lower ? ThrottleCommand.Increase : ThrottleCommand.Decrease;

        if (State == EndpointDetentState.Unlocked)
        {
            // Crossing back inward is always free. Relock only after the value itself
            // has cleared the boundary hysteresis, not merely on the first reverse input.
            if (movedAway)
            {
                Reset();
            }

            return State;
        }

        if (movedAway || input.Command == inward || !atEndpoint || !input.ControlsEnabled || input.Paused || input.CancelHold)
        {
            Reset();
            return State;
        }

        if (input.Command != outward)
        {
            // Releasing a press shorter than the hold time at the stop is the first tap of a double tap.
            var tapReleaseTime = State != EndpointDetentState.Holding ? _tapReleaseTime
                : _elapsedSeconds + 1e-12 < _holdDurationSeconds ? input.SimulationTime
                : double.NaN;
            Reset();
            _tapReleaseTime = tapReleaseTime;
            return State;
        }

        if (State == EndpointDetentState.Locked)
        {
            // The window runs from the first tap's release to the second press, so it does not depend on
            // how long the first tap was held.
            var sinceTapRelease = input.SimulationTime - _tapReleaseTime;
            var doubleTap = _doubleTapWindowSeconds > 0 &&
                            sinceTapRelease >= 0 &&
                            sinceTapRelease <= _doubleTapWindowSeconds + 1e-12;
            _tapReleaseTime = double.NaN;
            if (doubleTap)
            {
                State = EndpointDetentState.Unlocked;
                _elapsedSeconds = 0;
                return State;
            }

            State = EndpointDetentState.Holding;
            _elapsedSeconds = 0;
        }
        else
        {
            var delta = input.SimulationTime - _lastSimulationTime;
            if (delta > 0)
            {
                _elapsedSeconds += delta;
            }
        }
        _lastSimulationTime = input.SimulationTime;

        // Simulation timestamps are commonly single-precision Unity values; the tiny
        // tolerance makes an exact configured dwell deterministic at its boundary.
        // A zero hold has no detent to wait at, so it releases even when holds do not.
        if ((_holdReleases || _holdDurationSeconds <= 0) && _elapsedSeconds + 1e-12 >= _holdDurationSeconds)
        {
            State = EndpointDetentState.Unlocked;
            _elapsedSeconds = 0;
        }

        return State;
    }

    /// <summary>Clears a pending hold, an unlocked latch, and an armed double tap.</summary>
    public void Reset()
    {
        State = EndpointDetentState.Locked;
        _tapReleaseTime = double.NaN;
        _elapsedSeconds = 0;
    }

    /// <summary>Clears a pending hold or an armed double tap, keeping an unlocked latch.</summary>
    public void CancelPendingHold()
    {
        if (State == EndpointDetentState.Holding || !double.IsNaN(_tapReleaseTime))
        {
            Reset();
        }
    }
}
