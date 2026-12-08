using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Diagnostics;

/// <summary>Opt-in, read-only sampling of human aircraft for multiplayer validation logs.</summary>
internal sealed class NetworkValidationObserver
{
    private const float ScanIntervalSeconds = 1f;
    private const float SampleIntervalSeconds = 1f / NetworkValidationSelection.SamplesPerSecond;
    private readonly ModConfig _config;
    private readonly ManualLogSource _log;
    private readonly Dictionary<int, ObservedAircraft> _aircraft = new(NetworkValidationSelection.MaximumObservedAircraft);
    private SessionState _state;
    private int _requestedRemoteOwner;
    private string _lastRoster = string.Empty;
    private float _nextScanTime;
    private float _nextSampleTime;

    private MethodInfo? _aircraftPlayerGetter;
    private PropertyInfo? _playerIndex;
    private PropertyInfo? _playerAircraft;
    private PropertyInfo? _playerIsLocal;
    private FieldInfo? _aircraftInputs;
    private FieldInfo? _airbrakeAircraft;
    private FieldInfo? _airbrakeAttachedAircraft;
    private FieldInfo? _airbrakeActive;
    private FieldInfo? _airbrakeOpenAmount;
    private FieldInfo? _controlSurfaceAircraft;
    private FieldInfo? _controlSurfaceMaxSplit;
    private FieldInfo? _controlSurfaceSplitAmount;
    private FieldInfo? _jetNozzleAircraft;
    private FieldInfo? _jetNozzleAfterburners;
    private FieldInfo? _afterburnerAmount;

    public NetworkValidationObserver(ModConfig config, ManualLogSource log)
    {
        _config = config;
        _log = log;
    }

    public void Update()
    {
        try
        {
            UpdateCore();
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Network validation stopped after an error: {exception.Message}");
            Stop(SessionState.Unavailable);
        }
    }

    private void UpdateCore()
    {
        if (!_config.DebugLogging.Value || !_config.NetworkValidation.Value)
        {
            Stop();
            return;
        }

        if (_state == SessionState.Unavailable)
        {
            return;
        }
        if (_state == SessionState.Unresolved)
        {
            try
            {
                ResolveFields();
                _state = SessionState.Ready;
            }
            catch (Exception exception)
            {
                _state = SessionState.Unavailable;
                _log.LogWarning($"Network validation unavailable: {exception.Message}");
                return;
            }
        }

        var now = Time.unscaledTime;
        if (_state != SessionState.Active)
        {
            _state = SessionState.Active;
            _nextScanTime = now;
            _nextSampleTime = now;
            _log.LogInfo("NOD-NET|v=1|event=start|mode=observer");
        }
        var requestedOwner = _config.NetworkValidationOwner.Value;
        if (now >= _nextScanTime || _requestedRemoteOwner != requestedOwner)
        {
            RefreshAircraft(requestedOwner);
            _nextScanTime = now + ScanIntervalSeconds;
        }
        if (now >= _nextSampleTime)
        {
            SampleAircraft();
            _nextSampleTime = now + SampleIntervalSeconds;
        }
    }

    public void Reset() => Stop(SessionState.Unresolved);

    private void Stop(SessionState? nextState = null)
    {
        if (_state == SessionState.Active)
        {
            if (_config.DebugLogging.Value)
            {
                foreach (var observed in _aircraft.Values)
                {
                    LogAircraftEvent("detach", observed, "|reason=disabled");
                }
            }

            _aircraft.Clear();
            _lastRoster = string.Empty;
            _state = SessionState.Ready;
        }
        _state = nextState ?? _state;
    }

