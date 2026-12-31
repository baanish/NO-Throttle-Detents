using NuclearOptionDetents.Core;
using static NuclearOptionDetents.Tests.Check;

namespace NuclearOptionDetents.Tests;

internal static class AircraftTests
{
    private const AirbrakePath None = AirbrakePath.None;
    private const AirbrakePath Component = AirbrakePath.Component;
    private const AirbrakePath Split = AirbrakePath.Split;

    private static readonly AircraftProfile Profile = new(
        Enabled: true, None, HasAfterburner: false, AfterburnerNozzleCount: 1, AfterburnerStart: 0.9f, AfterburnerEnd: 1f,
        DryDetentPercentages: string.Empty, DryDetentHoldMilliseconds: 200, DetectEndpoints: true);

    public static void EveryPresetIsConfirmedByItsOwnPartsOnly()
    {
        foreach (var (id, airbrake, nozzles, start) in new[]
        {
            ("1509_palafighter1", Component, 1, 0.9f),
            ("Aryx_CargoPlane1", Split, 0, 0),
            ("Aryx_F16M_KingViper", Component, 1, 0.9f),
            ("Aryx_F22E_StrikeRaptor", Component, 2, 0.95f),
            ("Aryx_Interceptor1", Component, 2, 0.9f),
            ("Aryx_LightFighter1", Component, 2, 0.9f),
            ("Aryx_PropAttacker1", Split, 0, 0),
            ("baanish_centurion", Split, 0, 0),
            ("baanish_icarus", Component, 1, 0.9f),
            ("CAS1", Split, 0, 0),
            ("COIN", None, 0, 0),
            ("Darkreach", Split, 0, 0),
            ("EW1", None, 0, 0),
            ("FastBomber1", Split, 4, 0.9f),
            ("Fighter1", Component, 1, 0.9f),
            ("Multirole1", Split, 2, 0.9f),
            ("P_Trisurface1", Split, 2, 0.9f),
            ("PB22Trident", Split, 2, 0.9f),
            ("SmallFighter1", Component, 1, 0.9f),
            ("trainer", Component, 0, 0),
            ("VTOLTrainer1", Component, 0, 0),
        })
        {
            var preset = AirframePresetCatalog.Find(id)!;
            Equal(false, preset.Collective);
            Equal(airbrake == Component ? 0f : null, preset.ConfirmIdle(airbrakes: 1, splitSurfaces: 0));
            Equal(airbrake == Split ? 0f : null, preset.ConfirmIdle(airbrakes: 0, splitSurfaces: 1));
            Equal(nozzles > 0, preset.Afterburner is not null);
            if (preset.Afterburner is not { } afterburner)
            {
                continue;
            }

            // Every preset stops at 90%, also the F-22E, whose nozzles start later.
            Equal(0.9f, afterburner.Confirm(Nozzles(nozzles, start)));
            Equal(null, afterburner.Confirm(Nozzles(nozzles - 1, start)));
            Equal(null, afterburner.Confirm(Nozzles(nozzles + 1, start)));
            Equal(null, afterburner.Confirm(Nozzles(nozzles - 1, start).Append([new(start - 0.05f, 1f)]).ToArray()));
            Equal(null, afterburner.Confirm(Nozzles(nozzles - 1, start).Append([]).ToArray()));
        }
    }

    public static void ALiveNozzleThatStartsEarlierMovesTheStopDown()
    {
        var afterburner = AirframePresetCatalog.Find("Multirole1")!.Afterburner!;
        Equal(0.8996f, afterburner.Confirm(Nozzles(2, 0.8996f)));
        Equal(0.9f, afterburner.Confirm(Nozzles(2, 0.9004f)));
    }

    public static void PresetsAreFoundWhateverTheCasingAndWinOverAProfile()
    {
        var profile = Profile with { AirbrakePath = Component, HasAfterburner = true };
        Equal(AirframePresetCatalog.Find("Multirole1"), Seat("MULTIROLE1", profile).Systems);
        Equal(null, AirframePresetCatalog.Find("NewAircraft_0"));
    }

    public static void CollectiveAircraftAreNeverSearched()
    {
        foreach (var id in new[] { "AttackHelo1", "QuadVTOL1", "UtilityHelo1" })
        {
            Equal(true, Seat(id).IsCollective);
        }

        var jet = new SeatedAircraft("Multirole1", string.Empty, collective: true, default);
        Equal(true, jet.IsCollective);
        Equal(false, jet.BeginScan(0));
    }

    public static void AProfileNamesTheSystemsOfAnAircraftWithoutAPreset()
    {
        var systems = Seat("Jet", Profile with
        {
            AirbrakePath = Component, HasAfterburner = true, AfterburnerNozzleCount = 2, AfterburnerStart = 0.82f,
        }).Systems!;
        Equal(0f, systems.ConfirmIdle(airbrakes: 1, splitSurfaces: 0));
        Equal(0.82f, systems.Afterburner!.Confirm(Nozzles(2, 0.82f)));
        Equal(null, systems.Afterburner!.Confirm(Nozzles(1, 0.82f)));

        Equal(null, Seat("Jet", Profile with { Enabled = false, AirbrakePath = Component }).Systems);
        Equal(null, Seat("Jet", Profile with { HasAfterburner = true, AfterburnerStart = 1f }).Systems);
    }

