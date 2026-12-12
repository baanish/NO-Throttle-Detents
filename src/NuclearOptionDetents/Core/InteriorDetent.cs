using System;
using System.Collections.Generic;

namespace NuclearOptionDetents.Core;

internal readonly record struct InteriorDetentSnapshot(
    bool IsHeld,
    EndpointDetentState State,
    double ElapsedHoldSeconds,
    double DryPercent,
    double EffectiveThrottle,
    double SimulatedThrottle);

/// <summary>Pure bidirectional state machine for user-defined detents on the cockpit's displayed throttle scale.</summary>
internal sealed class InteriorDetentRuntime
{
    private readonly (double Boundary, double Percent)[] _stops;
    private readonly bool[] _unlocked;
    private readonly double _displayStart;
    private readonly double _displayEnd;
    private readonly double _holdDurationSeconds;
    private double _crossingEpsilon;
    private double _resetHysteresis;
    private double? _lastThrottle;
    private bool _preserveApproachSide;
    private int _activeIndex = -1;
    private ThrottleCommand _activeCommand;
    private HoldTimer _hold;

    public InteriorDetentRuntime(
        IReadOnlyList<double> displayedFractions,
        double displayStart,
        double displayEnd,
        double holdMilliseconds,
        double crossingEpsilon,
        double resetHysteresis)
    {
        displayStart = SimulatedThrottleMapping.ClampPublic(displayStart);
        displayEnd = SimulatedThrottleMapping.ClampPublic(displayEnd);
        if (displayEnd < displayStart)
        {
            (displayStart, displayEnd) = (displayEnd, displayStart);
        }

        _displayStart = displayStart;
        _displayEnd = displayEnd;
        _holdDurationSeconds = Math.Max(0, holdMilliseconds) / 1000.0;
        Reconfigure(crossingEpsilon, resetHysteresis);
        _stops = new (double, double)[displayedFractions.Count];
        _unlocked = new bool[displayedFractions.Count];
        for (var index = 0; index < displayedFractions.Count; index++)
        {
            var fraction = Math.Clamp(displayedFractions[index], 0, 1);
            _stops[index] = (displayStart + (displayEnd - displayStart) * fraction, fraction * 100);
        }
    }

    public void Reconfigure(double crossingEpsilon, double resetHysteresis)
    {
        _crossingEpsilon = Math.Max(0, crossingEpsilon);
        _resetHysteresis = Math.Max(_crossingEpsilon, resetHysteresis);
    }

    public InteriorDetentSnapshot Update(in DetentRuntimeInput input, bool configured = true)
    {
        var requested = SimulatedThrottleMapping.ClampPublic(input.Throttle);
        if (!configured || !input.CanHold || _stops.Length == 0)
        {
            Reset();
        }

        if (_preserveApproachSide && input.Command == ThrottleCommand.Neutral)
            return PassThrough(input, requested);

        _preserveApproachSide = false;
        var last = _lastThrottle;
        _lastThrottle = requested;
        if (last is not double previous)
            return PassThrough(input, requested);

        // During a chained hold only the parked value can rearm a previous stop.
        RelockClearedBoundaries(_activeIndex >= 0 ? previous : requested);
        if (_activeIndex >= 0)
        {
            if (input.Command != _activeCommand)
            {
                if (input.Command == ThrottleCommand.Neutral)
                {
                    _preserveApproachSide = true;
                    var offset = Direction(_activeCommand) * (_crossingEpsilon + DetentRuntime.InwardOffset);
                    _lastThrottle = SimulatedThrottleMapping.ClampPublic(_stops[_activeIndex].Boundary - offset);
                }
                _activeIndex = -1;
                return PassThrough(input, requested);
            }

            _hold.Advance(input.SimulationTime);
            if (_hold.Elapsed + 1e-12 < _holdDurationSeconds)
            {
                return Park(input.ThrottleRange);
            }

            // Continue this jump from the parked value without recatching the released stop.
            _unlocked[_activeIndex] = true;
        }

        _activeIndex = FindCrossedBoundary(previous, requested, input.Command);
        if (_activeIndex < 0)
            return PassThrough(input, requested);

        if (_holdDurationSeconds <= 0)
        {
            _unlocked[_activeIndex] = true;
            _activeIndex = -1;
            return PassThrough(input, requested);
        }

        _activeCommand = input.Command;
        _hold = new HoldTimer(input.SimulationTime);
        return Park(input.ThrottleRange);
    }

    public void Reset()
    {
        Array.Clear(_unlocked, 0, _unlocked.Length);
        _activeIndex = -1;
        _preserveApproachSide = false;
        _lastThrottle = null;
    }

    private int FindCrossedBoundary(double previous, double current, ThrottleCommand command)
    {
        var direction = Direction(command);
        if (!(direction * (current - previous) > 0))
        {
            return -1;
        }

        for (var index = direction > 0 ? 0 : _stops.Length - 1;
             index >= 0 && index < _stops.Length; index += direction)
        {
            var edge = _stops[index].Boundary + direction * _crossingEpsilon;
            if (!_unlocked[index] && direction * (previous - edge) <= 0 && direction * (current - edge) > 0)
            {
                return index;
            }
        }
        return -1;
    }

    private static int Direction(ThrottleCommand command) =>
        command == ThrottleCommand.Increase ? 1 : command == ThrottleCommand.Decrease ? -1 : 0;

    private void RelockClearedBoundaries(double throttle)
    {
        for (var index = 0; index < _stops.Length; index++)
        {
            if (_unlocked[index] && Math.Abs(throttle - _stops[index].Boundary) > _resetHysteresis)
            {
                _unlocked[index] = false;
            }
        }
    }

    /// <summary>
    /// Parks one offset past the boundary on the approach side, but never outside the dry range: endpoint
    /// gating is suspended during this hold, so a park past either end would publish afterburner or
    /// airbrake the player never commanded.
    /// </summary>
    private InteriorDetentSnapshot Park(SimulatedThrottleRange range)
    {
        const double offset = DetentRuntime.InwardOffset;
        var (boundary, percent) = _stops[_activeIndex];
        var approach = boundary - Direction(_activeCommand) * offset;
        var parked = Math.Clamp(approach, _displayStart + offset, _displayEnd - offset);
        _lastThrottle = parked;
        return new(true, EndpointDetentState.Holding, _hold.Elapsed, percent,
            parked, SimulatedThrottleMapping.ToSimulated(parked, range));
    }

    private static InteriorDetentSnapshot PassThrough(in DetentRuntimeInput input, double requested) =>
        new(false, EndpointDetentState.Locked, 0, 0, requested, input.SimulatedThrottle);
}
