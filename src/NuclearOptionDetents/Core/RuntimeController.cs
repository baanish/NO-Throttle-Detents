using BepInEx.Logging;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Patches;
using Rewired;
using UnityEngine;

namespace NuclearOptionDetents.Core;

/// <summary>
/// Single owner of the local pilot's detent state. Harmony patches only report what they saw here,
/// which keeps every gating decision (preset, live components, player settings, hold timers) in one place
/// and keeps remote aircraft out of it entirely.
/// </summary>
internal sealed class RuntimeController
{
    private const int MaxCapabilityDiscoveryAttempts = 12;
    private const float CapabilityDiscoveryRetrySeconds = 0.25f;

    public static RuntimeController? Current { get; internal set; }

    private readonly ModConfig _config;
    private readonly ManualLogSource _log;
    private readonly HashSet<string> _reportedFailures = new();
    private ThrottleObserverState _throttleObserver = ThrottleObserverState.Starting;
    private ThrottleFrame _throttleFrame;
    private Seat? _seat;

    public RuntimeController(ModConfig config, ManualLogSource log)
    {
        _config = config;
        _log = log;
    }

    /// <summary>Status line for the config UI. Never throws: a failed check reports caution rather than breaking the settings window.</summary>
    public string BestEffortReadiness
    {
        get
        {
            try
            {
                var seat = _seat;
                var settings = _config.ReadEffective(seat?.AirframeId ?? string.Empty);
                var expected = seat is not null && (seat.Preset is not null || seat.GaugeEndpoints.HasValue)
                    ? new EndpointDetents(seat.ExpectsAirbrake, seat.ExpectsAfterburner)
                    : (EndpointDetents?)null;
                var throttleInput = _throttleFrame.Relative ? ThrottleInputState.Relative
                    : _throttleFrame.Device == ThrottleInputDevice.Unknown ? ThrottleInputState.Unobserved
                    : ThrottleInputState.Absolute;
                var customDetents = seat is null || seat.CustomDryDetentFractions.Length == 0
                    ? CustomDetentState.NotConfigured
                    : seat.CustomDetentsApply ? CustomDetentState.Enabled : CustomDetentState.RangeUnavailable;
                return RuntimeReadinessPolicy.Evaluate(new RuntimeReadinessInput(
                    MasterEnabled: settings.Enabled,
                    Enabled: new EndpointDetents(settings.IdleEnabled, settings.AfterburnerEnabled),
                    ThrottleObserver: _throttleObserver,
                    HasPlayerAircraft: seat is not null,
                    AirframeSupported: seat is not null && (seat.Preset is not null ||
                        seat.GaugeEndpoints is { Airbrake: true } or { Afterburner: not null } ||
                        seat.CustomDryDetentFractions.Length > 0),
                    IsCollective: seat is not null && !AirframePresetCatalog.AllowsNonCollectiveDetents(seat.Preset, seat.Collective),
                    ThrottleInput: throttleInput,
                    Expected: expected,
                    Confirmed: new EndpointDetents(seat?.IdleBoundary.HasValue == true, seat?.AfterburnerBoundary.HasValue == true),
                    Yielded: new EndpointDetents(
                        Idle: settings.IdleEnabled && _throttleFrame.PrfDetents.Idle,
                        Afterburner: settings.AfterburnerEnabled && _throttleFrame.PrfDetents.Afterburner),
                    CustomDetents: customDetents,
                    ForeignThrottle: _throttleFrame.ForeignActive));
            }
            catch
            {
                return "CAUTION - Status check failed";
            }
        }
    }

    public string CurrentAircraftDisplayName =>
        string.IsNullOrWhiteSpace(_seat?.AirframeName) ? "No aircraft" : _seat!.AirframeName;
    public string CurrentAircraftId => _seat?.AirframeId ?? string.Empty;
    public DetentIndicator Indicator => _seat?.Indicator ?? default;
    internal Aircraft? LocalAircraft => _seat?.Aircraft;
    internal DetentRuntimeSnapshot DetentSnapshot => _seat?.Runtime.Snapshot ?? default;
    internal double? EffectiveSimulatedThrottle => _seat?.EffectiveSimulatedThrottle;

    internal bool HasCustomThrottleDisplayRange(Aircraft aircraft) =>
        _seat is { } seat && ReferenceEquals(seat.Aircraft, aircraft) && seat.CustomDisplayRange.HasValue;

