using System.Reflection;
using HarmonyLib;
using NuclearOptionDetents.Core;
using Rewired;
using UnityEngine;

namespace NuclearOptionDetents.Compatibility;

internal static class RuntimeCompatibility
{
    internal sealed record ThrottleFields(
        AccessTools.FieldRef<PilotPlayerState, Player> Player,
        AccessTools.FieldRef<PilotPlayerState, bool> Collective,
        AccessTools.FieldRef<PilotPlayerState, float> Strength,
        AccessTools.FieldRef<PilotPlayerState, Pilot> Pilot,
        AccessTools.FieldRef<Pilot, Aircraft> Aircraft,
        AccessTools.FieldRef<PilotPlayerState, ControlInputs> Inputs,
        AccessTools.FieldRef<PilotPlayerState, float> SimulatedThrottle,
        Func<Aircraft, bool> AutoHover,
        Func<Aircraft, bool> IsLocalAircraft);

    public static ThrottleFields? Throttle { get; private set; }
    public static FieldInfo? JetNozzleAfterburners => _afterburnerFields?.Array;
    public static bool PartFieldsResolved =>
        _airbrakeSerializedAircraft is not null &&
        _airbrakeAttachedAircraft is not null &&
        _controlSurfaceAircraft is not null &&
        _controlSurfaceMaxSplit is not null &&
        _jetNozzleAircraft is not null &&
        _afterburnerFields is not null;

    private static AccessTools.FieldRef<Airbrake, Aircraft>? _airbrakeSerializedAircraft;
    private static AccessTools.FieldRef<Airbrake, Aircraft>? _airbrakeAttachedAircraft;
    private static AccessTools.FieldRef<ControlSurface, Aircraft>? _controlSurfaceAircraft;
    private static AccessTools.FieldRef<ControlSurface, float>? _controlSurfaceMaxSplit;
    private static AccessTools.FieldRef<JetNozzle, Aircraft>? _jetNozzleAircraft;
    private static (FieldInfo Array, FieldInfo Start, FieldInfo End)? _afterburnerFields;
    private static FieldInfo? _aircraftDefinition;
    private static (FieldInfo Id, FieldInfo Name)? _definitionIdentity;

    // Aircraft inherits UnityEngine.Object via Mirage.NetworkBehaviour, which is not a compile reference.
    public static bool IsAlive(object? value) =>
        value is UnityEngine.Object unityObject ? unityObject != null : value is not null;

    public static void ResolveThrottleObserverFields()
    {
        RequireDirectField(typeof(ControlInputs), "throttle", typeof(float), isStatic: false);
        RequireDirectField(typeof(PlayerSettings), "invertCollective", typeof(bool), isStatic: true);
        RequireDirectField(typeof(GameManager), "flightControlsEnabled", typeof(bool), isStatic: true);
        RequireDirectField(typeof(PlayerSettings), "throttleUseNegative", typeof(bool), isStatic: true);
        RequireDirectField(typeof(PlayerSettings), "throttleUseRelative", typeof(bool), isStatic: true);
        var pilotField = RequireField(typeof(PilotBaseState), "pilot", typeof(Pilot));
        var inputsField = RequireField(typeof(PilotBaseState), "controlInputs", typeof(ControlInputs));
        var autoHoverMethod = AccessTools.DeclaredMethod(typeof(Aircraft), "IsAutoHoverEnabled", Type.EmptyTypes) ??
                              throw new MissingMethodException(typeof(Aircraft).FullName, "IsAutoHoverEnabled");
        if (autoHoverMethod.ReturnType != typeof(bool))
        {
            throw new InvalidOperationException("Aircraft.IsAutoHoverEnabled() does not return bool.");
        }
        var localAircraftMethod = AccessTools.DeclaredMethod(
                                      typeof(GameManager),
                                      "IsLocalAircraft",
                                      new[] { typeof(Aircraft) }) ??
                                  throw new MissingMethodException(typeof(GameManager).FullName, "IsLocalAircraft(Aircraft)");
        if (localAircraftMethod.ReturnType != typeof(bool) || !localAircraftMethod.IsStatic)
        {
            throw new InvalidOperationException("GameManager.IsLocalAircraft(Aircraft) has an unexpected shape.");
        }
        _aircraftDefinition = RequireField(typeof(Aircraft), "definition", typeof(UnitDefinition));
        _definitionIdentity = (
            RequireField(typeof(UnitDefinition), "jsonKey", typeof(string), declared: true),
            RequireField(typeof(UnitDefinition), "unitName", typeof(string), declared: true));
        Throttle = new(
            DeclaredRef<PilotPlayerState, Player>("player"),
            DeclaredRef<PilotPlayerState, bool>("collective"),
            DeclaredRef<PilotPlayerState, float>("pilotStrength"),
            AccessTools.FieldRefAccess<PilotPlayerState, Pilot>(pilotField),
            DeclaredRef<Pilot, Aircraft>("aircraft"),
            AccessTools.FieldRefAccess<PilotPlayerState, ControlInputs>(inputsField),
            DeclaredRef<PilotPlayerState, float>("simulatedThrottle"),
            AccessTools.MethodDelegate<Func<Aircraft, bool>>(autoHoverMethod),
            AccessTools.MethodDelegate<Func<Aircraft, bool>>(localAircraftMethod));
    }

