using System.Reflection;
using BepInEx.Logging;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using Rewired;
using UnityEngine;

namespace NuclearOptionDetents.Game;

/// <summary>
/// Runs the detents of the aircraft the local player flies. Each frame it reads the throttle into a
/// <see cref="ThrottleFrame"/>, lets the detents decide, and writes their answer back. All it remembers about a flight
/// is its seat, and <see cref="Reset"/> throws that away.
/// </summary>
internal sealed class DetentController(ModConfig config, ManualLogSource log)
{
    /// <summary>The running controller, for the patches and the F1 menu, which the game and BepInEx call without one.</summary>
    public static DetentController? Current { get; set; }

    private readonly HashSet<string> _loggedFailures = new();
    private Seat? _seat;

    /// <summary>Whether the throttle patch is installed. Without it the detents never run.</summary>
    public bool IsPatched { get; set; }

    public Aircraft? LocalAircraft => _seat?.Aircraft;
    public string? AircraftId => _seat?.Info.Id;
    public ThrottleDetents? Detents => _seat?.Info.Detents;

    /// <summary>The detent to show on the HUD.</summary>
    public HeldDetent? Indicator => config.IndicatorEnabled ? Detents?.Held : null;

    public string StatusLine
    {
        get
        {
            var info = _seat?.Info;
            var aircraft = string.IsNullOrWhiteSpace(info?.Name) ? "No aircraft" : info!.Name;
            var id = string.IsNullOrWhiteSpace(info?.Id) ? string.Empty : $" ({info!.Id})";
            return $"{aircraft}{id} | {DetentStatus.Describe(IsPatched, config.ReadDetents(), info)}";
        }
    }

    /// <summary>Runs after the game, or a mod that replaces its method, has moved the throttle for this frame.</summary>
    public void ObserveThrottle(PilotPlayerState state, MethodBase throttleMethod, bool gameMethodRan)
    {
        var aircraft = state.pilot?.aircraft;
        if (state.player is null || aircraft == null || state.controlInputs is null)
        {
            Reset("local input reference lost");
            return;
        }

        if (!GameManager.IsLocalAircraft(aircraft))
        {
            Reset("throttle observer was not attached to the local aircraft");
            return;
        }

        if (_seat is not { } seat || seat.State != state || seat.Aircraft != aircraft)
        {
            _seat = seat = TakeSeat(state, aircraft);
        }

        var info = seat.Info;
        info.UseProfile(config.Profiles.Read(info.Id), Time.time);
        if (info.BeginScan(Time.time))
        {
            ScanParts(aircraft, info);
        }

        var settings = config.ReadDetents();
        var frame = ReadFrame(state, ThrottleOwnership.Read(throttleMethod, gameMethodRan), info, settings);
        LogChanges(info.LastFrame, frame);
        info.LastFrame = frame;
        seat.ObservedFrame = Time.frameCount;
        if (info.Detents.Update(frame, settings) is var (throttle, accumulator))
        {
            state.controlInputs.throttle = throttle;
            state.simulatedThrottle = accumulator;
        }
    }

    /// <summary>
    /// Runs after the game has read all the player's controls. The game skips the throttle while controls are off or
    /// the pilot blacks out, and a hold must not count on through that.
    /// </summary>
    public void ObserveControls(PilotPlayerState state)
    {
        if (_seat is { } seat && seat.State == state && seat.ObservedFrame != Time.frameCount &&
            (!GameManager.flightControlsEnabled || Time.timeScale <= 0f || state.pilotStrength < 0.2f))
        {
            seat.Info.Detents.CancelHolds();
        }
    }

    public void LeaveSeat(PilotPlayerState state)
    {
        if (_seat?.State == state)
        {
            Reset("leaving player pilot state");
        }
    }

    /// <summary>
    /// Reads the percentage range that custom detents follow from the HUD's throttle gauge. The game can build the
    /// HUD after the player takes the seat and can rebuild it in flight, so this runs every frame until there is one.
    /// </summary>
    public void FindGauge()
    {
        if (_seat is { } seat && seat.Gauge == null)
        {
            ReadGauge(seat);
        }
    }

    private void ReadGauge(Seat seat)
    {
        var hud = SceneSingleton<FlightHud>.i;
        seat.Gauge = hud != null ? hud.GetComponentInChildren<ThrottleGauge>(true) : null;
        (double Start, double End)? found = null;
        if (seat.Gauge != null)
        {
            Attempt("Throttle gauge range discovery", () => found = AircraftParts.ReadPercentRange(seat.Gauge));
        }

        if (seat.Info.UsePercentRange(found) && found is var (start, end) && seat.Info.CustomDetentCount > 0)
        {
            LogDebug($"Custom detent HUD range for {seat.Info.Id}: {start:0.####}..{end:0.####}");
        }
    }