    /// <summary>Updates or clears custom detents from the local cockpit gauge's percentage range.</summary>
    internal void SetCustomThrottleDisplayRange(Aircraft aircraft, (double Start, double End)? range)
    {
        if (_seat is not { } seat || !ReferenceEquals(seat.Aircraft, aircraft))
        {
            return;
        }

        if (range is { } r)
        {
            if (!double.IsFinite(r.Start) || !double.IsFinite(r.End) || r.End <= r.Start)
            {
                return;
            }
            var clamped = (Start: SimulatedThrottleMapping.ClampPublic(r.Start), End: SimulatedThrottleMapping.ClampPublic(r.End));
            if (clamped.End <= clamped.Start)
            {
                return;
            }
            range = clamped;
        }

        if (seat.CustomDisplayRange == range)
        {
            return;
        }

        seat.CustomDisplayRange = range;
        RebuildRuntime(seat, _config.ReadEffective(seat.AirframeId));
        if (range is { } applied && seat.Settings.DebugLogging && seat.CustomDryDetentFractions.Length > 0)
        {
            _log.LogInfo($"Custom detent HUD range for {seat.AirframeId}: {applied.Start:0.####}..{applied.End:0.####}");
        }
    }

    /// <summary>Records whether the throttle patch installed; a missing patch never claims to be active.</summary>
    public void SetPatchStatus(bool throttleObserverActive) =>
        _throttleObserver = throttleObserverActive ? ThrottleObserverState.Active : ThrottleObserverState.Unavailable;

    public void ObserveThrottle(PilotPlayerState state, ThrottlePatchObservation patch)
    {
        try
        {
            if (RuntimeCompatibility.Throttle is not { } bindings)
            {
                ResetAll("throttle accessors unavailable");
                return;
            }

            var player = bindings.Player(state);
            var collective = bindings.Collective(state);
            var pilot = bindings.Pilot(state);
            var aircraft = ReferenceEquals(pilot, null) ? null : bindings.Aircraft(pilot);
            var inputs = bindings.Inputs(state);
            if (ReferenceEquals(player, null) || !RuntimeCompatibility.IsAlive(aircraft) || ReferenceEquals(inputs, null))
            {
                ResetAll("local input reference lost");
                return;
            }
            if (!bindings.IsLocalAircraft(aircraft!))
            {
                ResetAll("throttle observer was not attached to the local aircraft");
                return;
            }

            var simulationTime = Time.time;
            if (_seat is not { } seat ||
                !ReferenceEquals(seat.State, state) ||
                !ReferenceEquals(seat.Aircraft, aircraft) ||
                !ReferenceEquals(seat.Inputs, inputs) ||
                seat.Collective != collective)
            {
                seat = Attach(state, aircraft!, inputs, collective, simulationTime);
            }

            var settings = _config.ReadEffective(seat.AirframeId);
            EnsureSettings(seat, settings, simulationTime);
            if (RefreshLocalCapabilities(seat, simulationTime))
            {
                RebuildRuntime(seat, settings);
            }

            UpdateThrottle(seat, player, bindings, patch, simulationTime);
        }
        catch (Exception exception)
        {
            ResetAll("throttle observation failed");
            LogFailureOnce("Throttle observation", exception);
        }
    }

