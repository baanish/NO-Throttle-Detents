namespace NuclearOptionDetents.Core;

/// <summary>One of a profile's own detents. The throttle waits at ParkBelow or ParkAbove, on the side it came from.</summary>
internal readonly record struct CustomDetent(double Position, double ParkBelow, double ParkAbove, string Label);

/// <summary>
/// The profile's own detents inside the dry range, in ascending order. Unlike an endpoint, a custom detent catches the
/// throttle in both directions, and only when a push crosses it. A passed detent stays open until the throttle is the
/// reset hysteresis away from it.
/// </summary>
internal sealed class CustomDetents(IReadOnlyList<CustomDetent> detents, double holdSeconds)
{
    private readonly bool[] _passed = new bool[detents.Count];
    private (int Index, int Command, double Start)? _hold;

    /// <summary>Where the next push starts: the last frame's throttle, or null after a reset.</summary>
    private double? _from;

    /// <summary>The player let go during a hold and has not pushed again.</summary>
    private bool _resting;

    /// <summary>Advances one frame. Returns the hold that parks the throttle, or null when the throttle passes.</summary>
    public HeldDetent? Update(in ThrottleFrame frame, in DetentSettings settings, bool allowed)
    {
        if (detents.Count == 0 || holdSeconds <= 0)
        {
            return null;
        }

        if (!allowed || frame.Interrupted)
        {
            Reset();
            _from = frame.Throttle;
            return null;
        }

        _resting &= frame.Command == 0;
        if (_resting)
        {
            return null;
        }

        // During a hold the throttle is where it parked. The frame only says how far the game wants to push it.
        LockCleared(_hold is null ? frame.Throttle : _from!.Value, settings.ResetHysteresis);
        if (_hold is { } hold)
        {
            if (frame.Command != hold.Command)
            {
                _hold = null;
                _resting = frame.Command == 0;

                // The parked throttle is within the epsilon of the detent. The next push starts from outside it, so
                // turning back is free and pushing on is caught again.
                _from = _resting
                    ? Math.Clamp(detents[hold.Index].Position -
                        hold.Command * (settings.EndpointEpsilon + EndpointDetent.ParkOffset), 0, 1)
                    : frame.Throttle;
                return null;
            }

            if (frame.Time - hold.Start < holdSeconds)
            {
                return Park(hold, frame.Time);
            }

            _passed[hold.Index] = true;
        }

        // A hold that just ended pushes on from where it parked, so it can run into the next detent in the same frame.
        _hold = FirstCrossed(frame, settings.EndpointEpsilon) is { } index ? (index, frame.Command, frame.Time) : null;
        if (_hold is { } started)
        {
            return Park(started, frame.Time);
        }

        _from = frame.Throttle;
        return null;
    }

    public void Reset()
    {
        Array.Clear(_passed, 0, _passed.Length);
        _hold = null;
        _from = null;
        _resting = false;
    }

    private HeldDetent Park((int Index, int Command, double Start) hold, double time)
    {
        var detent = detents[hold.Index];
        var parked = hold.Command > 0 ? detent.ParkBelow : detent.ParkAbove;
        _from = parked;
        return new(parked, detent.Label, HeldDetent.Percent(time - hold.Start, holdSeconds));
    }

    /// <summary>The first closed detent this frame's push crosses, in the direction of travel.</summary>
    private int? FirstCrossed(in ThrottleFrame frame, double epsilon)
    {
        var direction = frame.Command;
        for (var step = 0; step < detents.Count; step++)
        {
            var index = direction > 0 ? step : detents.Count - 1 - step;
            var edge = detents[index].Position + direction * epsilon;
            if (!_passed[index] && direction * (_from - edge) <= 0 && direction * (frame.Throttle - edge) > 0)
            {
                return index;
            }
        }

        return null;
    }

    private void LockCleared(double throttle, double hysteresis)
    {
        for (var index = 0; index < detents.Count; index++)
        {
            _passed[index] &= Math.Abs(throttle - detents[index].Position) <= hysteresis;
        }
    }
}