    /// <summary>Forgets the flight. The next throttle frame takes the seat again.</summary>
    public void Reset(string reason)
    {
        if (_seat is not { } seat)
        {
            return;
        }

        _seat = null;
        LogYield(seat.Info.LastFrame.HeldByPauels, default);
        LogDebug($"Detent state reset: {reason}");
    }

    /// <summary>A failure leaves the throttle as the game set it. Only the first of its kind is logged.</summary>
    public void LogFailureOnce(string operation, Exception exception)
    {
        if (_loggedFailures.Add(operation))
        {
            log.LogWarning($"{operation} failed open: {exception.GetType().Name}: {exception.Message}");
        }
    }

    private Seat TakeSeat(PilotPlayerState state, Aircraft aircraft)
    {
        var definition = aircraft.definition;
        var id = definition.jsonKey ?? string.Empty;
        var name = definition.unitName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(id))
        {
            config.Profiles.AddSeated(id, name);
        }

        var info = new SeatedAircraft(id, name, state.collective, config.Profiles.Read(id))
        {
            // The player still holds the same key or lever when the aircraft changes without leaving the seat.
            LastFrame = _seat?.Info.LastFrame ?? default,
        };
        var known = info.Systems is not null;
        if (info.BeginScan(Time.time))
        {
            ScanParts(aircraft, info);
        }