    private void UpdateThrottle(
        Seat seat, Player player, RuntimeCompatibility.ThrottleFields bindings, ThrottlePatchObservation patch, float simulationTime)
    {
        var settings = seat.Settings;
        var prf = patch.Prf;
        var rawThrottle = player.GetAxisRaw("Throttle");
        var axisModifierHeld = player.GetButton("Axis Modifier");
        var requestedThrottle = seat.Inputs.throttle;
        var throttleDevice = ReadThrottleDevice(player, usePrfPrecedence: prf is not null);
        if (throttleDevice != _throttleFrame.Device && settings.DebugLogging)
        {
            _log.LogInfo($"Throttle input device changed: {throttleDevice}");
        }

        var relativeAxis = PlayerSettings.throttleUseRelative;
        var prfFrame = prf is not null ? prf.ReadFrame(throttleDevice, relativeAxis, rawThrottle) : default;
        var relativeThrottle = relativeAxis || prfFrame.IsRelative || throttleDevice == ThrottleInputDevice.Digital;

        var reverseDirection = seat.Collective && PlayerSettings.invertCollective;
        var controlsEnabled = GameManager.flightControlsEnabled;
        var paused = Time.timeScale <= 0f;
        var command = ThrottleCommands.FromRawAxis(
            prfFrame.IsRelative ? prfFrame.Input : rawThrottle,
            reverseDirection,
            prfFrame.IsRelative || patch.Source == ThrottleInputSource.LegacyPrf ? 0f : ThrottleCommands.VanillaInputDeadzone);
        ref var simulatedThrottle = ref bindings.SimulatedThrottle(seat.State);
        var range = PlayerSettings.throttleUseNegative ||
            (relativeAxis && patch.Source is ThrottleInputSource.Prf or ThrottleInputSource.LegacyPrf)
            ? SimulatedThrottleRange.NegativeOneToOne
            : SimulatedThrottleRange.ZeroToOne;
        var foreignActive = patch.Source == ThrottleInputSource.UnknownReplacement ||
            ThrottleOutputOwnership.IsForeignControlActive(
                patch.HasForeignPatches, requestedThrottle, simulatedThrottle, range, invertOutput: reverseDirection);
        if (foreignActive != _throttleFrame.ForeignActive && settings.DebugLogging)
        {
            _log.LogInfo(foreignActive
                ? "Detents bypassed: Another mod is controlling throttle"
                : "Detents resumed: relative throttle control returned");
        }

        var customDetentsApply = seat.CustomDetentsApply;
        var idleConfigured = settings.IdleEnabled && seat.IdleBoundary.HasValue;
        var afterburnerConfigured = settings.AfterburnerEnabled && seat.AfterburnerBoundary.HasValue;
        var prfDetents = new EndpointDetents(
            Idle: prfFrame.Detents.Idle && idleConfigured,
            Afterburner: prfFrame.Detents.Afterburner && afterburnerConfigured);
        if (prfDetents != _throttleFrame.PrfDetents)
        {
            _log.LogInfo(prfDetents == default
                ? "Detents no longer yielding endpoints to PauelsRandomFixes"
                : $"Detents yielded to PauelsRandomFixes: idle={prfDetents.Idle}, afterburner={prfDetents.Afterburner}");
        }
        _throttleFrame = new(throttleDevice, relativeThrottle, prfDetents, foreignActive);

        var idleApplies = idleConfigured && !prfDetents.Idle;
        var afterburnerApplies = afterburnerConfigured && !prfDetents.Afterburner;
        var allStopsYielded = prfDetents.Any && !idleApplies && !afterburnerApplies && !customDetentsApply;
        var detentsAllowed = relativeThrottle && !bindings.AutoHover(seat.Aircraft) && !foreignActive && !allStopsYielded &&
            (seat.IdleBoundary.HasValue || seat.AfterburnerBoundary.HasValue || customDetentsApply);

        var sensitivityEnabled = settings.ThrottleSensitivity != 1f && RelativeThrottleSensitivity.ShouldApply(
            settings.Enabled, relativeThrottle, detentsAllowed, controlsEnabled, paused, axisModifierHeld,
            patch.Source != ThrottleInputSource.Original, seat.EffectiveSimulatedThrottle.HasValue);
        var effectiveSimulated = RelativeThrottleSensitivity.Apply(
            seat.EffectiveSimulatedThrottle.GetValueOrDefault(), simulatedThrottle, rawThrottle,
            Time.deltaTime, settings.ThrottleSensitivity, sensitivityEnabled);
        if (sensitivityEnabled)
        {
            requestedThrottle = (float)SimulatedThrottleMapping.ToPublic(effectiveSimulated, range);
        }

        var observation = new DetentRuntimeInput(
            simulationTime, requestedThrottle, command,
            MasterEnabled: settings.Enabled && detentsAllowed,
            IdleEnabled: idleApplies,
            AfterburnerEnabled: afterburnerApplies,
            ControlsEnabled: controlsEnabled,
            Paused: paused,
            AxisModifierHeld: axisModifierHeld,
            RelativeThrottleMode: relativeThrottle,
            SimulatedThrottle: effectiveSimulated,
            ThrottleRange: range);

        var interiorHold = seat.InteriorDetents.Update(observation, customDetentsApply);
        if (interiorHold.IsHeld)
        {
            requestedThrottle = (float)interiorHold.EffectiveThrottle;
            effectiveSimulated = interiorHold.SimulatedThrottle;
            observation = observation with
            {
                Throttle = requestedThrottle,
                SimulatedThrottle = effectiveSimulated,
                SuspendState = true,
            };
        }

        var snapshot = seat.Runtime.Update(observation);
        if (snapshot.IsHeld)
        {
            requestedThrottle = (float)snapshot.EffectiveThrottle;
            effectiveSimulated = snapshot.SimulatedThrottle;
        }
        if (sensitivityEnabled || interiorHold.IsHeld || snapshot.IsHeld)
        {
            seat.Inputs.throttle = requestedThrottle;
            simulatedThrottle = (float)effectiveSimulated;
        }

        seat.EffectiveSimulatedThrottle = effectiveSimulated;
        seat.Indicator = interiorHold.IsHeld
            ? DetentIndicator.FromInterior(interiorHold, settings.CustomAirframe.DryDetentHoldMilliseconds, settings.IndicatorEnabled)
            : DetentIndicator.FromEndpoint(snapshot, settings.IdleHoldMilliseconds, settings.AfterburnerHoldMilliseconds,
                settings.IndicatorEnabled, settings.IdleHoldReleases, settings.AfterburnerHoldReleases);
        seat.LastObservedFrame = Time.frameCount;
    }

