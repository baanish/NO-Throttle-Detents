using System.Globalization;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Diagnostics;

/// <summary>Opt-in, read-only sampling of human aircraft for multiplayer validation logs.</summary>
internal sealed class NetworkValidationObserver(ModConfig config, RuntimeController runtime, ManualLogSource log)
{
    private const float ScanIntervalSeconds = 1f;
    private const float SampleIntervalSeconds = 1f / NetworkValidationSelection.SamplesPerSecond;
    private Session? _session;
    private bool _unavailable;

    public void Update()
    {
        try
        {
            if (!config.DebugLogging.Value || !config.NetworkValidation.Value)
            {
                _session?.Stop(config.DebugLogging.Value);
                return;
            }
            if (_unavailable)
                return;

            _session ??= new Session(ResolveFields(), runtime, log);
            _session.Update(Time.unscaledTime, config.NetworkValidationOwner.Value);
        }
        catch (Exception exception)
        {
            _unavailable = true;
            log.LogWarning(_session is null
                ? $"Network validation unavailable: {exception.Message}"
                : $"Network validation stopped after an error: {exception.Message}");
            _session?.Stop(config.DebugLogging.Value);
        }
    }

    public void Reset()
    {
        _session?.Stop(config.DebugLogging.Value);
        _session = null;
        _unavailable = false;
    }

    private static NetFields ResolveFields()
    {
        if (!RuntimeCompatibility.PartFieldsResolved)
        {
            throw new InvalidOperationException("Aircraft part capability fields are unavailable.");
        }

        var aircraftPlayerGetter = AccessTools.PropertyGetter(typeof(Aircraft), "Player") ??
                                   throw new MissingMemberException(typeof(Aircraft).FullName, "Player");
        var playerType = aircraftPlayerGetter.ReturnType;
        PropertyInfo RequirePlayerProperty(string name) => AccessTools.Property(playerType, name) ??
            throw new MissingMemberException(playerType.FullName, name);

        var afterburnerType = RuntimeCompatibility.JetNozzleAfterburners!.FieldType.GetElementType() ??
                              throw new InvalidOperationException("JetNozzle.afterburners is not an array.");

        return new NetFields(
            aircraftPlayerGetter,
            RequirePlayerProperty("PlayerIndex"),
            RequirePlayerProperty("Aircraft"),
            RequirePlayerProperty("IsLocalPlayer"),
            RuntimeCompatibility.RequireField(typeof(Aircraft), "controlInputs", typeof(ControlInputs)),
            RuntimeCompatibility.RequireField(typeof(Airbrake), "active", typeof(bool)),
            RuntimeCompatibility.RequireField(typeof(Airbrake), "openAmount", typeof(float)),
            RuntimeCompatibility.RequireField(typeof(ControlSurface), "splitAmount", typeof(float)),
            RuntimeCompatibility.RequireField(afterburnerType, "afterburnerAmount", typeof(float)));
    }

    private sealed class Session(NetFields fields, RuntimeController runtime, ManualLogSource log)
    {
        private readonly Dictionary<int, ObservedAircraft> _aircraft = new(NetworkValidationSelection.MaximumObservedAircraft);
        private int _requestedRemoteOwner = -1;
        private string _lastRoster = string.Empty;
        private float _nextScanTime;
        private float _nextSampleTime;
        private bool _active;

