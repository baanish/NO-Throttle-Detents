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
    private double _holdDurationSeconds;
    private double _crossingEpsilon;
    private double _resetHysteresis;
    private double? _lastThrottle;
    private bool _preserveApproachSide;
    private int _activeIndex = -1;
    private ThrottleCommand _activeCommand;
    private HoldTimer _timer;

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
        Reconfigure(crossingEpsilon, resetHysteresis, holdMilliseconds);
        _stops = new (double, double)[displayedFractions.Count];
        _unlocked = new bool[displayedFractions.Count];
        for (var index = 0; index < displayedFractions.Count; index++)
        {
            var fraction = Math.Clamp(displayedFractions[index], 0, 1);
            _stops[index] = (displayStart + (displayEnd - displayStart) * fraction, fraction * 100);
        }
    }

    public void Reconfigure(double crossingEpsilon, double resetHysteresis, double? holdMilliseconds = null)
    {
        if (holdMilliseconds.HasValue)
            _holdDurationSeconds = Math.Max(0, holdMilliseconds.Value) / 1000;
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

        if (_lastThrottle is not double previous)
        {
            _lastThrottle = requested;
            return PassThrough(input, requested);
        }

        if (_preserveApproachSide && input.Command == ThrottleCommand.Neutral)
            return PassThrough(input, requested);

        _preserveApproachSide = false;
        // During a chained hold only the parked value can rearm an earlier stop.
        RelockClearedBoundaries(_activeIndex >= 0 ? previous : requested);
        if (_activeIndex >= 0)
        {
            if (input.Command != _activeCommand)
            {
                _preserveApproachSide = input.Command == ThrottleCommand.Neutral;
                _lastThrottle = _preserveApproachSide
                    ? SimulatedThrottleMapping.ClampPublic(DetentRuntime.Approach(
                        _stops[_activeIndex].Boundary, _activeCommand, _crossingEpsilon))
                    : requested;
                _activeIndex = -1;
                return PassThrough(input, requested);
            }

            _timer.Advance(input.SimulationTime);
            if (_timer.Elapsed + 1e-12 < _holdDurationSeconds)
            {
                return Park(input.ThrottleRange);
            }

            // Check the rest of this request from the parked value so a jump past the next stop still holds
            // there; no relock yet, or the stop just released could catch again.
            _unlocked[_activeIndex] = true;
        }

        _activeIndex = FindCrossedBoundary(previous, requested, input.Command);
        if (_activeIndex >= 0)
        {
            _activeCommand = input.Command;
            _timer = new(input.SimulationTime);
            if (_holdDurationSeconds <= 0)
            {
                _unlocked[_activeIndex] = true;
                _activeIndex = -1;
            }
            else
            {
                return Park(input.ThrottleRange);
            }
        }
        _lastThrottle = requested;
        return PassThrough(input, requested);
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
        var direction = DetentRuntime.Direction(command);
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
        var approach = DetentRuntime.Approach(boundary, _activeCommand);
        var parked = Math.Clamp(approach, _displayStart + offset, _displayEnd - offset);
        _lastThrottle = parked;
        return new(true, EndpointDetentState.Holding, _timer.Elapsed, percent,
            parked, SimulatedThrottleMapping.ToSimulated(parked, range));
    }

    private static InteriorDetentSnapshot PassThrough(in DetentRuntimeInput input, double requested) =>
        new(false, EndpointDetentState.Locked, 0, 0, requested, input.SimulatedThrottle);
}
