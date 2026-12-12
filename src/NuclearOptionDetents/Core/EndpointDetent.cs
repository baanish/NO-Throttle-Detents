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
    private HoldTimer _timer;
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
    public double ElapsedHoldSeconds => IsHolding ? _timer.Elapsed : 0;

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

    private bool Lower => _direction == DetentDirection.Lower;
    private ThrottleCommand Outward => Lower ? ThrottleCommand.Decrease : ThrottleCommand.Increase;
    private bool AtBoundary(double throttle, double epsilon) =>
        Lower ? throttle <= Boundary + epsilon : throttle >= Boundary - epsilon;

    internal double? Park(double requested, ThrottleCommand command, double epsilon)
    {
        if (IsUnlocked || !AtBoundary(requested, epsilon))
            return null;

        var park = DetentRuntime.Approach(Boundary, Outward);
        const double tolerance = 0.00005;
        var stillParked = command == ThrottleCommand.Neutral && Math.Abs(requested - park) <= tolerance;
        if (command != Outward && !stillParked)
            return null;

        return SimulatedThrottleMapping.ClampPublic(Lower ? Math.Max(requested, park) : Math.Min(requested, park));
    }

    /// <summary>Advance the state machine by one simulation observation.</summary>
    public EndpointDetentState Update(in EndpointDetentInput input)
    {
        if (!input.Enabled)
        {
            // Disabled detents are deliberately transparent to vanilla behavior.
            State = EndpointDetentState.Unlocked;
            _wasDisabled = true;
            return State;
        }

        if (_wasDisabled)
        {
            _wasDisabled = false;
            Reset();
        }

        if (IsUnlocked)
        {
            // Crossing back inward is always free. Relock only after the value itself
            // has cleared the boundary hysteresis, not merely on the first reverse input.
            var movedAway = Lower
                ? input.Throttle > Boundary + ResetHysteresis
                : input.Throttle < Boundary - ResetHysteresis;
            if (movedAway)
            {
                Reset();
            }

            return State;
        }

        var inward = Lower ? ThrottleCommand.Increase : ThrottleCommand.Decrease;
        if (input.Command == inward || !AtBoundary(input.Throttle, EndpointEpsilon) || input.CancelHold)
        {
            Reset();
            return State;
        }

        if (input.Command != Outward)
        {
            // Releasing a press shorter than the hold time at the stop is the first tap of a double tap.
            if (IsHolding)
            {
                _tapReleaseTime = _timer.Elapsed + 1e-12 < _holdDurationSeconds ? input.SimulationTime : double.NaN;
            }
            return State = EndpointDetentState.Locked;
        }

        if (IsLocked)
        {
            // Only the interval from release to the next press counts.
            var sinceRelease = input.SimulationTime - _tapReleaseTime;
            _tapReleaseTime = double.NaN;
            if (_doubleTapWindowSeconds > 0 && sinceRelease >= 0 && sinceRelease <= _doubleTapWindowSeconds + 1e-12)
                return State = EndpointDetentState.Unlocked;

            State = EndpointDetentState.Holding;
            _timer = new(input.SimulationTime);
        }
        else
        {
            _timer.Advance(input.SimulationTime);
        }

        // Simulation timestamps are commonly single-precision Unity values; the tiny
        // tolerance makes an exact configured dwell deterministic at its boundary.
        // A zero hold has no detent to wait at, so it releases even when holds do not.
        if ((_holdReleases || _holdDurationSeconds <= 0) && _timer.Elapsed + 1e-12 >= _holdDurationSeconds)
        {
            State = EndpointDetentState.Unlocked;
        }

        return State;
    }

    /// <summary>Clears a pending hold, an unlocked latch, and an armed double tap.</summary>
    public void Reset()
    {
        State = EndpointDetentState.Locked;
        _tapReleaseTime = double.NaN;
        _timer = default;
    }

    /// <summary>Clears a pending hold or an armed double tap, keeping an unlocked latch.</summary>
    public void CancelPendingHold()
    {
        if (IsHolding || !double.IsNaN(_tapReleaseTime))
        {
            Reset();
        }
    }
}
