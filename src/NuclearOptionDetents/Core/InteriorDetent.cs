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
    private double _elapsedSeconds;
    private double _lastSimulationTime;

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
            var fraction = Math.Max(0, Math.Min(1, displayedFractions[index]));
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

        if (_lastThrottle is not double previous)
        {
            _lastThrottle = requested;
            return PassThrough(input, requested);
        }

        if (_preserveApproachSide)
        {
            if (input.Command == ThrottleCommand.Neutral)
            {
                return PassThrough(input, requested);
            }

            _preserveApproachSide = false;
        }

        if (_activeIndex >= 0)
        {
            // A stop released to start this chained hold rearms once the parked throttle clears it.
            RelockClearedBoundaries(previous);
            if (input.Command != _activeCommand)
            {
                _preserveApproachSide = input.Command == ThrottleCommand.Neutral;
                _lastThrottle = _preserveApproachSide
                    ? SimulatedThrottleMapping.ClampPublic(_stops[_activeIndex].Boundary -
                        Direction(_activeCommand) * (_crossingEpsilon + ThrottleBoundaryHold.InwardOffset))
                    : requested;
                _activeIndex = -1;
                return PassThrough(input, requested);
            }

            var delta = input.SimulationTime - _lastSimulationTime;
            _lastSimulationTime = input.SimulationTime;
            if (delta > 0)
            {
                _elapsedSeconds += delta;
            }

            if (_elapsedSeconds + 1e-12 < _holdDurationSeconds)
            {
                return Park(input.ThrottleRange);
            }

            // Check the rest of this request from the parked value so a jump past the next stop still holds
            // there; no relock yet, or the stop just released could catch again.
            _unlocked[_activeIndex] = true;
        }
        else
        {
            RelockClearedBoundaries(requested);
        }

        _activeIndex = FindCrossedBoundary(previous, requested, input.Command);
        if (_activeIndex >= 0)
        {
            _activeCommand = input.Command;
            _elapsedSeconds = 0;
            _lastSimulationTime = input.SimulationTime;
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
        const double offset = ThrottleBoundaryHold.InwardOffset;
        var (boundary, percent) = _stops[_activeIndex];
        var approach = boundary - Direction(_activeCommand) * offset;
        var parked = SimulatedThrottleMapping.ClampPublic(
            Math.Max(_displayStart + offset, Math.Min(_displayEnd - offset, approach)));
        _lastThrottle = parked;
        return new(true, EndpointDetentState.Holding, _elapsedSeconds, percent,
            parked, SimulatedThrottleMapping.ToSimulated(parked, range));
    }

    private static InteriorDetentSnapshot PassThrough(in DetentRuntimeInput input, double requested) =>
        new(false, EndpointDetentState.Locked, 0, 0, requested, input.SimulatedThrottle);
}
