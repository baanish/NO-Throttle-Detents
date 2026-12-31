using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Tests;

/// <summary>Flies one aircraft's detents frame by frame with a keyboard, as the game would.</summary>
internal sealed class Flight(
    double? idle = 0, double? afterburner = 0.9, double[]? custom = null, (double, double)? range = null, double customHold = 0.2)
{
    public static readonly DetentSettings Defaults = new(
        Enabled: true, Sensitivity: 1, Idle: Hold(200), Afterburner: Hold(200), EndpointEpsilon: 0.001, ResetHysteresis: 0.02);

    public DetentSettings Settings { get; set; } = Defaults;

    public ThrottleDetents Detents { get; } = new(new DetentLayout(idle, afterburner,
        DetentLayout.PlaceOnGauge((custom ?? []).Select(percent => percent / 100), range ?? (0, 1)), customHold));

    /// <summary>What the HUD shows after the last frame, or nothing while no detent parks the throttle.</summary>
    public string Hud => Detents.Held?.ToString() ?? string.Empty;

    public static EndpointSettings Hold(int milliseconds, bool doubleTap = false, int doubleTapMilliseconds = 200, bool holdToRelease = true) =>
        EndpointSettings.From(true, milliseconds, doubleTap, doubleTapMilliseconds, holdToRelease);

    public static ThrottleFrame Frame(double time, double throttle, int command) => new()
    {
        Time = time,
        DeltaTime = 0.016,
        Throttle = throttle,
        Accumulator = throttle * 2 - 1,
        SignedAccumulator = true,
        RawInput = command,
        Command = command,
        Device = ThrottleDevice.Digital,
        Relative = true,
        SteppedByGame = true,
    };

    /// <summary>One frame in which the game asks for a throttle. Returns what the aircraft flies with.</summary>
    public double Fly(double time, double throttle, int command) => Fly(Frame(time, throttle, command));

    public double Fly(in ThrottleFrame frame) => Detents.Update(frame, Settings)?.Throttle ?? frame.Throttle;
}
