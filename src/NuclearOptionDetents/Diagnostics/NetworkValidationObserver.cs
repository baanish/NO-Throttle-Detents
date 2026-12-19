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
    private NetFields? _fields;
    private bool _unavailable;
    private Session? _session;

    private sealed class Session(NetFields fields, float now)
    {
        public NetFields Fields { get; } = fields;
        public readonly Dictionary<int, ObservedAircraft> Aircraft = new(NetworkValidationSelection.MaximumObservedAircraft);
        public int RequestedOwner = -1;
        public string LastRoster = string.Empty;
        public float NextScan = now;
        public float NextSample = now;
    }

    public void Update()
    {
        try
        {
            if (!config.DebugLogging.Value || !config.NetworkValidation.Value)
            {
                Stop();
                return;
            }
            if (_unavailable)
            {
                return;
            }

            _fields ??= ResolveFields();
            var now = Time.unscaledTime;
            if (_session is null)
            {
                _session = new Session(_fields, now);
                log.LogInfo("NOD-NET|v=1|event=start|mode=observer");
            }

            var owner = config.NetworkValidationOwner.Value;
            if (now >= _session.NextScan || owner != _session.RequestedOwner)
            {
                RefreshAircraft(_session, owner);
                _session.NextScan = now + ScanIntervalSeconds;
            }
            if (now >= _session.NextSample)
            {
                SampleAircraft(_session);
                _session.NextSample = now + SampleIntervalSeconds;
            }
        }
        catch (Exception exception)
        {
            _unavailable = true;
            log.LogWarning(_fields is null
                ? $"Network validation unavailable: {exception.Message}"
                : $"Network validation stopped after an error: {exception.Message}");
            Stop();
        }
    }

    public void Reset()
    {
        Stop();
        _fields = null;
        _unavailable = false;
    }

    private void Stop()
    {
        if (_session is { } session && config.DebugLogging.Value)
        {
            foreach (var observed in session.Aircraft.Values)
            {
                LogAircraftEvent("detach", observed, "|reason=disabled");
            }
        }
        _session = null;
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

        var afterburners = RuntimeCompatibility.JetNozzleAfterburners!;
        var afterburnerType = afterburners.FieldType.GetElementType() ??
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
            afterburners,
            RuntimeCompatibility.RequireField(afterburnerType, "afterburnerAmount", typeof(float)));
    }

    private void RefreshAircraft(Session session, int requestedOwner)
    {
        if (session.RequestedOwner != requestedOwner)
        {
            foreach (var key in session.Aircraft.Where(entry => !entry.Value.Local).Select(entry => entry.Key).ToArray())
            {
                Detach(key, "selection-changed");
            }
            session.RequestedOwner = requestedOwner;
        }

        var localOwners = new SortedSet<int>();
        var remoteOwners = new SortedSet<int>();
        int? localOwner = null;
        Aircraft? remote = null;
        var runtimeLocal = runtime.LocalAircraft;
        foreach (var candidate in UnityEngine.Object.FindObjectsByType(typeof(Aircraft), FindObjectsSortMode.InstanceID))
        {
            if ((object)candidate is not Aircraft aircraft || !RuntimeCompatibility.IsAlive(aircraft) ||
                GetHumanOwner(session.Fields, aircraft) is not { } human)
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
        if (roster != session.LastRoster)
        {
            session.LastRoster = roster;
            log.LogInfo($"NOD-NET|v=1|event=owners|{roster}");
        }

        var localKey = localOwner is { } owner ? Observe(runtimeLocal, owner, local: true) : null;
        var remoteKey = localOwner.HasValue ? Observe(remote, requestedOwner, local: false) : null;
        foreach (var key in session.Aircraft.Keys.Where(key => key != localKey && key != remoteKey).ToArray())
        {
            Detach(key, "gone");
        }

        void Detach(int key, string reason)
        {
            LogAircraftEvent("detach", session.Aircraft[key], $"|reason={reason}");
            session.Aircraft.Remove(key);
        }

        int? Observe(Aircraft? aircraft, int owner, bool local)
        {
            if (aircraft is null)
            {
                return null;
            }

            var key = ((UnityEngine.Object)(object)aircraft).GetInstanceID();
            if (session.Aircraft.TryGetValue(key, out var previous))
            {
                if (ReferenceEquals(previous.Aircraft, aircraft) && previous.Owner == owner && previous.Local == local)
                {
                    return key;
                }
                Detach(key, "owner-changed");
            }

            try
            {
                AttachAircraft(session, key, aircraft, owner, local);
            }
            catch (Exception exception)
            {
                log.LogWarning($"Network validation skipped an aircraft: {exception.Message}");
            }
            return key;
        }

        static string FormatOwners(SortedSet<int> owners) => owners.Count == 0 ? "none" : string.Join(",", owners);
    }

    private void AttachAircraft(Session session, int key, Aircraft aircraft, int owner, bool local)
    {
        RuntimeCompatibility.TryGetAirframeIdentity(aircraft, out var id, out var name);
        var airbrakes = RuntimeCompatibility.FindOwnedAirbrakes(aircraft) ?? Array.Empty<Airbrake>();
        var splitSurfaces = RuntimeCompatibility.FindOwnedSplitSurfaces(aircraft) ?? Array.Empty<ControlSurface>();
        var nozzles = RuntimeCompatibility.FindOwnedNozzles(aircraft) ?? Array.Empty<JetNozzle>();
        var observed = new ObservedAircraft(aircraft, owner, local, Clean(id), airbrakes, splitSurfaces, nozzles);
        session.Aircraft[key] = observed;
        LogAircraftEvent("attach", observed, $"|name={Clean(name)}|airbrakes={airbrakes.Length}" +
            $"|splitSurfaces={splitSurfaces.Length}|nozzles={nozzles.Length}");
    }

    private static (int Owner, bool Local)? GetHumanOwner(NetFields fields, Aircraft aircraft)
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

    private void SampleAircraft(Session session)
    {
        foreach (var observed in session.Aircraft.Values.OrderByDescending(item => item.Local))
        {
            if (!RuntimeCompatibility.IsAlive(observed.Aircraft) ||
                GetHumanOwner(session.Fields, observed.Aircraft) != (observed.Owner, observed.Local))
            {
                continue;
            }

            try
            {
                LogSample(session.Fields, observed);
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

    private void LogSample(NetFields fields, ObservedAircraft observed)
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
        var afterburner = MaxAfterburnerAmount(fields, observed.Nozzles);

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

    private static float? MaxAfterburnerAmount(NetFields fields, JetNozzle[] nozzles)
    {
        float? maximum = null;
        foreach (var nozzle in nozzles)
        {
            if (fields.Afterburners.GetValue(nozzle) is not Array afterburners)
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
        FieldInfo Afterburners,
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
