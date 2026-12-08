using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Config;
using Rewired;
using UnityEngine;

namespace NuclearOptionDetents.Core;

internal enum ThrottleInputSource
{
    Original,
    Prf,
    LegacyPrf,
    UnknownReplacement,
}

internal readonly record struct ThrottlePatchObservation(
    ThrottleInputSource Source, bool HasForeignPatches, PrfThrottleInput? Prf);

/// <summary>
/// Single owner of the local pilot's detent state. Harmony patches only report what they saw here,
/// which keeps every gating decision (preset, live components, player settings, hold timers) in one place
/// and keeps remote aircraft out of it entirely.
/// </summary>
internal static class RuntimeController
{
    private const int MaxCapabilityDiscoveryAttempts = 12;
    private const float CapabilityDiscoveryRetrySeconds = 0.25f;
    private static ModConfig? _config;
    private static ManualLogSource? _log;
    private static DetentRuntime _runtime = new();
    private static InteriorDetentRuntime _interiorDetents = new(
        Array.Empty<double>(),
        displayStart: 0,
        displayEnd: 1,
        holdMilliseconds: 200,
        crossingEpsilon: 0.001,
        resetHysteresis: 0.02);
    private static EffectiveSettings _settings;
    private static DetentIndicatorSnapshot _indicator = DetentIndicatorSnapshot.Hidden;
    private static double? _effectiveSimulatedThrottle;
    private static LocalSeat _seat;
    private static AirframePreset? _activePreset;
    private static double[] _customDryDetentFractions = Array.Empty<double>();
    private static (double Start, double End)? _customDisplayRange;
    private static string _airframeId = string.Empty;
    private static string _airframeName = string.Empty;
    private static EndpointBoundaries _boundaries;
    private static (bool Airbrake, float? Afterburner)? _gaugeEndpoints;
    private static int _capabilityDiscoveryAttempts;
    private static float _nextCapabilityDiscoveryTime;
    private static int _lastObservedFrame = -1;
    private static bool? _throttleObserverActive;
    private const string ForeignThrottleOwner = "Another mod is controlling throttle";
    private static bool _foreignThrottleActive;
    private static EndpointDetents _prfDetents;
    private static ThrottleInputDevice _throttleDevice;
    private static bool _relativeThrottle;
    private static readonly HashSet<string> ReportedFailures = new();
    private static bool ExpectsAirbrake => _activePreset?.HasAirbrake ?? _gaugeEndpoints?.Airbrake == true;
    private static bool ExpectsAfterburner => _activePreset?.HasAfterburner ?? _gaugeEndpoints?.Afterburner.HasValue == true;

    private readonly record struct LocalSeat(
        PilotPlayerState? State, Aircraft? Aircraft, ControlInputs? Inputs, bool Collective);

    private record struct EndpointBoundaries(float? Idle, float? Afterburner);

    /// <summary>Called once at plugin load; the reset leaves the runtime in the same state as leaving an aircraft.</summary>
    public static void Initialize(ModConfig config, ManualLogSource log)
    {
        _config = config;
        _log = log;
        _throttleObserverActive = null;
        ResetAll("initialization");
    }

