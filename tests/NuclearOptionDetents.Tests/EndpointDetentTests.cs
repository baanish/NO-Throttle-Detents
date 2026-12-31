using NuclearOptionDetents.Core;
using static NuclearOptionDetents.Tests.Check;

namespace NuclearOptionDetents.Tests;

internal static class EndpointDetentTests
{
    public static void HoldingAtIdleParksThenPasses()
    {
        var flight = new Flight();
        Near(0.0001, flight.Fly(0, 0, -1));
        Equal("IDLE HOLD 0%", flight.Hud);
        Near(0.0001, flight.Fly(0.1, 0, -1));
        Equal("IDLE HOLD 50%", flight.Hud);
        Near(0, flight.Fly(0.21, 0, -1));
        Equal(string.Empty, flight.Hud);
        Near(0, flight.Fly(0.3, 0, 0));
    }

    public static void HoldingAtFullDryParksThenPasses()
    {
        var flight = new Flight();
        Near(0.8999, flight.Fly(0, 0.91, 1));
        Near(0.7998, flight.Detents.Accumulator);
        Equal("AB HOLD 0%", flight.Hud);
        Near(0.8999, flight.Fly(0.1, 0.91, 1));
        Equal("AB HOLD 50%", flight.Hud);
        Near(0.91, flight.Fly(0.21, 0.91, 1));
        Equal(string.Empty, flight.Hud);
        Near(1, flight.Fly(0.3, 1, 0));
    }

    public static void ApproachingADetentDoesNotCount()
    {
        var flight = new Flight();
        flight.Fly(0, 0.5, -1);
        Near(0.0011, flight.Fly(1, 0.0011, -1));
        flight.Fly(1.1, 0, -1);
        Equal("IDLE HOLD 0%", flight.Hud);
    }

    public static void LettingGoKeepsTheThrottleParkedAndStartsOver()
    {
        var flight = new Flight();
        var parked = flight.Fly(0, 0.91, 1);
        Near(0.8999, flight.Fly(0.1, parked, 0));
        Equal("AB LOCK", flight.Hud);
        flight.Fly(1, 0.91, 1);
        Equal("AB HOLD 0%", flight.Hud);
    }

    public static void ReleasedThrottleAtABoundaryIsLeftAlone()
    {
        Near(0, new Flight().Fly(0, 0, 0));
        Near(1, new Flight().Fly(0, 1, 0));
    }

    public static void PassedDetentStaysOpenUntilTheThrottleIsClear()
    {
        var flight = PassedAfterburner();
        Near(0.95, flight.Fly(0.3, 0.95, -1));
        Near(0.885, flight.Fly(0.4, 0.885, -1));
        Near(0.91, flight.Fly(0.5, 0.91, 1));
        flight.Fly(0.6, 0.879, -1);
        Near(0.8999, flight.Fly(0.7, 0.91, 1));
    }

    public static void TurningBackIsAlwaysFree()
    {
        var flight = new Flight();
        flight.Fly(0, 0, -1);
        Near(0.01, flight.Fly(0.1, 0.01, 1));
        Near(0.95, flight.Fly(0.2, 0.95, -1));
    }

    public static void ZeroHoldTimePassesAtOnce()
    {
        var flight = new Flight { Settings = Flight.Defaults with { Idle = Flight.Hold(0) } };
        Near(0, flight.Fly(4, 0, -1));
    }

    public static void OnlyIncrementalInputWithoutOtherControlIsHeld()
    {
        foreach (var frame in new[]
        {
            Flight.Frame(0, 0.95, 1) with { Relative = false },
            Flight.Frame(0, 0.95, 1) with { AutoHover = true },
            Flight.Frame(0, 0.95, 1) with { UnknownReplacement = true },
            Flight.Frame(0, 0.95, 1) with { HeldByPauels = new(Idle: false, Afterburner: true) },
        })
        {
            Near(0.95, new Flight().Fly(frame));
        }

        foreach (var settings in new[]
        {
            Flight.Defaults with { Enabled = false },
            Flight.Defaults with { Afterburner = Flight.Defaults.Afterburner with { Enabled = false } },
        })
        {
            Near(0.95, new Flight { Settings = settings }.Fly(0, 0.95, 1));
        }

        Near(0.95, new Flight(afterburner: null).Fly(0, 0.95, 1));
    }

    public static void ABypassStartsTheHoldOver()
    {
        var flight = new Flight();
        flight.Fly(0, 0, -1);
        flight.Fly(Flight.Frame(0.1, 0, -1) with { AutoHover = true });
        flight.Fly(0.3, 0, -1);
        Equal("IDLE HOLD 0%", flight.Hud);
    }

    public static void InterruptionsCancelAHoldButNotAPassedDetent()
    {
        foreach (var interrupt in new Action<Flight>[]
        {
            flight => flight.Fly(Flight.Frame(0.3, 1, 1) with { Interrupted = true }),
            flight => flight.Detents.CancelHolds(),
        })
        {
            var holding = new Flight();
            holding.Fly(0.2, 0.91, 1);
            interrupt(holding);
            Equal(string.Empty, holding.Hud);
            holding.Fly(0.5, 0.91, 1);
            Equal("AB HOLD 0%", holding.Hud);

            var passed = PassedAfterburner();
            interrupt(passed);
            Near(1, passed.Fly(0.5, 1, 1));
        }
    }