    /// <summary>Covers frames the throttle observer missed: if controls are interrupted, pending holds are cancelled instead of resuming mid-count.</summary>
    public void ObserveControlFrame(PilotPlayerState state)
    {
        if (_seat is not { } seat || !ReferenceEquals(seat.State, state) || seat.LastObservedFrame == Time.frameCount)
        {
            return;
        }

        var controlsInterrupted = !GameManager.flightControlsEnabled ||
                                  Time.timeScale <= 0f ||
                                  RuntimeCompatibility.Throttle is { } bindings && bindings.Strength(state) < 0.2f;
        if (controlsInterrupted)
        {
            seat.Runtime.CancelPendingHolds();
            seat.InteriorDetents.Reset();
            seat.Indicator = default;
        }
    }

    /// <summary>Ignores other pilots' states, so only the local player leaving the seat clears the runtime.</summary>
    public void ResetIfLocalState(PilotPlayerState state)
    {
        if (_seat is { } seat && ReferenceEquals(seat.State, state))
        {
            ResetAll("leaving player pilot state");
        }
    }

    /// <summary>Drops all attached seat state; the reason is logged only under debug logging.</summary>
    public void ResetAll(string reason)
    {
        var shouldLog = _seat is { Settings.DebugLogging: true };
        var yielded = _throttleFrame.PrfDetents.Any;
        _seat = null;
        _throttleFrame = default;
        if (yielded)
        {
            _log.LogInfo("Detents no longer yielding endpoints to PauelsRandomFixes");
        }
        if (shouldLog)
        {
            _log.LogInfo($"Detent state reset: {reason}");
        }
    }

    public void ReportPatchFailure(string patchName, Exception exception) =>
        LogFailureOnce($"{patchName} patch", exception);

    private Seat Attach(PilotPlayerState state, Aircraft aircraft, ControlInputs inputs, bool collective, float time)
    {
        var seat = new Seat(state, aircraft, inputs, collective);
        if (RuntimeCompatibility.TryGetAirframeIdentity(aircraft, out seat.AirframeId, out seat.AirframeName))
        {
            _config.RegisterDetectedAircraft(seat.AirframeId, seat.AirframeName);
        }

        seat.Settings = _config.ReadEffective(seat.AirframeId);
        ResolveAirframePreset(seat);
        RefreshLocalCapabilities(seat, time);
        RebuildRuntime(seat, seat.Settings);
        _seat = seat;

        if (seat.Settings.DebugLogging)
        {
            _log.LogInfo(
                $"Detents attached to {seat.AirframeName} ({seat.AirframeId}): " +
                $"allowlisted={seat.Preset is not null}, airbrake={seat.IdleBoundary.HasValue}, afterburner={seat.AfterburnerBoundary.HasValue}, " +
                $"customDetents={seat.CustomDryDetentFractions.Length}, throttleDevice={_throttleFrame.Device}, " +
                $"throttleUseNegative={PlayerSettings.throttleUseNegative}");
        }

        return seat;
    }

    private void EnsureSettings(Seat seat, EffectiveSettings settings, float time)
    {
        if (seat.Settings.Equals(settings))
        {
            return;
        }

        var customAirframeChanged = seat.Settings.CustomAirframe != settings.CustomAirframe;
        seat.Settings = settings;
        if (customAirframeChanged)
        {
            ResolveAirframePreset(seat);
            seat.IdleBoundary = null;
            seat.AfterburnerBoundary = null;
            seat.GaugeEndpoints = null;
            seat.CapabilityAttempts = 0;
            seat.NextCapabilityDiscoveryTime = time + CapabilityDiscoveryRetrySeconds;
            RebuildRuntime(seat, settings);
            return;
        }

        seat.Runtime.Reconfigure(settings);
        seat.InteriorDetents.Reconfigure(settings.EndpointEpsilon, settings.ResetHysteresis);
    }