    /// <summary>Status line for the config UI. Never throws: a failed check reports caution rather than breaking the settings window.</summary>
    public static string BestEffortReadiness
    {
        get
        {
            try
            {
                var settings = ReadSettings();
                return RuntimeReadinessPolicy.Evaluate(new RuntimeReadinessInput(
                    MasterEnabled: settings.Enabled,
                    IdleEnabled: settings.IdleEnabled,
                    AfterburnerEnabled: settings.AfterburnerEnabled,
                    ThrottleObserverActive: _throttleObserverActive,
                    HasPlayerAircraft: !ReferenceEquals(_seat.State, null),
                    AirframeSupported: _activePreset is not null || _gaugeEndpoints is { Airbrake: true } or { Afterburner: not null } ||
                    _customDryDetentFractions.Length > 0,
                    IsCollective: !AirframePresetCatalog.AllowsNonCollectiveDetents(_activePreset, _seat.Collective),
                    ThrottleDevice: _throttleDevice,
                    AircraftCapabilitiesKnown: RuntimeReadinessPolicy.AreEnabledCapabilitiesKnown(
                        hasPreset: _activePreset is not null || _gaugeEndpoints.HasValue,
                        idleEnabled: settings.IdleEnabled,
                        afterburnerEnabled: settings.AfterburnerEnabled,
                        presetHasAirbrake: ExpectsAirbrake,
                        presetHasAfterburner: ExpectsAfterburner,
                        airbrakeConfirmed: _boundaries.Idle.HasValue,
                        afterburnerConfirmed: _boundaries.Afterburner.HasValue),
                    HasAirbrake: _boundaries.Idle.HasValue,
                    HasAfterburner: _boundaries.Afterburner.HasValue,
                    InteriorDetentsEnabled: CustomDetentsApply(),
                    InteriorDetentsConfigured: _customDryDetentFractions.Length > 0,
                    RelativeThrottle: _relativeThrottle,
                    ThrottleBypassReason: _foreignThrottleActive ? ForeignThrottleOwner : null,
                    Yielded: new EndpointDetents(
                        Idle: settings.IdleEnabled && _prfDetents.Idle,
                        Afterburner: settings.AfterburnerEnabled && _prfDetents.Afterburner)));
            }
            catch
            {
                return "CAUTION - Status check failed";
            }
        }
    }

    public static string CurrentAircraftDisplayName =>
        string.IsNullOrWhiteSpace(_airframeName) ? "No aircraft" : _airframeName;
    public static string CurrentAircraftId => _airframeId;

    /// <summary>Last evaluated HUD state; hidden whenever the runtime resets, so a stale line cannot survive an aircraft or scene change.</summary>
    public static DetentIndicatorSnapshot IndicatorSnapshot => _indicator;
    internal static Aircraft? LocalAircraft => _seat.Aircraft;
    internal static bool HasCustomThrottleDisplayRange(Aircraft aircraft) =>
        ReferenceEquals(_seat.Aircraft, aircraft) && _customDisplayRange.HasValue;
    internal static DetentRuntimeSnapshot DetentSnapshot => _runtime.Snapshot;
    internal static double? EffectiveSimulatedThrottle => _effectiveSimulatedThrottle;

    /// <summary>Updates custom detents from the local cockpit gauge's percentage range.</summary>
    internal static void SetCustomThrottleDisplayRange(Aircraft aircraft, double start, double end)
    {
        if (!ReferenceEquals(_seat.Aircraft, aircraft) ||
            double.IsNaN(start) || double.IsInfinity(start) ||
            double.IsNaN(end) || double.IsInfinity(end) || end <= start)
        {
            return;
        }

        start = SimulatedThrottleMapping.ClampPublic(start);
        end = SimulatedThrottleMapping.ClampPublic(end);
        if (end <= start || _customDisplayRange == (start, end))
        {
            return;
        }

        _customDisplayRange = (start, end);
        RebuildRuntime(ReadSettings());
        if (_settings.DebugLogging && _log is not null && _customDryDetentFractions.Length > 0)
        {
            _log.LogInfo(
                $"Custom detent HUD range for {_airframeId}: " +
                $"{start:0.####}..{end:0.####}");
        }
    }

    internal static void ClearCustomThrottleDisplayRange(Aircraft aircraft)
    {
        if (!ReferenceEquals(_seat.Aircraft, aircraft) || !_customDisplayRange.HasValue)
        {
            return;
        }

        _customDisplayRange = null;
        RebuildRuntime(ReadSettings());
    }

    /// <summary>Records which patches actually installed; a gate whose patch is missing never claims to be active.</summary>
    public static void SetPatchStatus(bool throttleObserverActive) =>
        _throttleObserverActive = throttleObserverActive;

    /// <summary>
    /// Resolve the local seat and refresh its capabilities before touching throttle.
    /// </summary>
    public static void ObserveThrottle(PilotPlayerState state, ThrottlePatchObservation patch)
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
            if (ReferenceEquals(player, null) || !IsLiveUnityObject(aircraft) || ReferenceEquals(inputs, null))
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
            if (!ReferenceEquals(_seat.State, state) ||
                !ReferenceEquals(_seat.Aircraft, aircraft) ||
                !ReferenceEquals(_seat.Inputs, inputs) ||
                collective != _seat.Collective)
            {
                Attach(state, aircraft!, inputs, collective);
            }

