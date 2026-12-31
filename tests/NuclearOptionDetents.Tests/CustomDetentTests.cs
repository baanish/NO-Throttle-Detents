using NuclearOptionDetents.Core;
using static NuclearOptionDetents.Tests.Check;

namespace NuclearOptionDetents.Tests;

internal static class CustomDetentTests
{
    public static void HoldsInBothDirectionsAtTheGaugePercentage()
    {
        var up = Custom([67], range: (0, 0.9));
        up.Fly(0, 0.59, 0);
        Near(0.6029, up.Fly(0.01, 0.61, 1));
        Near(0.2058, up.Detents.Accumulator);
        Equal("67% HOLD 0%", up.Hud);

        var down = Custom([82.5], range: (0.05, 0.95));
        down.Fly(0, 0.8, 0);
        Near(0.7926, down.Fly(0.01, 0.79, -1));
        Equal("82.5% HOLD 0%", down.Hud);
    }

    public static void OnlyACrossingIsCaughtAndTheFirstOneCounts()
    {
        var above = Custom([67]);
        above.Fly(0, 0.75, 0);
        Near(0.76, above.Fly(0.01, 0.76, 1));

        var several = Custom([40, 67, 80]);
        several.Fly(0, 0.3, 0);
        Near(0.3999, several.Fly(0.01, 0.9, 1));
    }

    public static void TheHoldMustBeContinuous()
    {
        var flight = Custom([67]);
        flight.Fly(0, 0.65, 0);
        var parked = flight.Fly(0.01, 0.69, 1);
        flight.Fly(0.11, parked, 0);
        Equal(string.Empty, flight.Hud);
        flight.Fly(0.12, 0.69, 1);
        Equal("67% HOLD 0%", flight.Hud);
        flight.Fly(0.27, 0.69, 1);
        Equal("67% HOLD 75%", flight.Hud);
        Near(0.69, flight.Fly(0.33, 0.69, 1));
    }

    public static void AfterLettingGoOnlyTurningBackIsFree()
    {
        foreach (var direction in new[] { 1, -1 })
        {
            Flight LetGo()
            {
                var flight = Custom([67]);
                flight.Fly(0, 0.67 - 0.02 * direction, 0);
                var parked = flight.Fly(0.01, 0.67 + 0.02 * direction, direction);
                Near(parked, flight.Fly(0.02, parked, 0));
                Near(parked, flight.Fly(0.03, parked, 0));
                return flight;
            }

            var back = 0.67 - 0.03 * direction;
            Near(back, LetGo().Fly(0.04, back, -direction));
            Near(0.67 - EndpointDetent.ParkOffset * direction, LetGo().Fly(0.04, 0.67 + 0.02 * direction, direction));
        }
    }

    public static void NearbyDetentsAreCaughtOneByOne()
    {
        var up = Custom([50, 51], hold: 0.01);
        up.Fly(0, 0.49, 0);
        up.Fly(0.0167, 0.506667, 1);
        Near(0.5099, up.Fly(0.0334, 0.516567, 1));
        Equal("51% HOLD 0%", up.Hud);

        var down = Custom([50, 51], hold: 0.01);
        down.Fly(0, 0.52, 0);
        down.Fly(0.0167, 0.503333, -1);
        Near(0.5001, down.Fly(0.0334, 0.493433, -1));
        Equal("50% HOLD 0%", down.Hud);
    }

    public static void APassedDetentLocksAgainOnceTheThrottleIsClearOfIt()
    {
        foreach (var passSecond in new[] { true, false })
        {
            var flight = Custom([50, 53], hold: 0.01);
            flight.Fly(0, 0.49, 0);
            flight.Fly(0.01, 0.51, 1);
            flight.Fly(0.025, 0.54, 1);
            Equal("53% HOLD 0%", flight.Hud);
            if (passSecond)
            {
                Near(0.54, flight.Fly(0.04, 0.54, 1));
            }

            Near(0.515, flight.Fly(0.05, 0.515, -1));
            Near(0.5001, flight.Fly(0.06, 0.49, -1));
        }
    }

    public static void ParksInsideTheGaugeRange()
    {
        var belowAfterburner = Custom([99.995], range: (0, 0.9));
        belowAfterburner.Fly(0, 0.905, 0);
        Near(0.8999, belowAfterburner.Fly(0.01, 0.88, -1));

        var aboveIdle = Custom([0.005], range: (0.05, 0.95));
        aboveIdle.Fly(0, 0.04, 0);
        Near(0.0501, aboveIdle.Fly(0.01, 0.06, 1));
    }

    public static void AnInterruptionForgetsWhereThePushStarted()
    {
        var flight = Custom([67]);
        flight.Fly(0, 0.65, 0);
        flight.Fly(0.01, 0.69, 1);
        flight.Detents.CancelHolds();
        Near(0.8, flight.Fly(0.02, 0.8, 1));
        Near(0.6, flight.Fly(Flight.Frame(0.03, 0.6, -1) with { Interrupted = true }));
        Near(0.59, flight.Fly(0.04, 0.59, -1));
    }

    public static void ToleranceChangesApplyInFlight()
    {
        var crossing = Custom([67]);
        crossing.Fly(0, 0.66, 0);
        crossing.Settings = Flight.Defaults with { EndpointEpsilon = 0.02, ResetHysteresis = 0.05 };
        Near(0.68, crossing.Fly(0.01, 0.68, 1));
        Near(0.6699, crossing.Fly(0.02, 0.70, 1));

        var passed = Custom([67]);
        passed.Fly(0, 0.66, 0);
        passed.Fly(0.01, 0.68, 1);
        passed.Fly(0.22, 0.68, 1);
        passed.Settings = Flight.Defaults with { ResetHysteresis = 0.1 };
        passed.Fly(0.23, 0.72, 1);
        Near(0.66, passed.Fly(0.24, 0.66, -1));
        passed.Fly(0.25, 0.8, 0);
        Near(0.6701, passed.Fly(0.26, 0.66, -1));
    }

    public static void ACustomDetentComesBeforeAnEndpoint()
    {
        var flight = new Flight(custom: [99], range: (0, 0.9));
        flight.Fly(0, 0.88, 0);
        flight.Fly(0.01, 0.905, 1);
        Equal("99% HOLD 0%", flight.Hud);
        flight.Fly(0.22, 0.905, 1);
        Equal("AB HOLD 0%", flight.Hud);
        Near(0.905, flight.Fly(0.43, 0.905, 1));

        // The endpoint does not see the throttle while a custom detent holds it, so it stays open.
        flight.Fly(0.44, 0.86, 0);
        flight.Fly(0.45, 0.89, 1);
        Near(0.8909, flight.Fly(0.46, 0.905, 1));
    }

    private static Flight Custom(double[] percentages, (double, double)? range = null, double hold = 0.2) =>
        new(idle: null, afterburner: null, percentages, range, hold);
}