    public static void TheGaugeOnlyFillsInWhatNobodyNamed()
    {
        Equal(true, default(AircraftProfile).AllowsGaugeDetection);
        Equal(true, (Profile with { DryDetentPercentages = "67" }).AllowsGaugeDetection);
        Equal(false, (Profile with { DetectEndpoints = false }).AllowsGaugeDetection);
        Equal(false, (Profile with { HasAfterburner = true, AfterburnerStart = 1f }).AllowsGaugeDetection);

        // The gauge names an airbrake but not its kind, and an afterburner without its nozzle count.
        var gauge = new AirframeSystems(AirbrakeComponent: true, SplitAirbrake: true, new ExpectedAfterburner(0.9f));
        Equal(0f, gauge.ConfirmIdle(airbrakes: 1, splitSurfaces: 0));
        Equal(0f, gauge.ConfirmIdle(airbrakes: 0, splitSurfaces: 1));
        Equal(null, gauge.ConfirmIdle(airbrakes: 0, splitSurfaces: 0));
        Equal(0.85f, gauge.Afterburner!.Confirm(Nozzles(3, 0.85f)));
        Equal(null, gauge.Afterburner!.Confirm([]));
        Equal(null, gauge.Afterburner!.Confirm([.. Nozzles(1, 0.85f), .. Nozzles(1, 0.9f)]));
    }

    public static void MissingPartsAreSearchedForAFewTimes()
    {
        var aircraft = Seat("Multirole1");
        Equal(true, aircraft.BeginScan(0));
        Equal(false, aircraft.BeginScan(0.2f));
        for (var scan = 2; scan <= SeatedAircraft.MaximumScans; scan++)
        {
            Equal(true, aircraft.BeginScan(scan));
        }

        Equal(false, aircraft.BeginScan(100));
        aircraft.UseProfile(Profile, 100);
        Equal(true, aircraft.BeginScan(101));
        aircraft.Confirm(0, 0.9);
        Equal(false, aircraft.BeginScan(102));
    }

    public static void AChangedLayoutStartsTheDetentsOver()
    {
        var aircraft = Seat("Multirole1", Profile with { DryDetentPercentages = "50" });
        var detents = aircraft.Detents;
        aircraft.Confirm(null, null);
        aircraft.UseProfile(Profile with { DryDetentPercentages = "50" }, 0);
        Equal(true, ReferenceEquals(detents, aircraft.Detents));

        aircraft.Confirm(0, 0.9);
        Equal(true, aircraft.UsePercentRange((0, 0.9)));
        Equal(new DetentLayout(0, 0.9, aircraft.Detents.Layout.Custom, 0.2), aircraft.Detents.Layout);
        Near(0.45, aircraft.Detents.Layout.Custom.Single().Position);

        // A changed profile needs its endpoints confirmed again, but the gauge still shows the same range.
        aircraft.UseProfile(Profile with { DryDetentPercentages = "100, 20" }, 0);
        Equal(0, aircraft.CustomDetentCount);
        aircraft.UseProfile(Profile with { DryDetentPercentages = "20" }, 0);
        Equal(null, aircraft.Detents.Layout.Idle);
        Near(0.18, aircraft.Detents.Layout.Custom.Single().Position);
    }

    public static void OneBadPercentageTurnsCustomDetentsOff()
    {
        foreach (var (text, expected) in new[]
        {
            ("67, 82.5,67", "0.67 0.825"),
            ("90,10", "0.1 0.9"),
            ("10,20,30,40,50,60,70,80", "0.1 0.2 0.3 0.4 0.5 0.6 0.7 0.8"),
            ("10,20,30,40,50,60,70,80,90", ""),
            ("67,nope", ""),
            ("67,", ""),
            ("0", ""),
            ("100", ""),
            ("", ""),
        })
        {
            var fractions = (Profile with { DryDetentPercentages = text }).ParseDryDetents();
            Equal(expected, string.Join(" ", fractions.Select(fraction => FormattableString.Invariant($"{fraction:0.###}"))));
        }

        Equal(0, (Profile with { Enabled = false, DryDetentPercentages = "67" }).ParseDryDetents().Length);
    }

    public static void TheSavedAircraftListSurvivesARoundTripAndHandEdits()
    {
        var aircraft = new[] { ("aryx.f16m", "F-16M Viper"), ("jet;=%", "50% Jet; = / Prototype") };
        Equal(string.Join("|", aircraft), string.Join("|", DetectedAircraftList.Parse(DetectedAircraftList.Serialize(aircraft))));

        Equal("(valid, Valid Aircraft)|(unnamed, unnamed)",
            string.Join("|", DetectedAircraftList.Parse("broken;%=bad;valid=Valid%20Aircraft;=missing-id;unnamed=;")));
    }

    private static SeatedAircraft Seat(string id, AircraftProfile profile = default) => new(id, string.Empty, collective: false, profile);

    private static AfterburnerRange[][] Nozzles(int count, float start) =>
        Enumerable.Repeat(new[] { new AfterburnerRange(start, 1f) }, count).ToArray();
}
