namespace NuclearOptionDetents.Core;

internal enum DetentState
{
    /// <summary>Switched off, unconfirmed or bypassed. The throttle passes freely.</summary>
    Off,
    Locked,
    Holding,
    Unlocked,
}

/// <summary>
/// The detent at one end of the dry range: above idle (outward is -1) or below afterburner (outward is 1).
/// Pushing outward at the boundary parks the throttle just inside it until the hold time passes or a double tap skips
/// it. A passed detent stays open until the throttle has moved back by the reset hysteresis.
/// </summary>
internal sealed class EndpointDetent(int outward, double? boundary)
{
    public const string IdleLabel = "IDLE";
    public const string AfterburnerLabel = "AB";

    /// <summary>How far inside a boundary the throttle parks. Less would vanish in the game's half-precision network throttle.</summary>
    public const double ParkOffset = 0.0001;

    private double _holdStart;
    private double _heldSeconds;

    /// <summary>When the first tap of a possible double tap ended.</summary>
    private double? _tapReleased;

    public DetentState State { get; private set; } = DetentState.Locked;

    /// <summary>Advances one frame. Returns the hold that parks the throttle, or null when the throttle passes.</summary>
    public HeldDetent? Update(in ThrottleFrame frame, in DetentSettings settings, bool allowed)
    {
        var own = outward < 0 ? settings.Idle : settings.Afterburner;
        if (!allowed || !own.Enabled || boundary is not { } edge)
        {
            State = DetentState.Off;
            return null;
        }

        if (State == DetentState.Off)
        {
            Lock();
        }

        var overshoot = outward * (frame.Throttle - edge);
        if (State == DetentState.Unlocked)
        {
            if (overshoot < -settings.ResetHysteresis)
            {
                Lock();
            }

            return null;
        }

        if (frame.Interrupted || frame.Command == -outward || overshoot < -settings.EndpointEpsilon)
        {
            Lock();
            return null;
        }

        var parked = edge - outward * ParkOffset;
        if (frame.Command == 0)
        {
            if (State == DetentState.Holding)
            {
                _tapReleased = _heldSeconds < own.HoldSeconds ? frame.Time : null;
                State = DetentState.Locked;
            }

            // Letting go keeps a parked throttle parked, but a neutral throttle never starts a hold.
            // Half the offset leaves room for the parked value's trip through the game's floats.
            return Math.Abs(frame.Throttle - parked) <= ParkOffset / 2 ? Hold(frame.Throttle, parked, null) : null;
        }

        if (State == DetentState.Locked)
        {
            if (frame.Time - _tapReleased <= own.DoubleTapSeconds)
            {
                State = DetentState.Unlocked;
                return null;
            }

            State = DetentState.Holding;
            _holdStart = frame.Time;
        }

        _heldSeconds = frame.Time - _holdStart;
        if (own.HoldReleases && _heldSeconds >= own.HoldSeconds)
        {
            State = DetentState.Unlocked;
            return null;
        }

        return Hold(frame.Throttle, parked, own.HoldReleases ? HeldDetent.Percent(_heldSeconds, own.HoldSeconds) : null);
    }

    /// <summary>Drops a hold or an armed double tap. A detent the player already passed stays open.</summary>
    public void CancelHold()
    {
        if (State is DetentState.Locked or DetentState.Holding)
        {
            Lock();
        }
    }

    private void Lock()
    {
        State = DetentState.Locked;
        _tapReleased = null;
    }

    /// <summary>A throttle caught short of the parked position, within the endpoint epsilon, stays where it is.</summary>
    private HeldDetent Hold(double throttle, double parked, int? percent) => outward < 0
        ? new(Math.Max(throttle, parked), IdleLabel, percent)
        : new(Math.Min(throttle, parked), AfterburnerLabel, percent);
}