            var settings = ReadSettings();
            EnsureSettings(settings);
            if (RefreshLocalCapabilities(aircraft!, simulationTime))
            {
                RebuildRuntime(settings);
            }

            ObserveAttachedThrottle(player, bindings, patch, simulationTime);
        }
        catch (Exception exception)
        {
            ResetAll("throttle observation failed");
            LogFailureOnce("Throttle observation", exception);
        }
    }

    private static void ObserveAttachedThrottle(
        Player player, RuntimeCompatibility.ThrottleFields bindings, ThrottlePatchObservation patch, float simulationTime)
    {
        var frame = Time.frameCount;
        var settings = _settings;
        var prf = patch.Prf;
        var rawThrottle = player.GetAxisRaw("Throttle");
        var axisModifierHeld = player.GetButton("Axis Modifier");
        var inputs = _seat.Inputs!;
        var requestedThrottle = inputs.throttle;
        var throttleDevice = LatchThrottleDevice(player, prf is not null);
        if (throttleDevice != _throttleDevice && settings.DebugLogging)
        {
            _log?.LogInfo($"Throttle input device changed: {throttleDevice}");
        }
        _throttleDevice = throttleDevice;
        var relativeAxis = PlayerSettings.throttleUseRelative;
        var prfRelative = prf is not null && (relativeAxis ||
            (throttleDevice == ThrottleInputDevice.Digital && prf.DigitalIsRelative()) ||
            (throttleDevice == ThrottleInputDevice.SplitAnalog && prf.SplitAxisIsRelative()));
        _relativeThrottle = relativeAxis || prfRelative || throttleDevice == ThrottleInputDevice.Digital;

        var reverseDirection = _seat.Collective && PlayerSettings.invertCollective;
        var controlsEnabled = GameManager.flightControlsEnabled;
        var paused = Time.timeScale <= 0f;
        var command = prfRelative || patch.Source == ThrottleInputSource.LegacyPrf
            ? ThrottleCommands.FromRawAxis(prf?.RelativeInput(rawThrottle) ?? rawThrottle, reverseDirection, deadzone: 0f)
            : ThrottleCommands.FromRawAxis(rawThrottle, reverseDirection);
        ref var simulatedThrottle = ref bindings.SimulatedThrottle(_seat.State!);
        var accumulatorIsSigned = PlayerSettings.throttleUseNegative ||
            (relativeAxis && patch.Source is ThrottleInputSource.Prf or ThrottleInputSource.LegacyPrf);
        var range = accumulatorIsSigned ? SimulatedThrottleRange.NegativeOneToOne : SimulatedThrottleRange.ZeroToOne;
        var foreignActive = patch.Source == ThrottleInputSource.UnknownReplacement ||
            ThrottleOutputOwnership.IsForeignControlActive(
                patch.HasForeignPatches, requestedThrottle, simulatedThrottle, range, invertOutput: reverseDirection);
        var autoHover = bindings.AutoHover(_seat.Aircraft!);

        var customDetentsApply = CustomDetentsApply();
        var idleConfigured = settings.IdleEnabled && _boundaries.Idle.HasValue;
        var afterburnerConfigured = settings.AfterburnerEnabled && _boundaries.Afterburner.HasValue;
        var prfDetents = prfRelative ? prf!.ActiveDetents() : default;
        SetPrfDetents(new EndpointDetents(
            Idle: prfDetents.Idle && idleConfigured, Afterburner: prfDetents.Afterburner && afterburnerConfigured));
        if (foreignActive != _foreignThrottleActive && settings.DebugLogging)
        {
            _log?.LogInfo(foreignActive
                ? $"Detents bypassed: {ForeignThrottleOwner}"
                : "Detents resumed: relative throttle control returned");
        }
        _foreignThrottleActive = foreignActive;
        var idleApplies = idleConfigured && !_prfDetents.Idle;
        var afterburnerApplies = afterburnerConfigured && !_prfDetents.Afterburner;
        var allStopsYielded = _prfDetents != default && !idleApplies && !afterburnerApplies && !customDetentsApply;
        var detentsAllowed = _relativeThrottle && !autoHover && !foreignActive && !allStopsYielded &&
            (_boundaries != default || customDetentsApply);
        var sensitivityEnabled = settings.ThrottleSensitivity != 1f && RelativeThrottleSensitivity.ShouldApply(
            settings.Enabled, _relativeThrottle, detentsAllowed, controlsEnabled, paused, axisModifierHeld,
            patch.Source != ThrottleInputSource.Original, _effectiveSimulatedThrottle.HasValue);
        var effectiveSimulatedThrottle = RelativeThrottleSensitivity.Apply(
            _effectiveSimulatedThrottle.GetValueOrDefault(), simulatedThrottle, rawThrottle,
            Time.deltaTime, settings.ThrottleSensitivity, sensitivityEnabled);
        if (sensitivityEnabled)
        {
            requestedThrottle = (float)SimulatedThrottleMapping.ToPublic(effectiveSimulatedThrottle, range);
        }

        var observation = new DetentRuntimeInput(
            simulationTime, requestedThrottle, command,
            MasterEnabled: settings.Enabled && detentsAllowed,
            IdleEnabled: idleApplies,
            AfterburnerEnabled: afterburnerApplies,
            ControlsEnabled: controlsEnabled,
            Paused: paused,
            AxisModifierHeld: axisModifierHeld,
            RelativeThrottleMode: _relativeThrottle,
            SimulatedThrottle: effectiveSimulatedThrottle,
            ThrottleRange: range);
        AdvanceDetents(inputs, ref simulatedThrottle, observation,
            customDetentsApply: customDetentsApply, sensitivityApplied: sensitivityEnabled);
        _lastObservedFrame = frame;
    }

    private static void SetPrfDetents(EndpointDetents detents)
    {
        if (detents == _prfDetents)
        {
            return;
        }
        _prfDetents = detents;
        _log?.LogInfo(detents == default
            ? "Detents no longer yielding endpoints to PauelsRandomFixes"
            : $"Detents yielded to PauelsRandomFixes: idle={detents.Idle}, afterburner={detents.Afterburner}");
    }

    private static void AdvanceDetents(
        ControlInputs inputs, ref float simulatedThrottle, DetentRuntimeInput observation,
        bool customDetentsApply, bool sensitivityApplied)
    {
        var requestedThrottle = (float)observation.Throttle;
        var effectiveSimulatedThrottle = observation.SimulatedThrottle;
        var interiorHold = _interiorDetents.Update(observation, customDetentsApply);
        if (interiorHold.IsHeld)
        {
            requestedThrottle = (float)interiorHold.EffectiveThrottle;
            effectiveSimulatedThrottle = interiorHold.SimulatedThrottle;
            observation = observation with
            {
                Throttle = requestedThrottle,
                SimulatedThrottle = effectiveSimulatedThrottle,
                SuspendState = true,
            };
        }

        var snapshot = _runtime.Update(observation);
        var boundaryHold = snapshot.BoundaryHold;
        if (boundaryHold.IsHeld)
        {
            requestedThrottle = (float)boundaryHold.EffectiveThrottle;
            effectiveSimulatedThrottle = boundaryHold.SimulatedThrottle;
        }
        if (sensitivityApplied || interiorHold.IsHeld || boundaryHold.IsHeld)
        {
            inputs.throttle = requestedThrottle;
            simulatedThrottle = (float)effectiveSimulatedThrottle;
        }

        _effectiveSimulatedThrottle = effectiveSimulatedThrottle;
        _indicator = interiorHold.IsHeld
            ? DetentIndicatorPolicy.EvaluateInterior(
                interiorHold,
                _settings.CustomAirframe.DryDetentHoldMilliseconds,
                _settings.IndicatorEnabled)
            : DetentIndicatorPolicy.Evaluate(
                snapshot,
                requestedThrottle,
                _runtime.IdleDetent.Boundary,
                _runtime.AfterburnerDetent.Boundary,
                _settings.EndpointEpsilon,
                _settings.IdleHoldMilliseconds,
                _settings.AfterburnerHoldMilliseconds,
                _settings.IndicatorEnabled,
                boundaryHold.IsHeld,
                observation.IdleEnabled,
                observation.AfterburnerEnabled,
                _settings.IdleHoldReleases,
                _settings.AfterburnerHoldReleases);
    }

    /// <summary>Covers frames the throttle observer missed: if controls are interrupted, pending holds are cancelled instead of resuming mid-count.</summary>
    public static void ObserveControlFrame(PilotPlayerState state)
    {
        if (!ReferenceEquals(_seat.State, state) || _lastObservedFrame == Time.frameCount)
        {
            return;
        }

        var controlsInterrupted = !GameManager.flightControlsEnabled ||
                                  Time.timeScale <= 0f ||
                                  RuntimeCompatibility.Throttle is { } bindings && bindings.Strength(state) < 0.2f;
        if (controlsInterrupted)
        {
            _runtime.CancelPendingHolds();
            _interiorDetents.Reset();
            _indicator = DetentIndicatorSnapshot.Hidden;
        }
    }

    /// <summary>Ignores other pilots' states, so only the local player leaving the seat clears the runtime.</summary>
    public static void ResetIfLocalState(PilotPlayerState state)
    {
        if (ReferenceEquals(_seat.State, state))
        {
            ResetAll("leaving player pilot state");
        }
    }

    /// <summary>Returns every cached aircraft, capability, throttle, and indicator value to its unattached default; the reason is logged only under debug logging.</summary>
    public static void ResetAll(string reason)
    {
        var shouldLog = !ReferenceEquals(_seat.State, null) && _settings.DebugLogging;
        _runtime.ResetLifecycle();
        _interiorDetents.Reset();
        _seat = default;
        _activePreset = null;
        _customDryDetentFractions = Array.Empty<double>();
        _customDisplayRange = null;
        _airframeId = string.Empty;
        _airframeName = string.Empty;
        ResetAircraftCapabilities();
        _indicator = DetentIndicatorSnapshot.Hidden;
        _effectiveSimulatedThrottle = null;
        _lastObservedFrame = -1;
        _foreignThrottleActive = false;
        SetPrfDetents(default);
        _throttleDevice = ThrottleInputDevice.Unknown;
        _relativeThrottle = false;
        if (shouldLog)
        {
            _log?.LogInfo($"Detent state reset: {reason}");
        }
    }

    public static void ReportPatchFailure(string patchName, Exception exception) =>
        LogFailureOnce($"{patchName} patch", exception);

    private static EffectiveSettings ReadSettings()
    {
        if (_config is null)
        {
            throw new InvalidOperationException("Runtime controller is not initialized.");
        }

        return _config.ReadEffective(_airframeId);
    }

    private static void Attach(PilotPlayerState state, Aircraft aircraft, ControlInputs inputs, bool collective)
    {
        _seat = new LocalSeat(state, aircraft, inputs, collective);
        _customDisplayRange = null;
        if (RuntimeCompatibility.TryGetAirframeIdentity(aircraft, out _airframeId, out _airframeName))
        {
            _config?.RegisterDetectedAircraft(_airframeId, _airframeName);
        }
        _settings = ReadSettings();
        ResolveAirframePreset();
        ResetAircraftCapabilities();
        RefreshLocalCapabilities(aircraft, Time.time);
        RebuildRuntime(_settings);
        if (_settings.DebugLogging)
        {
            _log?.LogInfo(
                $"Detents attached to {_airframeName} ({_airframeId}): " +
                $"allowlisted={_activePreset is not null}, airbrake={_boundaries.Idle.HasValue}, afterburner={_boundaries.Afterburner.HasValue}, " +
                $"customDetents={_customDryDetentFractions.Length}, throttleDevice={_throttleDevice}, " +
                $"throttleUseNegative={PlayerSettings.throttleUseNegative}");
        }
    }

    private static void EnsureSettings(EffectiveSettings settings)
    {
        if (_settings.Equals(settings))
        {
            return;
        }

        var customAirframeChanged = _settings.CustomAirframe != settings.CustomAirframe;
        _settings = settings;
        if (customAirframeChanged)
        {
            ResolveAirframePreset();
            ResetAircraftCapabilities();
            _nextCapabilityDiscoveryTime = Time.time + CapabilityDiscoveryRetrySeconds;
            RebuildRuntime(settings);
            return;
        }

        _runtime.Reconfigure(
            settings.IdleHoldMilliseconds,
            settings.AfterburnerHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis,
            settings.IdleDoubleTapMilliseconds,
            settings.AfterburnerDoubleTapMilliseconds,
            settings.IdleHoldReleases,
            settings.AfterburnerHoldReleases);
        _interiorDetents.Reconfigure(settings.EndpointEpsilon, settings.ResetHysteresis);
    }

    private static void RebuildRuntime(EffectiveSettings settings)
    {
        _runtime = new DetentRuntime(
            settings.IdleHoldMilliseconds,
            settings.AfterburnerHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis,
            _boundaries.Idle ?? _activePreset?.IdleAirbrakeBoundary ?? 0f,
            _boundaries.Afterburner ?? _activePreset?.AfterburnerDetentBoundary ?? 1f,
            settings.IdleDoubleTapMilliseconds,
            settings.AfterburnerDoubleTapMilliseconds,
            settings.IdleHoldReleases,
            settings.AfterburnerHoldReleases);
        _interiorDetents = new InteriorDetentRuntime(
            _customDisplayRange.HasValue ? _customDryDetentFractions : Array.Empty<double>(),
            _customDisplayRange?.Start ?? 0,
            _customDisplayRange?.End ?? 1,
            settings.CustomAirframe.DryDetentHoldMilliseconds,
            settings.EndpointEpsilon,
            settings.ResetHysteresis);
        _lastObservedFrame = -1;
        _indicator = DetentIndicatorSnapshot.Hidden;
        _effectiveSimulatedThrottle = null;
    }

    private static void ResolveAirframePreset()
    {
        AirframePresetCatalog.TryGet(_airframeId, _settings.CustomAirframe, out _activePreset!);
        _customDryDetentFractions = _settings.CustomAirframe.Matches(_airframeId) &&
            _settings.CustomAirframe.TryGetDryDetentFractions(out var fractions) ? fractions : Array.Empty<double>();
    }

    private static bool CustomDetentsApply() =>
        AirframePresetCatalog.AllowsNonCollectiveDetents(_activePreset, _seat.Collective) &&
        _customDisplayRange.HasValue && _customDryDetentFractions.Length > 0;

    private static void ResetAircraftCapabilities()
    {
        _boundaries = default;
        _gaugeEndpoints = null;
        _capabilityDiscoveryAttempts = 0;
        _nextCapabilityDiscoveryTime = 0f;
    }

    private static bool RefreshLocalCapabilities(Aircraft aircraft, float time)
    {
        if (_capabilityDiscoveryAttempts >= MaxCapabilityDiscoveryAttempts || time < _nextCapabilityDiscoveryTime ||
            !AirframePresetCatalog.AllowsNonCollectiveDetents(_activePreset, _seat.Collective))
        {
            return false;
        }
        var preset = _activePreset;
        var needsGauge = preset is null && !_gaugeEndpoints.HasValue;
        var profile = _settings.CustomAirframe;
        if (needsGauge
            ? _airframeId.Length == 0 || (profile.Matches(_airframeId) && !profile.DetectEndpoints)
            : !(ExpectsAirbrake && !_boundaries.Idle.HasValue || ExpectsAfterburner && !_boundaries.Afterburner.HasValue))
        {
            return false;
        }

        var priorBoundaries = _boundaries;
        _capabilityDiscoveryAttempts++;
        _nextCapabilityDiscoveryTime = time + CapabilityDiscoveryRetrySeconds;
        if (needsGauge)
        {
            try
            {
                _gaugeEndpoints = ThrottleGaugeData.ReadEndpointHints(aircraft);
            }
            catch (Exception exception)
            {
                LogFailureOnce("Local throttle gauge discovery", exception);
            }
        }

        var gaugeAirbrake = _gaugeEndpoints?.Airbrake == true;
        var gaugeAfterburner = _gaugeEndpoints?.Afterburner;
        var ownedAirbrakes = 0;
        var ownedSplitSurfaces = 0;
        var ownedNozzles = 0;
        try
        {
            if ((preset?.AirbrakePath == AirbrakePath.Component || gaugeAirbrake) &&
                RuntimeCompatibility.AirbrakeSerializedAircraft is { } serializedOwner &&
                RuntimeCompatibility.AirbrakeAttachedAircraft is { } attachedOwner)
            {
                ownedAirbrakes = Resources.FindObjectsOfTypeAll<Airbrake>().Count(brake =>
                    ReferenceEquals(serializedOwner(brake), aircraft) || ReferenceEquals(attachedOwner(brake), aircraft));
            }
            if ((preset?.AirbrakePath == AirbrakePath.Split || gaugeAirbrake && ownedAirbrakes == 0) &&
                RuntimeCompatibility.ControlSurfaceAircraft is { } surfaceOwner &&
                RuntimeCompatibility.ControlSurfaceMaxSplit is { } maxSplit)
            {
                ownedSplitSurfaces = Resources.FindObjectsOfTypeAll<ControlSurface>().Count(surface =>
                    ReferenceEquals(surfaceOwner(surface), aircraft) && maxSplit(surface) > 0f);
            }
            _boundaries.Idle = AirframePresetCatalog.ResolveIdleBoundary(preset, gaugeAirbrake,
                ownedAirbrakes, ownedSplitSurfaces);
        }
        catch (Exception exception)
        {
            LogFailureOnce("Local airbrake discovery", exception);
        }

        if ((preset?.HasAfterburner == true || gaugeAfterburner.HasValue) &&
            RuntimeCompatibility.JetNozzleAircraft is { } nozzleOwner)
        {
            try
            {
                var samples = new List<IReadOnlyList<AfterburnerRangeSample>?>();
                foreach (var nozzle in Resources.FindObjectsOfTypeAll<JetNozzle>())
                {
                    if (nozzle != null && ReferenceEquals(nozzleOwner(nozzle), aircraft))
                    {
                        samples.Add(RuntimeCompatibility.ReadAfterburnerRanges(nozzle));
                    }
                }
                ownedNozzles = samples.Count;
                _boundaries.Afterburner = preset is null
                    ? AfterburnerCompatibility.InferDetentBoundary(gaugeAfterburner!.Value, samples)
                    : (AfterburnerCompatibility.TryAggregatePinnedRanges(preset, samples, out var start, out _)
                        ? AfterburnerCompatibility.ResolveDetentBoundary(preset, true, start)
                        : null);
            }
            catch (Exception exception)
            {
                LogFailureOnce("Local afterburner discovery", exception);
            }
        }

        if (_settings.DebugLogging && _log is not null)
        {
            _log.LogInfo(
                $"Capability scan {_capabilityDiscoveryAttempts}/{MaxCapabilityDiscoveryAttempts} for {_airframeId}: " +
                $"airbrakes={ownedAirbrakes}, splitSurfaces={ownedSplitSurfaces}, nozzles={ownedNozzles}, " +
                $"afterburnerAggregateConfirmed={_boundaries.Afterburner.HasValue}");
        }
        return priorBoundaries != _boundaries;
    }

    /// <summary>Keeps the last device on frames without Throttle input, so releasing a key does not drop a hold; a failure reads as Unknown, which stays vanilla.</summary>
    private static ThrottleInputDevice LatchThrottleDevice(Player player, bool usePrfPrecedence)
    {
        try
        {
            return ActiveThrottleDevice(player, usePrfPrecedence) ?? _throttleDevice;
        }
        catch (Exception exception)
        {
            LogFailureOnce("Throttle device detection", exception);
            return ThrottleInputDevice.Unknown;
        }
    }

    // Rewired returns a cached per-frame list, and indexing it avoids an enumerator allocation.
    private static ThrottleInputDevice? ActiveThrottleDevice(Player player, bool usePrfPrecedence)
    {
        var sources = player.GetCurrentInputSources("Throttle");
        if (sources is null || sources.Count == 0)
        {
            return null;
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

        return device;
    }

    private static bool IsLiveUnityObject(object? value) =>
        !ReferenceEquals(value, null) &&
        (value is not UnityEngine.Object unityObject || unityObject != null);

    private static void LogFailureOnce(string operation, Exception exception)
    {
        if (_log is null || !ReportedFailures.Add(operation))
        {
            return;
        }

        _log.LogWarning($"{operation} failed open: {exception.GetType().Name}: {exception.Message}");
    }
}