    private static void RebuildRuntime(Seat seat, EffectiveSettings settings)
    {
        seat.Runtime = new DetentRuntime(
            settings,
            seat.IdleBoundary ?? seat.Preset?.IdleAirbrakeBoundary ?? 0f,
            seat.AfterburnerBoundary ?? seat.Preset?.AfterburnerDetentBoundary ?? 1f);
        seat.InteriorDetents = new InteriorDetentRuntime(
            seat.CustomDisplayRange.HasValue ? seat.CustomDryDetentFractions : Array.Empty<double>(),
            seat.CustomDisplayRange?.Start ?? 0,
            seat.CustomDisplayRange?.End ?? 1,
            settings.CustomAirframe.DryDetentHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis);
        seat.LastObservedFrame = -1;
        seat.Indicator = default;
        seat.EffectiveSimulatedThrottle = null;
    }

    private static void ResolveAirframePreset(Seat seat)
    {
        AirframePresetCatalog.TryGet(seat.AirframeId, seat.Settings.CustomAirframe, out seat.Preset!);
        seat.CustomDryDetentFractions = seat.Settings.CustomAirframe.Matches(seat.AirframeId) &&
            seat.Settings.CustomAirframe.TryGetDryDetentFractions(out var fractions)
            ? fractions
            : Array.Empty<double>();
    }

    private bool RefreshLocalCapabilities(Seat seat, float time)
    {
        if (seat.CapabilityAttempts >= MaxCapabilityDiscoveryAttempts || time < seat.NextCapabilityDiscoveryTime ||
            !AirframePresetCatalog.AllowsNonCollectiveDetents(seat.Preset, seat.Collective))
        {
            return false;
        }

        var preset = seat.Preset;
        var needsGauge = preset is null && !seat.GaugeEndpoints.HasValue;
        if (needsGauge
            ? seat.AirframeId.Length == 0 || !seat.Settings.CustomAirframe.AllowsGaugeDetection(seat.AirframeId)
            : !(seat.ExpectsAirbrake && !seat.IdleBoundary.HasValue || seat.ExpectsAfterburner && !seat.AfterburnerBoundary.HasValue))
        {
            return false;
        }

        var priorBoundaries = (seat.IdleBoundary, seat.AfterburnerBoundary);
        seat.CapabilityAttempts++;
        seat.NextCapabilityDiscoveryTime = time + CapabilityDiscoveryRetrySeconds;
        if (needsGauge)
        {
            try
            {
                seat.GaugeEndpoints = ThrottleGaugeData.ReadEndpointHints(seat.Aircraft);
            }
            catch (Exception exception)
            {
                LogFailureOnce("Local throttle gauge discovery", exception);
            }
        }

        var gaugeAirbrake = seat.GaugeEndpoints?.Airbrake == true;
        var gaugeAfterburner = seat.GaugeEndpoints?.Afterburner;
        var ownedAirbrakes = 0;
        var ownedSplitSurfaces = 0;
        var ownedNozzles = 0;
        try
        {
            if (preset?.AirbrakePath == AirbrakePath.Component || gaugeAirbrake)
            {
                ownedAirbrakes = RuntimeCompatibility.FindOwnedAirbrakes(seat.Aircraft)?.Length ?? 0;
            }
            if (preset?.AirbrakePath == AirbrakePath.Split || gaugeAirbrake && ownedAirbrakes == 0)
            {
                ownedSplitSurfaces = RuntimeCompatibility.FindOwnedSplitSurfaces(seat.Aircraft)?.Length ?? 0;
            }
            seat.IdleBoundary = AirframePresetCatalog.ResolveIdleBoundary(preset, gaugeAirbrake,
                ownedAirbrakes, ownedSplitSurfaces);
        }
        catch (Exception exception)
        {
            LogFailureOnce("Local airbrake discovery", exception);
        }

        if (preset?.HasAfterburner == true || gaugeAfterburner.HasValue)
        {
            try
            {
                if (RuntimeCompatibility.FindOwnedNozzles(seat.Aircraft) is { } nozzles)
                {
                    var samples = nozzles.Select(RuntimeCompatibility.ReadAfterburnerRanges).ToArray();
                    ownedNozzles = samples.Length;
                    seat.AfterburnerBoundary = preset is null
                        ? AfterburnerCompatibility.InferDetentBoundary(gaugeAfterburner!.Value, samples)
                        : (AfterburnerCompatibility.TryAggregatePinnedRanges(preset, samples, out var start, out _)
                            ? AfterburnerCompatibility.ResolveDetentBoundary(preset, true, start)
                            : null);
                }
            }
            catch (Exception exception)
            {
                LogFailureOnce("Local afterburner discovery", exception);
            }
        }

        if (seat.Settings.DebugLogging)
        {
            _log.LogInfo(
                $"Capability scan {seat.CapabilityAttempts}/{MaxCapabilityDiscoveryAttempts} for {seat.AirframeId}: " +
                $"airbrakes={ownedAirbrakes}, splitSurfaces={ownedSplitSurfaces}, nozzles={ownedNozzles}, " +
                $"afterburnerAggregateConfirmed={seat.AfterburnerBoundary.HasValue}");
        }

        return priorBoundaries != (seat.IdleBoundary, seat.AfterburnerBoundary);
    }