    private void ResolveFields()
    {
        _aircraftPlayerGetter = AccessTools.PropertyGetter(typeof(Aircraft), "Player") ??
                                throw new MissingMemberException(typeof(Aircraft).FullName, "Player");
        var playerType = _aircraftPlayerGetter.ReturnType;
        _playerIndex = RequirePlayerProperty("PlayerIndex");
        _playerAircraft = RequirePlayerProperty("Aircraft");
        _playerIsLocal = RequirePlayerProperty("IsLocalPlayer");
        _aircraftInputs = RequireField(typeof(Aircraft), "controlInputs", typeof(ControlInputs));
        _airbrakeAircraft = RequireField(typeof(Airbrake), "aircraft", typeof(Aircraft));
        _airbrakeAttachedAircraft = RequireField(typeof(Airbrake), "attachedAircraft", typeof(Aircraft));
        _airbrakeActive = RequireField(typeof(Airbrake), "active", typeof(bool));
        _airbrakeOpenAmount = RequireField(typeof(Airbrake), "openAmount", typeof(float));
        _controlSurfaceAircraft = RequireField(typeof(ControlSurface), "aircraft", typeof(Aircraft));
        _controlSurfaceMaxSplit = RequireField(typeof(ControlSurface), "maxSplit", typeof(float));
        _controlSurfaceSplitAmount = RequireField(typeof(ControlSurface), "splitAmount", typeof(float));
        _jetNozzleAircraft = RequireField(typeof(JetNozzle), "aircraft", typeof(Aircraft));
        _jetNozzleAfterburners = AccessTools.DeclaredField(typeof(JetNozzle), "afterburners") ??
                                   throw new MissingFieldException(typeof(JetNozzle).FullName, "afterburners");
        var afterburnerType = _jetNozzleAfterburners.FieldType.GetElementType() ??
                              throw new InvalidOperationException("JetNozzle.afterburners is not an array.");
        _afterburnerAmount = RequireField(afterburnerType, "afterburnerAmount", typeof(float));

        PropertyInfo RequirePlayerProperty(string name) => AccessTools.Property(playerType, name) ??
            throw new MissingMemberException(playerType.FullName, name);
    }

    private void RefreshAircraft(int requestedOwner)
    {
        if (_requestedRemoteOwner != requestedOwner)
        {
            foreach (var key in _aircraft.Where(entry => !entry.Value.Local).Select(entry => entry.Key).ToArray())
            {
                Detach(key, "selection-changed");
            }
            _requestedRemoteOwner = requestedOwner;
        }

        var localOwners = new SortedSet<int>();
        var remoteOwners = new SortedSet<int>();
        int? localOwner = null;
        Aircraft? remote = null;
        var runtimeLocal = RuntimeController.LocalAircraft;
        foreach (var candidate in UnityEngine.Object.FindObjectsOfType(typeof(Aircraft)))
        {
            if ((object)candidate is not Aircraft aircraft || !IsLive(aircraft) ||
                GetHumanOwner(aircraft) is not { } human)
            {
                continue;
            }

            (human.Local ? localOwners : remoteOwners).Add(human.Owner);
            if (!NetworkValidationSelection.ShouldObserve(human.Local, human.Owner, requestedOwner))
            {
                continue;
            }
            if (!human.Local)
            {
                remote ??= aircraft;
            }
            else if (ReferenceEquals(aircraft, runtimeLocal))
            {
                localOwner ??= human.Owner;
            }
        }

        var roster = $"local={FormatOwners(localOwners)}|remote={FormatOwners(remoteOwners)}|selectedRemote={requestedOwner}";
        if (roster != _lastRoster)
        {
            _lastRoster = roster;
            _log.LogInfo($"NOD-NET|v=1|event=owners|{roster}");
        }

        var localKey = localOwner is { } owner ? Observe(runtimeLocal, owner, local: true) : null;
        var remoteKey = localOwner.HasValue ? Observe(remote, requestedOwner, local: false) : null;
        foreach (var key in _aircraft.Keys.Where(key => key != localKey && key != remoteKey).ToArray())
        {
            Detach(key, "gone");
        }

        void Detach(int key, string reason)
        {
            LogAircraftEvent("detach", _aircraft[key], $"|reason={reason}");
            _aircraft.Remove(key);
        }

        int? Observe(Aircraft? aircraft, int owner, bool local)
        {
            if (aircraft is null)
            {
                return null;
            }

            var key = ((UnityEngine.Object)(object)aircraft).GetInstanceID();
            if (_aircraft.TryGetValue(key, out var previous))
            {
                if (ReferenceEquals(previous.Aircraft, aircraft) && previous.Owner == owner && previous.Local == local)
                {
                    return key;
                }
                Detach(key, "owner-changed");
            }

            try
            {
                AttachAircraft(key, aircraft, owner, local);
            }
            catch (Exception exception)
            {
                _log.LogWarning($"Network validation skipped an aircraft: {exception.Message}");
            }
            return key;
        }

        static string FormatOwners(SortedSet<int> owners) => owners.Count == 0 ? "none" : string.Join(",", owners);
    }

