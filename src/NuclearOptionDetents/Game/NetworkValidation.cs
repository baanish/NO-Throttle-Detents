using System.Globalization;
using BepInEx.Logging;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using UnityEngine;

namespace NuclearOptionDetents.Game;

/// <summary>
/// Opt-in diagnostic for multiplayer: logs the local aircraft and one selected remote aircraft ten times a second.
/// It only reads. tools/Test-NetworkValidation.ps1 parses the NOD-NET lines, so their format is fixed.
/// </summary>
internal sealed class NetworkValidation(ModConfig config, DetentController controller, ManualLogSource log)
{
    private const float SecondsBetweenSearches = 1f;
    private const float SecondsBetweenSamples = 0.1f;

    private bool _running;
    private bool _failed;
    private int _selectedOwner;
    private string _loggedOwners = string.Empty;
    private float _nextSearch;
    private float _nextSample;
    private Observed? _local;
    private Observed? _remote;

    public void Update()
    {
        if (!config.DebugLogging.Value || !config.NetworkValidation.Value)
        {
            Stop();
            return;
        }

        if (_failed)
        {
            return;
        }

        try
        {
            Observe(Time.unscaledTime);
        }
        catch (Exception exception)
        {
            log.LogWarning($"Network validation stopped after an error: {exception.Message}");
            Stop();
            _failed = true;
        }
    }

    /// <summary>Starts over, also after an error.</summary>
    public void Reset()
    {
        Stop();
        _failed = false;
    }

    private void Stop()
    {
        if (_running && config.DebugLogging.Value)
        {
            LogDetach(_local, "disabled");
            LogDetach(_remote, "disabled");
        }

        _running = false;
        _local = _remote = null;
        _loggedOwners = string.Empty;
    }

    private void Observe(float now)
    {
        if (!_running)
        {
            _running = true;
            _nextSearch = _nextSample = now;
            log.LogInfo("NOD-NET|v=1|event=start|mode=observer");
        }

        if (now >= _nextSearch || _selectedOwner != config.NetworkValidationOwner.Value)
        {
            FindAircraft(config.NetworkValidationOwner.Value);
            _nextSearch = now + SecondsBetweenSearches;
        }

        if (now >= _nextSample)
        {
            LogSample(_local);
            LogSample(_remote);
            _nextSample = now + SecondsBetweenSamples;
        }
    }

    private void FindAircraft(int selectedOwner)
    {
        if (_selectedOwner != selectedOwner)
        {
            LogDetach(_remote, "selection-changed");
            _remote = null;
            _selectedOwner = selectedOwner;
        }

        var localOwners = new SortedSet<int>();
        var remoteOwners = new SortedSet<int>();
        (Aircraft, int)? local = null;
        (Aircraft, int)? remote = null;
        foreach (var aircraft in UnityEngine.Object.FindObjectsByType<Aircraft>(FindObjectsSortMode.InstanceID))
        {
            if (FindPilot(aircraft) is not var (owner, isLocal))
            {
                continue;
            }

            (isLocal ? localOwners : remoteOwners).Add(owner);
            if (isLocal && aircraft == controller.LocalAircraft)
            {
                local ??= (aircraft, owner);
            }
            else if (!isLocal && owner == selectedOwner)
            {
                remote ??= (aircraft, owner);
            }
        }

        var owners = $"local={List(localOwners)}|remote={List(remoteOwners)}|selectedRemote={selectedOwner}";
        if (owners != _loggedOwners)
        {
            _loggedOwners = owners;
            log.LogInfo($"NOD-NET|v=1|event=owners|{owners}");
        }

        Follow(ref _local, local, isLocal: true);
        Follow(ref _remote, local.HasValue ? remote : null, isLocal: false);

        static string List(SortedSet<int> owners) => owners.Count == 0 ? "none" : string.Join(",", owners);
    }

    /// <summary>The session index of the player who flies the aircraft, or null for an AI.</summary>
    private static (int Owner, bool IsLocal)? FindPilot(Aircraft aircraft) =>
        aircraft.Player is var player && player != null && player.Aircraft == aircraft
            ? (player.PlayerIndex, player.IsLocalPlayer)
            : null;