        LogDebug($"Detents attached to {name} ({id}): allowlisted={known}, " +
            $"airbrake={info.Detents.Layout.Idle.HasValue}, afterburner={info.Detents.Layout.Afterburner.HasValue}, " +
            $"customDetents={info.CustomDetentCount}, throttleDevice={info.LastFrame.Device}, " +
            $"throttleUseNegative={PlayerSettings.throttleUseNegative}");
        return new Seat(state, aircraft, info);
    }

    /// <summary>
    /// Confirms the systems the aircraft should have by its live parts. Each step fails alone, so losing one endpoint
    /// to a game update leaves the other working.
    /// </summary>
    private void ScanParts(Aircraft aircraft, SeatedAircraft info)
    {
        Attempt("Local throttle gauge discovery", () => info.UseGaugeSystems(
            info.Systems is null ? AircraftParts.ReadGaugeSystems(aircraft) : null));

        var (idle, afterburner) = (info.Detents.Layout.Idle, info.Detents.Layout.Afterburner);
        var (airbrakes, splitSurfaces, nozzleCount) = (0, 0, 0);
        Attempt("Local airbrake discovery", () =>
        {
            airbrakes = info.Systems is { AirbrakeComponent: true } ? AircraftParts.Airbrakes(aircraft).Length : 0;
            splitSurfaces = airbrakes == 0 && info.Systems is { SplitAirbrake: true } ? AircraftParts.SplitSurfaces(aircraft).Length : 0;
            idle = info.Systems?.ConfirmIdle(airbrakes, splitSurfaces);
        });
        Attempt("Local afterburner discovery", () =>
        {
            if (info.Systems?.Afterburner is { } expected)
            {
                var nozzles = AircraftParts.Nozzles(aircraft).Select(AircraftParts.AfterburnerRanges).ToArray();
                nozzleCount = nozzles.Length;
                afterburner = expected.Confirm(nozzles);
            }
        });
        info.Confirm(idle, afterburner);
        LogDebug($"Capability scan {info.Scans}/{SeatedAircraft.MaximumScans} for {info.Id}: " +
            $"airbrakes={airbrakes}, splitSurfaces={splitSurfaces}, nozzles={nozzleCount}, " +
            $"afterburnerAggregateConfirmed={afterburner.HasValue}");
    }

    private void Attempt(string operation, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            LogFailureOnce(operation, exception);
        }
    }

    private static ThrottleFrame ReadFrame(
        PilotPlayerState state, in ThrottleOwnership ownership, SeatedAircraft info, in DetentSettings settings)
    {
        var player = state.player;
        var rawInput = player.GetAxisRaw("Throttle");
        var relativeAxis = PlayerSettings.throttleUseRelative;
        var inputFix = ownership.InputFix;
        var device = (inputFix is null ? ReadDevice(player) : ReadDeviceLikePauels(player)) ?? info.LastFrame.Device;
        var pauelsInput = inputFix?.RelativeInput(device, relativeAxis, rawInput);
        var held = pauelsInput.HasValue ? inputFix!.HeldEndpoints : default;
        var layout = info.Detents.Layout;
        var throttle = state.controlInputs.throttle;
        return new ThrottleFrame
        {
            Time = Time.time,
            DeltaTime = Time.deltaTime,
            // An inverted collective turns the accumulator's range upside down.
            Throttle = state.collective && PlayerSettings.invertCollective ? 1 - throttle : throttle,
            Accumulator = state.simulatedThrottle,
            // PauelsRandomFixes uses the signed range for a relative axis whatever the game's own setting says.
            SignedAccumulator = PlayerSettings.throttleUseNegative ||
                relativeAxis && ownership.Stepper is ThrottleStepper.PauelsInputFix or ThrottleStepper.PauelsRelativeVelocity,
            RawInput = rawInput,
            Command = pauelsInput is { } input ? ThrottleFrame.CommandFrom(input, 0)
                : ThrottleFrame.CommandFrom(rawInput,
                    ownership.Stepper == ThrottleStepper.PauelsRelativeVelocity ? 0 : ThrottleFrame.VanillaDeadzone),
            Device = device,
            Relative = relativeAxis || pauelsInput.HasValue || device == ThrottleDevice.Digital,
            Interrupted = !GameManager.flightControlsEnabled || Time.timeScale <= 0f || player.GetButton("Axis Modifier"),
            AutoHover = state.pilot.aircraft.IsAutoHoverEnabled(),
            SteppedByGame = ownership.Stepper == ThrottleStepper.Game,
            UnknownReplacement = ownership.Stepper == ThrottleStepper.Unknown,
            PatchedByOthers = ownership.PatchedByOthers,
            HeldByPauels = new(
                held.Idle && settings.Idle.Enabled && layout.Idle.HasValue,
                held.Afterburner && settings.Afterburner.Enabled && layout.Afterburner.HasValue),
        };
    }

    /// <summary>The device moving the throttle now, or null when none is, so that letting go of a key keeps the last one.</summary>
    private static ThrottleDevice? ReadDevice(Player player)
    {
        ThrottleDevice? device = null;
        var sources = player.GetCurrentInputSources("Throttle");
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];
            if (source.controllerType != ControllerType.Keyboard && source.actionElementMap?.elementType != ControllerElementType.Button)
            {
                return ThrottleDevice.Analog;
            }

            device = ThrottleDevice.Digital;
        }

        return device;
    }

    /// <summary>The same with ThrottleInputFix's own order: a button first, then a split axis, then a full axis.</summary>
    private static ThrottleDevice? ReadDeviceLikePauels(Player player)
    {
        ThrottleDevice? device = null;
        var sources = player.GetCurrentInputSources("Throttle");
        for (var index = 0; index < sources.Count; index++)
        {
            if (sources[index].actionElementMap is not { } map)
            {
                continue;
            }

            if (map.ShowInField(AxisRange.Positive) || map.ShowInField(AxisRange.Negative))
            {
                if (map.elementType == ControllerElementType.Button)
                {
                    return ThrottleDevice.Digital;
                }

                device = ThrottleDevice.SplitAnalog;
            }
            else if (map.ShowInField(AxisRange.Full))
            {
                device ??= ThrottleDevice.Analog;
            }
        }

        return device;
    }

    private void LogChanges(in ThrottleFrame last, in ThrottleFrame frame)
    {
        if (frame.Device != last.Device)
        {
            LogDebug($"Throttle input device changed: {frame.Device}");
        }

        if (frame.ForeignControl != last.ForeignControl)
        {
            LogDebug(frame.ForeignControl
                ? "Detents bypassed: Another mod is controlling throttle"
                : "Detents resumed: relative throttle control returned");
        }

        LogYield(last.HeldByPauels, frame.HeldByPauels);
    }

    private void LogYield(Endpoints last, Endpoints held)
    {
        if (held != last)
        {
            log.LogInfo(held.Any
                ? $"Detents yielded to PauelsRandomFixes: idle={held.Idle}, afterburner={held.Afterburner}"
                : "Detents no longer yielding endpoints to PauelsRandomFixes");
        }
    }

    private void LogDebug(string message)
    {
        if (config.DebugLogging.Value)
        {
            log.LogInfo(message);
        }
    }

    /// <summary>One stay in one aircraft: the game's objects, and what the mod knows about them.</summary>
    private sealed class Seat(PilotPlayerState state, Aircraft aircraft, SeatedAircraft info)
    {
        public PilotPlayerState State => state;
        public Aircraft Aircraft => aircraft;
        public SeatedAircraft Info => info;
        public ThrottleGauge? Gauge { get; set; }

        /// <summary>The last frame in which the throttle was observed.</summary>
        public int ObservedFrame { get; set; }
    }
}
