namespace NuclearOptionDetents.Core;

/// <summary>The detent parking the throttle this frame, at Throttle. HoldPercent is null when waiting will not pass it.</summary>
internal readonly record struct HeldDetent(double Throttle, string Label, int? HoldPercent)
{
    public static int Percent(double heldSeconds, double holdSeconds) =>
        (int)Math.Round(heldSeconds / holdSeconds * 100, MidpointRounding.AwayFromZero);

    /// <summary>The HUD line.</summary>
    public override string ToString() => HoldPercent is { } percent ? $"{Label} HOLD {percent}%" : $"{Label} LOCK";
}

/// <summary>
/// Decides what one aircraft's throttle does each frame: sensitivity first, then custom detents, then the endpoints.
/// Holds no game objects, so it runs in the tests exactly as in flight. A new layout gets a new instance.
/// </summary>
internal sealed class ThrottleDetents(DetentLayout layout)
{
    private readonly CustomDetents _custom = new(layout.Custom, layout.CustomHoldSeconds);

    public DetentLayout Layout => layout;
    public EndpointDetent Idle { get; } = new(-1, layout.Idle);
    public EndpointDetent Afterburner { get; } = new(1, layout.Afterburner);

    /// <summary>The detent parking the throttle, if any.</summary>
    public HeldDetent? Held { get; private set; }

    /// <summary>The accumulator after the last frame, or null before the first one.</summary>
    public double? Accumulator { get; private set; }

    /// <summary>Advances one frame. Returns the values to publish, or null to leave the game's own in place.</summary>
    public (float Throttle, float Accumulator)? Update(ThrottleFrame frame, in DetentSettings settings)
    {
        var allowed = settings.Enabled && frame.AllowsDetents;
        var accumulator = frame.Accumulator;
        var rescaled = allowed && layout.HasDetents && frame.SteppedByGame && !frame.Interrupted &&
            settings.Sensitivity != 1 && Accumulator.HasValue;
        if (rescaled)
        {
            accumulator = Rescale(Accumulator!.Value, frame, settings.Sensitivity);
            frame = frame with { Throttle = (float)frame.ToThrottle(accumulator) };
        }

        Held = _custom.Update(frame, settings, allowed);
        if (Held is null)
        {
            var idle = Idle.Update(frame, settings, allowed && !frame.HeldByPauels.Idle);
            var afterburner = Afterburner.Update(frame, settings, allowed && !frame.HeldByPauels.Afterburner);
            Held = idle ?? afterburner;
        }

        var throttle = frame.Throttle;
        if (Held is { } held)
        {
            // Both values park together, so input cannot build up in the accumulator behind the detent.
            throttle = Math.Clamp(held.Throttle, 0, 1);
            accumulator = frame.ToAccumulator(throttle);
        }

        Accumulator = accumulator;
        return rescaled || Held.HasValue ? ((float)throttle, (float)accumulator) : null;
    }

    /// <summary>The player's input was cut off, so an unfinished hold must start over.</summary>
    public void CancelHolds()
    {
        _custom.Reset();
        Idle.CancelHold();
        Afterburner.CancelHold();
        Held = null;
    }

    /// <summary>
    /// The game moves the accumulator toward the pressed direction by one deltaTime per second. This repeats that step
    /// at the chosen speed, but only after checking that the game took it: any other change passes through as it is.
    /// </summary>
    private static double Rescale(double previous, in ThrottleFrame frame, double multiplier)
    {
        if (Math.Abs(frame.RawInput) <= ThrottleFrame.VanillaDeadzone)
        {
            return frame.Accumulator;
        }

        var remaining = Math.Sign(frame.RawInput) - previous;
        var expected = previous + Math.Clamp(remaining, -frame.DeltaTime, frame.DeltaTime);
        if (Math.Abs(frame.Accumulator - expected) > 0.0001)
        {
            return frame.Accumulator;
        }

        var step = frame.DeltaTime * multiplier;
        return Math.Clamp(previous + Math.Clamp(remaining, -step, step), -1, 1);
    }
}