        public void Update(float now, int requestedOwner)
        {
            if (!_active)
            {
                _active = true;
                _nextScanTime = _nextSampleTime = now;
                log.LogInfo("NOD-NET|v=1|event=start|mode=observer");
            }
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

        public void Stop(bool debug)
        {
            if (!_active)
                return;

            if (debug)
            {
                foreach (var observed in _aircraft.Values)
                    LogAircraftEvent("detach", observed, "|reason=disabled");
            }
            _aircraft.Clear();
            _lastRoster = string.Empty;
            _active = false;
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
            var runtimeLocal = runtime.LocalAircraft;
            foreach (var candidate in UnityEngine.Object.FindObjectsOfType(typeof(Aircraft)))
            {
                if ((object)candidate is not Aircraft aircraft || !RuntimeCompatibility.IsAlive(aircraft) ||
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
                log.LogInfo($"NOD-NET|v=1|event=owners|{roster}");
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
                    log.LogWarning($"Network validation skipped an aircraft: {exception.Message}");
                }
                return key;
            }

            static string FormatOwners(SortedSet<int> owners) => owners.Count == 0 ? "none" : string.Join(",", owners);
        }

        private void AttachAircraft(int key, Aircraft aircraft, int owner, bool local)
        {
            RuntimeCompatibility.TryGetAirframeIdentity(aircraft, out var id, out var name);
            var airbrakes = RuntimeCompatibility.FindOwnedAirbrakes(aircraft) ?? Array.Empty<Airbrake>();
            var splitSurfaces = RuntimeCompatibility.FindOwnedSplitSurfaces(aircraft) ?? Array.Empty<ControlSurface>();
            var nozzles = RuntimeCompatibility.FindOwnedNozzles(aircraft) ?? Array.Empty<JetNozzle>();
            var observed = new ObservedAircraft(aircraft, owner, local, Clean(id), airbrakes, splitSurfaces, nozzles);
            _aircraft[key] = observed;
            LogAircraftEvent("attach", observed, $"|name={Clean(name)}|airbrakes={airbrakes.Length}" +
                $"|splitSurfaces={splitSurfaces.Length}|nozzles={nozzles.Length}");
        }

        private (int Owner, bool Local)? GetHumanOwner(Aircraft aircraft)
        {
            try
            {
                var player = fields.AircraftPlayerGetter.Invoke(aircraft, null);
                return player is not null && ReferenceEquals(fields.PlayerAircraft.GetValue(player), aircraft)
                    ? ((int)fields.PlayerIndex.GetValue(player), (bool)fields.PlayerIsLocal.GetValue(player))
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
                if (!RuntimeCompatibility.IsAlive(observed.Aircraft) ||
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
                    log.LogWarning($"Network validation sample failed: {exception.Message}");
                }
            }
        }

        private void LogAircraftEvent(string kind, ObservedAircraft observed, string details) =>
            log.LogInfo($"NOD-NET|v=1|event={kind}|scope={(observed.Local ? "local" : "remote")}|owner={observed.Owner}" +
                $"|aircraft={observed.LogId}{details}");

        private void LogSample(ObservedAircraft observed)
        {
            var inputs = (ControlInputs?)fields.AircraftInputs.GetValue(observed.Aircraft);
            var throttle = inputs?.throttle;
            bool? autoHover = null;
            try { autoHover = RuntimeCompatibility.Throttle?.AutoHover(observed.Aircraft); } catch { }
            var airbrakeActive = observed.Airbrakes.Length == 0
                ? (bool?)null
                : observed.Airbrakes.Any(airbrake => (bool)fields.AirbrakeActive.GetValue(airbrake));
            var airbrakeOpen = observed.Airbrakes.Length == 0
                ? (float?)null
                : observed.Airbrakes.Max(airbrake => (float)fields.AirbrakeOpenAmount.GetValue(airbrake));
            var split = observed.SplitSurfaces.Length == 0
                ? (float?)null
                : observed.SplitSurfaces.Max(surface => Math.Abs((float)fields.ControlSurfaceSplitAmount.GetValue(surface)));
            var afterburner = MaxAfterburnerAmount(observed.Nozzles);

            var localRuntime = observed.Local && ReferenceEquals(runtime.LocalAircraft, observed.Aircraft);
            var snapshot = runtime.DetentSnapshot;
            var simulated = localRuntime ? runtime.EffectiveSimulatedThrottle : null;

            LogAircraftEvent("sample", observed,
                $"|t={Number(Time.unscaledTime)}|frame={Time.frameCount}" +
                $"|throttle={Number(throttle)}|sim={Number(simulated)}|autoh={Flag(autoHover)}" +
                $"|airbrakeActive={Flag(airbrakeActive)}|airbrakeOpen={Number(airbrakeOpen)}" +
                $"|split={Number(split)}|ab={Number(afterburner)}" +
                $"|idleState={(localRuntime ? snapshot.IdleState.ToString() : "na")}" +
                $"|abState={(localRuntime ? snapshot.AfterburnerState.ToString() : "na")}" +
                $"|idleHeld={(localRuntime ? Flag(snapshot.IdleHeld) : "na")}" +
                $"|abHeld={(localRuntime ? Flag(snapshot.AfterburnerHeld) : "na")}");
        }

        private float? MaxAfterburnerAmount(JetNozzle[] nozzles)
        {
            float? maximum = null;
            foreach (var nozzle in nozzles)
            {
                if (RuntimeCompatibility.JetNozzleAfterburners!.GetValue(nozzle) is not Array afterburners)
                {
                    continue;
                }
                foreach (var afterburner in afterburners)
                {
                    if (afterburner is not null)
                    {
                        maximum = Math.Max(maximum ?? 0f, (float)fields.AfterburnerAmount.GetValue(afterburner));
                    }
                }
            }
            return maximum;
        }
    }

    private static string Flag(bool? value) => value.HasValue ? (value.Value ? "1" : "0") : "na";
    private static string Number(double? value) =>
        value.HasValue ? value.Value.ToString("0.000000", CultureInfo.InvariantCulture) : "na";
    private static string Clean(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? "unknown"
            : value.Replace('|', '_').Replace('=', '_').Replace('\r', ' ').Replace('\n', ' ');

    private sealed record NetFields(
        MethodInfo AircraftPlayerGetter,
        PropertyInfo PlayerIndex,
        PropertyInfo PlayerAircraft,
        PropertyInfo PlayerIsLocal,
        FieldInfo AircraftInputs,
        FieldInfo AirbrakeActive,
        FieldInfo AirbrakeOpenAmount,
        FieldInfo ControlSurfaceSplitAmount,
        FieldInfo AfterburnerAmount);

    private sealed record ObservedAircraft(
        Aircraft Aircraft,
        int Owner,
        bool Local,
        string LogId,
        Airbrake[] Airbrakes,
        ControlSurface[] SplitSurfaces,
        JetNozzle[] Nozzles);
}
