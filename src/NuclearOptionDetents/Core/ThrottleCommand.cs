namespace NuclearOptionDetents.Core;

/// <summary>The outward detent intent observed for one simulation update.</summary>
public enum ThrottleCommand
{
    Neutral = 0,
    Increase = 1,
    Decrease = 2,
}

/// <summary>Converts Rewired's raw Increase/Decrease input into detent intent.</summary>
public static class ThrottleCommands
{
    internal static int Direction(this ThrottleCommand command) =>
        command == ThrottleCommand.Increase ? 1 : command == ThrottleCommand.Decrease ? -1 : 0;

    /// <summary>The game's own throttle input deadzone.</summary>
    public const float VanillaInputDeadzone = 0.1f;

    public static ThrottleCommand FromRawAxis(
        double rawAxis,
        bool reverseDirection = false,
        float deadzone = VanillaInputDeadzone)
    {
        if (rawAxis > deadzone)
        {
            return reverseDirection ? ThrottleCommand.Decrease : ThrottleCommand.Increase;
        }

        if (rawAxis < -deadzone)
        {
            return reverseDirection ? ThrottleCommand.Increase : ThrottleCommand.Decrease;
        }

        return ThrottleCommand.Neutral;
    }
}