    private void Follow(ref Observed? slot, (Aircraft Aircraft, int Owner)? found, bool isLocal)
    {
        var previous = slot;
        if (previous is not null && found is var (same, sameOwner) && previous.Aircraft == same)
        {
            if (previous.Owner == sameOwner)
            {
                return;
            }

            LogDetach(previous, "owner-changed");
            previous = null;
        }

        slot = found is var (aircraft, owner) ? new Observed(aircraft, owner, isLocal) : null;
        if (slot is not null)
        {
            LogEvent("attach", slot, $"|name={Clean(slot.Aircraft.definition.unitName)}|airbrakes={slot.Airbrakes.Length}" +
                $"|splitSurfaces={slot.SplitSurfaces.Length}|nozzles={slot.Nozzles.Length}");
        }

        LogDetach(previous, "gone");
    }

    private void LogDetach(Observed? observed, string reason)
    {
        if (observed is not null)
        {
            LogEvent("detach", observed, $"|reason={reason}");
        }
    }

    private void LogSample(Observed? observed)
    {
        if (observed is null || observed.Aircraft == null || FindPilot(observed.Aircraft) != (observed.Owner, observed.IsLocal))
        {
            return;
        }

        var aircraft = observed.Aircraft;
        bool? airbrakeActive = observed.Airbrakes.Length > 0 ? observed.Airbrakes.Any(airbrake => airbrake.active) : null;
        var airbrakeOpen = observed.Airbrakes.Max(airbrake => (float?)airbrake.openAmount);
        var split = observed.SplitSurfaces.Max(surface => (float?)Math.Abs(surface.splitAmount));
        var afterburner = observed.Nozzles.SelectMany(nozzle => nozzle.afterburners ?? [])
            .Max(stage => stage is null ? null : (float?)Math.Max(0f, stage.afterburnerAmount));

        var detents = observed.IsLocal && aircraft == controller.LocalAircraft ? controller.Detents : null;
        LogEvent("sample", observed,
            $"|t={Number(Time.unscaledTime)}|frame={Time.frameCount}" +
            $"|throttle={Number(aircraft.controlInputs.throttle)}|sim={Number(detents?.Accumulator)}" +
            $"|autoh={Flag(aircraft.controlsFilter?.IsAutoHoverEnabled())}" +
            $"|airbrakeActive={Flag(airbrakeActive)}|airbrakeOpen={Number(airbrakeOpen)}" +
            $"|split={Number(split)}|ab={Number(afterburner)}" +
            $"|idleState={State(detents?.Idle)}|abState={State(detents?.Afterburner)}" +
            $"|idleHeld={Held(EndpointDetent.IdleLabel)}|abHeld={Held(EndpointDetent.AfterburnerLabel)}");

        string Held(string label) => detents is null ? "na" : Flag(detents.Held?.Label == label);
    }

    private void LogEvent(string kind, Observed observed, string details) =>
        log.LogInfo($"NOD-NET|v=1|event={kind}|scope={(observed.IsLocal ? "local" : "remote")}|owner={observed.Owner}" +
            $"|aircraft={Clean(observed.Aircraft.definition.jsonKey)}{details}");

    /// <summary>The log calls a detent that lets the throttle through Unlocked, whatever the reason.</summary>
    private static string State(EndpointDetent? detent) => detent?.State switch
    {
        null => "na",
        DetentState.Off => nameof(DetentState.Unlocked),
        var state => state.ToString(),
    };

    private static string Flag(bool? value) => value is { } flag ? flag ? "1" : "0" : "na";

    private static string Number(double? value) => value?.ToString("0.000000", CultureInfo.InvariantCulture) ?? "na";

    private static string Clean(string? value) => string.IsNullOrWhiteSpace(value)
        ? "unknown"
        : value.Replace('|', '_').Replace('=', '_').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>One followed aircraft. Its parts are searched for once, when it is first seen.</summary>
    private sealed class Observed(Aircraft aircraft, int owner, bool isLocal)
    {
        public Aircraft Aircraft => aircraft;
        public int Owner => owner;
        public bool IsLocal => isLocal;
        public Airbrake[] Airbrakes { get; } = AircraftParts.Airbrakes(aircraft);
        public ControlSurface[] SplitSurfaces { get; } = AircraftParts.SplitSurfaces(aircraft);
        public JetNozzle[] Nozzles { get; } = AircraftParts.Nozzles(aircraft);
    }
}
