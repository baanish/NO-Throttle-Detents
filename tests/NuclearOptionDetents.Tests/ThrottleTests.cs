using NuclearOptionDetents.Core;
using static NuclearOptionDetents.Tests.Check;

namespace NuclearOptionDetents.Tests;

internal static class ThrottleTests
{
    public static void InputCountsOutsideTheGamesDeadzone()
    {
        foreach (var (input, command) in new[] { (1f, 1), (0.11f, 1), (0.1f, 0), (0f, 0), (-0.1f, 0), (-0.11f, -1), (-1f, -1) })
        {
            Equal(command, ThrottleFrame.CommandFrom(input, ThrottleFrame.VanillaDeadzone));
        }
    }

    public static void AccumulatorRangeFollowsTheGameSetting()
    {
        var unsigned = new ThrottleFrame();
        Near(0, unsigned.ToThrottle(-0.016));
        Near(0.7, unsigned.ToAccumulator(0.7));
        var signed = new ThrottleFrame { SignedAccumulator = true };
        Near(0.492, signed.ToThrottle(-0.016));
        Near(-1, signed.ToAccumulator(0));
    }

    public static void SensitivityScalesOnlyTheGamesOwnStep()
    {
        foreach (var (previous, stepped, input, multiplier, expected) in new[]
        {
            (0, -0.016, -1, 2, -0.032),
            (0.9, 0.916, 1, 0.5, 0.908),
            (0.99, 1, 1, 4, 1),
            (-0.99, -1, -1, 4, -1),
            (0, -0.016, -1, 1, -0.016),
            (0.4, 0.7, 1, 4, 0.7), // Not a step of the game's size, so something else moved it.
        })
        {
            Near(expected, Step(new Flight(idle: input > 0 ? 0 : null, afterburner: input > 0 ? null : 0.9)));

            double? Step(Flight flight)
            {
                flight.Settings = Flight.Defaults with { Sensitivity = multiplier };
                flight.Fly(0, (previous + 1) / 2, 0);
                flight.Fly(0.016, (stepped + 1) / 2, input);
                return flight.Detents.Accumulator;
            }
        }
    }

    public static void SensitivityNeedsADetentAndTheGamesOwnMethod()
    {
        Near(0.484, Step(new Flight(), Flight.Frame(0.016, 0.492, -1)));
        Near(0.492, Step(new Flight(idle: null, afterburner: null), Flight.Frame(0.016, 0.492, -1)));
        Near(0.492, Step(new Flight(), Flight.Frame(0.016, 0.492, -1) with { SteppedByGame = false }));
        Near(0.492, Step(new Flight(), Flight.Frame(0.016, 0.492, -1) with { AutoHover = true }));

        static double Step(Flight flight, ThrottleFrame frame)
        {
            flight.Settings = Flight.Defaults with { Sensitivity = 2 };
            flight.Fly(0, 0.5, 0);
            return flight.Fly(frame);
        }
    }

    public static void AnotherModOnlyTakesOverWhileItMovesTheThrottle()
    {
        var patched = new ThrottleFrame { PatchedByOthers = true, SignedAccumulator = true };
        Equal(false, (patched with { Throttle = 0.5 }).ForeignControl);
        Equal(false, (patched with { Throttle = 0.5009 }).ForeignControl);
        Equal(true, (patched with { Throttle = 0.5011 }).ForeignControl);
        Equal(false, (patched with { Accumulator = -0.4, SignedAccumulator = false }).ForeignControl);
        Equal(false, (patched with { Throttle = 1, PatchedByOthers = false }).ForeignControl);
        Equal(true, (patched with { Throttle = 0.5, UnknownReplacement = true }).ForeignControl);
    }
}
