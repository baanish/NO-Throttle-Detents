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

// Each hold has its own clock. A backwards step moves the baseline without subtracting progress.
internal struct HoldTimer(double start)
{
    private double _lastTime = start;
    public double Elapsed { get; private set; }

    public void Advance(double now)
    {
        var delta = now - _lastTime;
        _lastTime = now;
        if (delta > 0)
            Elapsed += delta;
    }
}

public sealed class EndpointDetent
{
    private const double ParkedValueTolerance = 0.00005;
    private readonly bool _lower;
    private double _holdDurationSeconds;
    private double _doubleTapWindowSeconds;
    private bool _holdReleases;
    private double _tapReleaseTime = double.NaN;
    private HoldTimer _hold;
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
        _lower = direction == DetentDirection.Lower;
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
    public double ElapsedHoldSeconds => IsHolding ? _hold.Elapsed : 0;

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

    private ThrottleCommand Outward => _lower ? ThrottleCommand.Decrease : ThrottleCommand.Increase;

    private bool AtBoundary(double throttle, double epsilon) =>
        _lower ? throttle <= Boundary + epsilon : throttle >= Boundary - epsilon;

    internal double? Park(double requested, ThrottleCommand command, double epsilon)
    {
        if (IsUnlocked || !AtBoundary(requested, epsilon))
            return null;

        var limit = _lower ? Boundary + DetentRuntime.InwardOffset : Boundary - DetentRuntime.InwardOffset;
        var alreadyParked = command == ThrottleCommand.Neutral && Math.Abs(requested - limit) <= ParkedValueTolerance;
        if (command != Outward && !alreadyParked)
            return null;

        return SimulatedThrottleMapping.ClampPublic(_lower ? Math.Max(requested, limit) : Math.Min(requested, limit));
    }

    public EndpointDetentState Update(in EndpointDetentInput input)
    {
        if (!input.Enabled)
        {
            _wasDisabled = true;
            return State = EndpointDetentState.Unlocked;
        }

        if (_wasDisabled)
        {
            _wasDisabled = false;
            Reset();
        }

        if (IsUnlocked)
        {
            // Reverse input alone cannot relock the latch.
            if (_lower ? input.Throttle > Boundary + ResetHysteresis : input.Throttle < Boundary - ResetHysteresis)
                Reset();
            return State;
        }

        var inward = _lower ? ThrottleCommand.Increase : ThrottleCommand.Decrease;
        if (input.Command == inward || !AtBoundary(input.Throttle, EndpointEpsilon) || input.CancelHold)
        {
            Reset();
            return State;
        }

        if (input.Command != Outward)
        {
            // Only the release frame arms the window. Further neutral frames leave it alone.
            if (IsHolding)
                _tapReleaseTime = _hold.Elapsed + 1e-12 < _holdDurationSeconds ? input.SimulationTime : double.NaN;
            return State = EndpointDetentState.Locked;
        }

        if (IsLocked)
        {
            var sinceRelease = input.SimulationTime - _tapReleaseTime;
            _tapReleaseTime = double.NaN;
            if (_doubleTapWindowSeconds > 0 && sinceRelease >= 0 && sinceRelease <= _doubleTapWindowSeconds + 1e-12)
                return State = EndpointDetentState.Unlocked;

            _hold = new HoldTimer(input.SimulationTime);
            State = EndpointDetentState.Holding;
        }
        else
        {
            _hold.Advance(input.SimulationTime);
        }

        // Zero dwell passes even in double-tap-only mode.
        if ((_holdReleases || _holdDurationSeconds <= 0) && _hold.Elapsed + 1e-12 >= _holdDurationSeconds)
            State = EndpointDetentState.Unlocked;
        return State;
    }

    /// <summary>Clears a pending hold, an unlocked latch, and an armed double tap.</summary>
    public void Reset()
    {
        State = EndpointDetentState.Locked;
        _tapReleaseTime = double.NaN;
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