    private void AttachAircraft(int key, Aircraft aircraft, int owner, bool local)
    {
        RuntimeCompatibility.TryGetAirframeIdentity(aircraft, out var id, out var name);
        var airbrakes = FindLiveParts<Airbrake>(airbrake =>
            ReferenceEquals(_airbrakeAircraft!.GetValue(airbrake), aircraft) ||
            ReferenceEquals(_airbrakeAttachedAircraft!.GetValue(airbrake), aircraft));
        var splitSurfaces = FindLiveParts<ControlSurface>(surface =>
            ReferenceEquals(_controlSurfaceAircraft!.GetValue(surface), aircraft) &&
            (float)_controlSurfaceMaxSplit!.GetValue(surface) > 0f);
        var nozzles = FindLiveParts<JetNozzle>(nozzle =>
            ReferenceEquals(_jetNozzleAircraft!.GetValue(nozzle), aircraft));
        var observed = new ObservedAircraft(aircraft, owner, local, Clean(id), airbrakes, splitSurfaces, nozzles);
        _aircraft[key] = observed;
        LogAircraftEvent("attach", observed, $"|name={Clean(name)}|airbrakes={airbrakes.Length}" +
            $"|splitSurfaces={splitSurfaces.Length}|nozzles={nozzles.Length}");

        static T[] FindLiveParts<T>(Func<T, bool> owns) where T : UnityEngine.Object =>
            Resources.FindObjectsOfTypeAll<T>().Where(part => part != null && owns(part)).ToArray();
    }

