using NuclearOptionDetents.Core;
using static NuclearOptionDetents.Tests.Check;

namespace NuclearOptionDetents.Tests;

internal static class DetentStatusTests
{
    private static readonly ThrottleFrame Relative = new() { Relative = true, Device = ThrottleDevice.Digital };
    private static readonly DetentSettings IdleOff =
        Flight.Defaults with { Idle = Flight.Defaults.Idle with { Enabled = false } };
    private static readonly DetentSettings AfterburnerOff =
        Flight.Defaults with { Afterburner = Flight.Defaults.Afterburner with { Enabled = false } };
    private static readonly DetentSettings BothOff = IdleOff with { Afterburner = AfterburnerOff.Afterburner };

    public static void NamesWhatWorks()
    {
        Equal("Detected airbrake and afterburner", Describe(Ready()));
        Equal("Detected airbrake", Describe(Ready(), AfterburnerOff));
        Equal("Detected afterburner", Describe(Ready(idle: null), IdleOff));
        Equal("Detected airbrake", Describe(Ready("trainer", afterburner: null)));
    }

    public static void NamesTheFirstThingThatStopsTheDetents()
    {
        Equal("OFF - Mod disabled", Describe(Ready(), Flight.Defaults with { Enabled = false }));
        Equal("OFF - Both detents disabled", Describe(Ready(), BothOff));
        Equal("NO - Throttle observer unavailable", DetentStatus.Describe(patched: false, Flight.Defaults, Ready()));
        Equal("WAITING - Start or resume a flight", Describe(null));
        Equal("UNSUPPORTED - Not in preset", Describe(Ready("NewAircraft_0", null, null, default)));
        Equal("NOT APPLICABLE - Collective aircraft", Describe(Ready("AttackHelo1", null, null, default)));
        Equal("NOT APPLICABLE - Another mod is controlling throttle", Describe(Ready(frame: Relative with { UnknownReplacement = true })));
        Equal("WAITING - Press a throttle key", Describe(Ready(frame: default(ThrottleFrame))));
        Equal("NOT APPLICABLE - Absolute throttle axis", Describe(Ready(frame: new() { Device = ThrottleDevice.Analog })));
        Equal("CAUTION - Systems not confirmed", Describe(Ready(idle: null)));
        Equal("NOT APPLICABLE - No matching capability", Describe(Ready("COIN", null, null)));
        Equal("OFF - Matching detent disabled", Describe(Ready("trainer", afterburner: null), IdleOff));
    }

    public static void NamesTheEndpointsPauelsRandomFixesHolds()
    {
        var both = Relative with { HeldByPauels = new(Idle: true, Afterburner: true) };
        Equal("NOT APPLICABLE - Airbrake and afterburner (PauelsRandomFixes)", Describe(Ready(frame: both)));
        Equal("Detected airbrake | Afterburner (PauelsRandomFixes)",
            Describe(Ready(frame: Relative with { HeldByPauels = new(Idle: false, Afterburner: true) })));
        Equal("Airbrake and afterburner (PauelsRandomFixes) | Custom detents enabled",
            Describe(WithCustomDetent(Ready(frame: both), hasGauge: true)));
    }

    public static void NamesCustomDetents()
    {
        Equal("Detected airbrake and afterburner | Custom detents enabled", Describe(WithCustomDetent(Ready(), hasGauge: true)));
        Equal("Custom detents enabled", Describe(WithCustomDetent(Ready("NewAircraft_0", null, null), hasGauge: true), BothOff));
        Equal("CAUTION - Custom detent range unavailable", Describe(WithCustomDetent(Ready(), hasGauge: false)));
    }

    private static string Describe(SeatedAircraft? aircraft, DetentSettings? settings = null) =>
        DetentStatus.Describe(patched: true, settings ?? Flight.Defaults, aircraft);

    private static SeatedAircraft Ready(
        string id = "Multirole1", double? idle = 0, double? afterburner = 0.9, ThrottleFrame? frame = null)
    {
        var aircraft = new SeatedAircraft(id, string.Empty, collective: false, default) { LastFrame = frame ?? Relative };
        aircraft.Confirm(idle, afterburner);
        return aircraft;
    }

    private static SeatedAircraft WithCustomDetent(SeatedAircraft aircraft, bool hasGauge)
    {
        var (idle, afterburner) = (aircraft.Detents.Layout.Idle, aircraft.Detents.Layout.Afterburner);
        aircraft.UseProfile(new AircraftProfile { Enabled = true, DryDetentPercentages = "67", DetectEndpoints = true }, 0);
        aircraft.Confirm(idle, afterburner);
        aircraft.UsePercentRange(hasGauge ? (0, 0.9) : null);
        return aircraft;
    }
}