    public static bool TryGetAirframeIdentity(Aircraft aircraft, out string id, out string displayName)
    {
        id = string.Empty;
        displayName = string.Empty;
        return _aircraftDefinition?.GetValue(aircraft) is UnitDefinition definition &&
               TryGetDefinitionIdentity(definition, out id, out displayName);
    }

    public static bool TryGetDefinitionIdentity(UnitDefinition definition, out string id, out string displayName)
    {
        id = string.Empty;
        displayName = string.Empty;
        if (_definitionIdentity is not { } identity)
        {
            return false;
        }

        id = identity.Id.GetValue(definition) as string ?? string.Empty;
        displayName = identity.Name.GetValue(definition) as string ?? string.Empty;
        return !string.IsNullOrEmpty(id);
    }

    public static void ResolveAirbrakeFields() =>
        (_airbrakeSerializedAircraft, _airbrakeAttachedAircraft) =
            (DeclaredRef<Airbrake, Aircraft>("aircraft"), DeclaredRef<Airbrake, Aircraft>("attachedAircraft"));

    public static void ResolveSplitAirbrakeFields() =>
        (_controlSurfaceAircraft, _controlSurfaceMaxSplit) =
            (DeclaredRef<ControlSurface, Aircraft>("aircraft"), DeclaredRef<ControlSurface, float>("maxSplit"));

    public static void ResolveJetNozzleFields()
    {
        _jetNozzleAircraft = DeclaredRef<JetNozzle, Aircraft>("aircraft");
        var array = AccessTools.DeclaredField(typeof(JetNozzle), "afterburners") ??
                    throw new MissingFieldException(typeof(JetNozzle).FullName, "afterburners");
        var afterburnerType = array.FieldType.GetElementType() ??
                              throw new InvalidOperationException("JetNozzle.afterburners is not an array.");
        _afterburnerFields = (array,
            RequireField(afterburnerType, "throttleStart", typeof(float), declared: true),
            RequireField(afterburnerType, "throttleEnd", typeof(float), declared: true));
    }

    public static Airbrake[]? FindOwnedAirbrakes(Aircraft aircraft) =>
        _airbrakeSerializedAircraft is { } serialized && _airbrakeAttachedAircraft is { } attached
            ? Resources.FindObjectsOfTypeAll<Airbrake>()
                .Where(brake => brake != null &&
                                (ReferenceEquals(serialized(brake), aircraft) || ReferenceEquals(attached(brake), aircraft)))
                .ToArray()
            : null;

    public static ControlSurface[]? FindOwnedSplitSurfaces(Aircraft aircraft) =>
        _controlSurfaceAircraft is { } owner && _controlSurfaceMaxSplit is { } maxSplit
            ? Resources.FindObjectsOfTypeAll<ControlSurface>()
                .Where(surface => surface != null && ReferenceEquals(owner(surface), aircraft) && maxSplit(surface) > 0f)
                .ToArray()
            : null;

    public static JetNozzle[]? FindOwnedNozzles(Aircraft aircraft) =>
        _jetNozzleAircraft is { } owner
            ? Resources.FindObjectsOfTypeAll<JetNozzle>()
                .Where(nozzle => nozzle != null && ReferenceEquals(owner(nozzle), aircraft))
                .ToArray()
            : null;

    public static IReadOnlyList<AfterburnerRangeSample>? ReadAfterburnerRanges(JetNozzle nozzle)
    {
        if (_afterburnerFields is not { } fields || fields.Array.GetValue(nozzle) is not Array afterburners)
        {
            return null;
        }

        var ranges = new List<AfterburnerRangeSample>(afterburners.Length);
        foreach (var stage in afterburners)
        {
            if (stage is not null)
            {
                ranges.Add(new AfterburnerRangeSample(
                    (float)fields.Start.GetValue(stage),
                    (float)fields.End.GetValue(stage)));
            }
        }
        return ranges;
    }

    public static FieldInfo RequireField(Type type, string name, Type expectedType, bool declared = false)
    {
        var field = (declared ? AccessTools.DeclaredField(type, name) : AccessTools.Field(type, name)) ??
            throw new MissingFieldException(type.FullName, name);
        if (field.FieldType != expectedType)
        {
            throw new InvalidOperationException(
                $"Field {field.DeclaringType?.FullName}.{field.Name} is {field.FieldType.FullName}; expected {expectedType.FullName}.");
        }
        return field;
    }

    private static AccessTools.FieldRef<T, TField> DeclaredRef<T, TField>(string name) =>
        AccessTools.FieldRefAccess<T, TField>(RequireField(typeof(T), name, typeof(TField), declared: true));

    private static void RequireDirectField(Type type, string name, Type expectedType, bool isStatic)
    {
        var field = RequireField(type, name, expectedType, declared: true);
        if (field.IsStatic != isStatic)
        {
            throw new InvalidOperationException(
                $"Field {field.DeclaringType?.FullName}.{field.Name} has the wrong static/instance shape.");
        }
    }
}