    /// <summary>Keeps the last device on frames without Throttle input, so releasing a key does not drop a hold; a failure reads as Unknown, which stays vanilla.</summary>
    // Rewired returns a cached per-frame list, and indexing it avoids an enumerator allocation.
    private ThrottleInputDevice ReadThrottleDevice(Player player, bool usePrfPrecedence)
    {
        try
        {
            var sources = player.GetCurrentInputSources("Throttle");
            if (sources is null || sources.Count == 0)
            {
                return _throttleFrame.Device;
            }

            ThrottleInputDevice? device = null;
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var map = source.actionElementMap;
                if (!usePrfPrecedence)
                {
                    if (source.controllerType != ControllerType.Keyboard && map?.elementType != ControllerElementType.Button)
                    {
                        return ThrottleInputDevice.Analog;
                    }
                    device = ThrottleInputDevice.Digital;
                }
                else if (map is not null)
                {
                    if (map.ShowInField(AxisRange.Positive) || map.ShowInField(AxisRange.Negative))
                    {
                        if (map.elementType == ControllerElementType.Button)
                        {
                            return ThrottleInputDevice.Digital;
                        }
                        device = ThrottleInputDevice.SplitAnalog;
                    }
                    else if (map.ShowInField(AxisRange.Full))
                    {
                        device ??= ThrottleInputDevice.Analog;
                    }
                }
            }

            return device ?? _throttleFrame.Device;
        }
        catch (Exception exception)
        {
            LogFailureOnce("Throttle device detection", exception);
            return ThrottleInputDevice.Unknown;
        }
    }

    private void LogFailureOnce(string operation, Exception exception)
    {
        if (!_reportedFailures.Add(operation))
        {
            return;
        }

        _log.LogWarning($"{operation} failed open: {exception.GetType().Name}: {exception.Message}");
    }

    private readonly record struct ThrottleFrame(
        ThrottleInputDevice Device, bool Relative, EndpointDetents PrfDetents, bool ForeignActive);

    private sealed class Seat(PilotPlayerState state, Aircraft aircraft, ControlInputs inputs, bool collective)
    {
        public PilotPlayerState State { get; } = state;
        public Aircraft Aircraft { get; } = aircraft;
        public ControlInputs Inputs { get; } = inputs;
        public bool Collective { get; } = collective;
        public string AirframeId = string.Empty;
        public string AirframeName = string.Empty;
        public AirframePreset? Preset;
        public double[] CustomDryDetentFractions = Array.Empty<double>();
        public (double Start, double End)? CustomDisplayRange;
        public float? IdleBoundary;
        public float? AfterburnerBoundary;
        public (bool Airbrake, float? Afterburner)? GaugeEndpoints;
        public int CapabilityAttempts;
        public float NextCapabilityDiscoveryTime;
        public EffectiveSettings Settings;
        public DetentRuntime Runtime = null!;
        public InteriorDetentRuntime InteriorDetents = null!;
        public DetentIndicator Indicator;
        public double? EffectiveSimulatedThrottle;
        public int LastObservedFrame = -1;

        public bool ExpectsAirbrake => Preset?.HasAirbrake ?? GaugeEndpoints?.Airbrake == true;
        public bool ExpectsAfterburner => Preset?.HasAfterburner ?? GaugeEndpoints?.Afterburner.HasValue == true;
        public bool CustomDetentsApply =>
            AirframePresetCatalog.AllowsNonCollectiveDetents(Preset, Collective) &&
            CustomDisplayRange.HasValue && CustomDryDetentFractions.Length > 0;
    }
}