    public static void ParkedValuesSurviveTheGamesNumberFormats()
    {
        // The network throttle is half precision and must still read as above idle and below the afterburner.
        Equal(true, (double)(Half)EndpointDetent.ParkOffset > 0 && Half.IsNormal((Half)EndpointDetent.ParkOffset));
        Equal(true, (double)(Half)(0.9 - EndpointDetent.ParkOffset) < 0.9);

        // The game stores the accumulator as a float and maps it back to a float throttle.
        var flight = new Flight();
        flight.Fly(0, 0, -1);
        var throttle = 0.5f * ((float)flight.Detents.Accumulator!.Value + 1f);
        flight.Fly(0.1, throttle, 0);
        Equal("IDLE LOCK", flight.Hud);
    }

    public static void ThrottleCaughtEarlyStaysWhereItIs()
    {
        var flight = new Flight { Settings = Flight.Defaults with { EndpointEpsilon = 0.05, ResetHysteresis = 0.05 } };
        Near(0.03, flight.Fly(0, 0.03, -1));
        Equal("IDLE HOLD 0%", flight.Hud);
    }

    public static void SettingChangesApplyToAHoldInProgress()
    {
        var holding = new Flight();
        holding.Fly(0, 0, -1);
        holding.Settings = Flight.Defaults with { Idle = Flight.Hold(400) };
        holding.Fly(0.3, 0, -1);
        Equal("IDLE HOLD 75%", holding.Hud);

        var passed = PassedAfterburner();
        passed.Settings = Flight.Defaults with { Afterburner = Flight.Hold(500), ResetHysteresis = 0.03 };
        Near(0.88, passed.Fly(0.3, 0.88, -1));
        Near(0.91, passed.Fly(0.4, 0.91, 1));
    }

    public static void DoubleTapPassesTheEndItIsOnFor()
    {
        var airbrakeOnly = new Flight { Settings = Flight.Defaults with { Idle = Flight.Hold(200, doubleTap: true) } };
        Near(0, Tap(airbrakeOnly, 0, throttle: 0, command: -1, gap: 0.1));
        Near(0.8999, Tap(airbrakeOnly, 1, throttle: 1, command: 1, gap: 0.1));

        var afterburnerOnly = new Flight { Settings = Flight.Defaults with { Afterburner = Flight.Hold(200, doubleTap: true) } };
        Near(0.0001, Tap(afterburnerOnly, 0, throttle: 0, command: -1, gap: 0.1));
        Near(1, Tap(afterburnerOnly, 1, throttle: 1, command: 1, gap: 0.1));
    }

    public static void DoubleTapNeedsTwoQuickTaps()
    {
        Near(0.8999, Tap(DoubleTap(), 0, throttle: 1, command: 1, gap: 0.21));

        var held = DoubleTap();
        held.Fly(0, 1, 1);
        held.Fly(0.1, 1, 1);
        Equal("AB HOLD 50%", held.Hud);
        Near(1, held.Fly(0.21, 1, 1));

        var windowChanged = DoubleTap();
        windowChanged.Fly(0, 1, 1);
        windowChanged.Fly(0.05, 1, 0);
        windowChanged.Settings = windowChanged.Settings with { Afterburner = Flight.Hold(200, doubleTap: true, doubleTapMilliseconds: 400) };
        Near(1, windowChanged.Fly(0.4, 1, 1));
    }

    public static void AnInterruptionBetweenTapsForgetsTheFirst()
    {
        foreach (var interruption in new[]
        {
            Flight.Frame(0.08, 1, -1),
            Flight.Frame(0.08, 1, 0) with { Interrupted = true },
            Flight.Frame(0.08, 0.5, 0),
        })
        {
            var flight = DoubleTap();
            flight.Fly(0, 1, 1);
            flight.Fly(0.05, 1, 0);
            flight.Fly(interruption);
            Near(0.8999, flight.Fly(0.1, 1, 1));
        }
    }

    public static void WithoutHoldToReleaseOnlyADoubleTapPasses()
    {
        var flight = new Flight { Settings = Flight.Defaults with { Afterburner = Flight.Hold(200, doubleTap: true, holdToRelease: false) } };
        flight.Fly(0, 1, 1);
        Near(0.8999, flight.Fly(5, 1, 1));
        Equal("AB LOCK", flight.Hud);

        // Letting go of that long press is not a tap.
        flight.Fly(5.05, 1, 0);
        Near(0.8999, flight.Fly(5.1, 1, 1));
        flight.Fly(5.15, 1, 0);
        Near(1, flight.Fly(5.2, 1, 1));
    }

    public static void HoldToReleaseNeverLeavesADetentThatCannotBePassed()
    {
        Equal(true, Flight.Hold(200, doubleTap: false, holdToRelease: false).HoldReleases);
        Equal(true, Flight.Hold(0, doubleTap: true, holdToRelease: false).HoldReleases);
        Equal(false, Flight.Hold(200, doubleTap: true, holdToRelease: false).HoldReleases);
    }

    private static Flight PassedAfterburner()
    {
        var flight = new Flight();
        flight.Fly(0, 0.91, 1);
        Near(0.91, flight.Fly(0.21, 0.91, 1));
        return flight;
    }

    private static Flight DoubleTap() => new()
    {
        Settings = Flight.Defaults with { Afterburner = Flight.Hold(200, doubleTap: true) },
    };

    /// <summary>Taps twice with the given gap and returns the throttle on the second press.</summary>
    private static double Tap(Flight flight, double time, double throttle, int command, double gap)
    {
        flight.Fly(time, throttle, command);
        flight.Fly(time + 0.05, throttle, 0);
        return flight.Fly(time + 0.05 + gap, throttle, command);
    }
}