    private (int Owner, bool Local)? GetHumanOwner(Aircraft aircraft)
    {
        try
        {
            var player = _aircraftPlayerGetter!.Invoke(aircraft, null);
            return player is not null && ReferenceEquals(_playerAircraft!.GetValue(player), aircraft)
                ? ((int)_playerIndex!.GetValue(player), (bool)_playerIsLocal!.GetValue(player))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private void SampleAircraft()
    {
        foreach (var observed in _aircraft.Values.OrderBy(observed => !observed.Local))
        {
            if (!IsLive(observed.Aircraft) ||
                GetHumanOwner(observed.Aircraft) != (observed.Owner, observed.Local))
            {
                continue;
            }

            try
            {
                LogSample(observed);
            }
            catch (Exception exception)
            {
                _log.LogWarning($"Network validation sample failed: {exception.Message}");
            }
        }
    }

    private void LogAircraftEvent(string kind, ObservedAircraft observed, string details) =>
        _log.LogInfo($"NOD-NET|v=1|event={kind}|scope={(observed.Local ? "local" : "remote")}|owner={observed.Owner}" +
            $"|aircraft={observed.LogId}{details}");

    private void LogSample(ObservedAircraft observed)
    {
        var inputs = (ControlInputs?)_aircraftInputs!.GetValue(observed.Aircraft);
        var throttle = inputs?.throttle;
        var autoHover = TryAutoHover(observed.Aircraft);
        var airbrakeActive = observed.Airbrakes.Length == 0
            ? (bool?)null
            : observed.Airbrakes.Any(airbrake => (bool)_airbrakeActive!.GetValue(airbrake));
        var airbrakeOpen = observed.Airbrakes.Length == 0
            ? (float?)null
            : observed.Airbrakes.Max(airbrake => (float)_airbrakeOpenAmount!.GetValue(airbrake));
        var split = observed.SplitSurfaces.Length == 0
            ? (float?)null
            : observed.SplitSurfaces.Max(surface => Math.Abs((float)_controlSurfaceSplitAmount!.GetValue(surface)));
        var afterburner = MaxAfterburnerAmount(observed.Nozzles);

        var localRuntime = observed.Local && ReferenceEquals(RuntimeController.LocalAircraft, observed.Aircraft);
        var snapshot = RuntimeController.DetentSnapshot;
        var indicator = RuntimeController.IndicatorSnapshot;
        var simulated = localRuntime && RuntimeController.EffectiveSimulatedThrottle is double effectiveThrottle
            ? effectiveThrottle
            : (double?)null;

        LogAircraftEvent("sample", observed,
            $"|t={Number(Time.unscaledTime)}|frame={Time.frameCount}" +
            $"|throttle={Number(throttle)}|sim={Number(simulated)}|autoh={Flag(autoHover)}" +
            $"|airbrakeActive={Flag(airbrakeActive)}|airbrakeOpen={Number(airbrakeOpen)}" +
            $"|split={Number(split)}|ab={Number(afterburner)}" +
            $"|idleState={(localRuntime ? snapshot.IdleState.ToString() : "na")}" +
            $"|abState={(localRuntime ? snapshot.AfterburnerState.ToString() : "na")}" +
            $"|idleHeld={(localRuntime ? Flag(indicator.Idle.Visible) : "na")}" +
            $"|abHeld={(localRuntime ? Flag(indicator.Afterburner.Visible) : "na")}");
    }

    private float? MaxAfterburnerAmount(JetNozzle[] nozzles)
    {
        float? maximum = null;
        foreach (var nozzle in nozzles)
        {
            var afterburners = _jetNozzleAfterburners!.GetValue(nozzle) as Array ?? Array.Empty<object>();
            foreach (var afterburner in afterburners)
            {
                if (afterburner is not null)
                {
                    maximum = Math.Max(maximum ?? 0f, (float)_afterburnerAmount!.GetValue(afterburner));
                }
            }
        }
        return maximum;
    }

    private bool? TryAutoHover(Aircraft aircraft)
    {
        try
        {
            return RuntimeCompatibility.Throttle?.AutoHover(aircraft);
        }
        catch
        {
            return null;
        }
    }

    private static FieldInfo RequireField(Type type, string name, Type expectedType)
    {
        var field = AccessTools.Field(type, name) ?? throw new MissingFieldException(type.FullName, name);
        if (field.FieldType != expectedType)
        {
            throw new InvalidOperationException($"{type.FullName}.{name} is not {expectedType.FullName}.");
        }
        return field;
    }

    private static bool IsLive(object value) => value is not UnityEngine.Object unityObject || unityObject != null;

    private static string Flag(bool? value) => value.HasValue ? (value.Value ? "1" : "0") : "na";
    private static string Number(double? value) =>
        value.HasValue ? value.Value.ToString("0.000000", CultureInfo.InvariantCulture) : "na";
    private static string Clean(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? "unknown"
            : value.Replace('|', '_').Replace('=', '_').Replace('\r', ' ').Replace('\n', ' ');

    private enum SessionState
    {
        Unresolved,
        Ready,
        Active,
        Unavailable
    }

    private sealed record ObservedAircraft(
        Aircraft Aircraft,
        int Owner,
        bool Local,
        string LogId,
        Airbrake[] Airbrakes,
        ControlSurface[] SplitSurfaces,
        JetNozzle[] Nozzles);
}
