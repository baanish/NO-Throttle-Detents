namespace NuclearOptionDetents.Core;

/// <summary>What kind of control the player last moved the throttle with.</summary>
internal enum ThrottleDevice
{
    Unknown,

    /// <summary>A key or a button.</summary>
    Digital,

    /// <summary>An axis bound to the whole throttle.</summary>
    Analog,

    /// <summary>An axis bound to Increase or Decrease Throttle. Only PauelsRandomFixes tells it apart from the one above.</summary>
    SplitAnalog,
}

/// <summary>One flag for each end of the dry range.</summary>
internal readonly record struct Endpoints(bool Idle, bool Afterburner)
{
    public bool Any => Idle || Afterburner;
}

/// <summary>What the game, the player and other mods did with the throttle in one frame. Read once, before any detent acts.</summary>
internal readonly record struct ThrottleFrame
{
    /// <summary>The game's own deadzone on the raw throttle axis.</summary>
    public const float VanillaDeadzone = 0.1f;

    /// <summary>Simulation time in seconds, so a pause does not count toward a hold.</summary>
    public double Time { get; init; }
    public double DeltaTime { get; init; }

    /// <summary>The throttle the aircraft is about to fly with, 0 to 1.</summary>
    public double Throttle { get; init; }

    /// <summary>The private value the game steps and then maps onto <see cref="Throttle"/>.</summary>
    public double Accumulator { get; init; }

    /// <summary>True when the accumulator runs from -1 to 1 instead of 0 to 1.</summary>
    public bool SignedAccumulator { get; init; }

    public float RawInput { get; init; }

    /// <summary>-1 while the player decreases throttle, 1 while they increase it, 0 otherwise.</summary>
    public int Command { get; init; }

    public ThrottleDevice Device { get; init; }

    /// <summary>Input raises and lowers the throttle instead of setting its position.</summary>
    public bool Relative { get; init; }

    /// <summary>Flight controls are off, the game is paused, or Axis Modifier redirects the input.</summary>
    public bool Interrupted { get; init; }

    public bool AutoHover { get; init; }

    /// <summary>The game's own method stepped the accumulator, not another mod's replacement for it.</summary>
    public bool SteppedByGame { get; init; }

    /// <summary>Another mod replaced the game's method, and what it does with the accumulator is unknown.</summary>
    public bool UnknownReplacement { get; init; }

    /// <summary>A mod other than a recognized replacement also patches the throttle method.</summary>
    public bool PatchedByOthers { get; init; }

    /// <summary>The confirmed endpoints PauelsRandomFixes holds itself, so this mod leaves them alone.</summary>
    public Endpoints HeldByPauels { get; init; }

    /// <summary>
    /// Another mod, such as an autopilot, drives the throttle: it published a value the accumulator does not explain.
    /// </summary>
    public bool ForeignControl =>
        UnknownReplacement || PatchedByOthers && Math.Abs(Throttle - ToThrottle(Accumulator)) > 0.001;

    public bool AllowsDetents => Relative && !AutoHover && !ForeignControl;

    public double ToThrottle(double accumulator) =>
        Math.Clamp(SignedAccumulator ? 0.5 * (accumulator + 1) : accumulator, 0, 1);

    public double ToAccumulator(double throttle) => SignedAccumulator ? throttle * 2 - 1 : throttle;

    public static int CommandFrom(float input, float deadzone) => input > deadzone ? 1 : input < -deadzone ? -1 : 0;
}
