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
    public static FieldInfo? JetNozzleAfterburners => _afterburners?.Array;
    public static bool PartFieldsResolved =>
        _airbrake is not null && _split is not null && _nozzleAircraft is not null && _afterburners is not null;

    private static (AccessTools.FieldRef<Airbrake, Aircraft> Serialized, AccessTools.FieldRef<Airbrake, Aircraft> Attached)? _airbrake;
    private static (AccessTools.FieldRef<ControlSurface, Aircraft> Aircraft, AccessTools.FieldRef<ControlSurface, float> MaxSplit)? _split;
    private static AccessTools.FieldRef<JetNozzle, Aircraft>? _nozzleAircraft;
    private static (FieldInfo Array, FieldInfo Start, FieldInfo End)? _afterburners;
    private static (FieldInfo Definition, FieldInfo Id, FieldInfo Name)? _identity;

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
        _identity = (
            RequireField(typeof(Aircraft), "definition", typeof(UnitDefinition)),
            RequireField(typeof(UnitDefinition), "jsonKey", typeof(string), declared: true),
            RequireField(typeof(UnitDefinition), "unitName", typeof(string), declared: true));
        Throttle = new(
            DeclaredRef<PilotPlayerState, Player>("player"),
            DeclaredRef<PilotPlayerState, bool>("collective"),
            DeclaredRef<PilotPlayerState, float>("pilotStrength"),
            AccessTools.FieldRefAccess<PilotPlayerState, Pilot>(RequireField(typeof(PilotBaseState), "pilot", typeof(Pilot))),
            DeclaredRef<Pilot, Aircraft>("aircraft"),
            AccessTools.FieldRefAccess<PilotPlayerState, ControlInputs>(RequireField(typeof(PilotBaseState), "controlInputs", typeof(ControlInputs))),
            DeclaredRef<PilotPlayerState, float>("simulatedThrottle"),
            AccessTools.MethodDelegate<Func<Aircraft, bool>>(autoHoverMethod),
            AccessTools.MethodDelegate<Func<Aircraft, bool>>(localAircraftMethod));
    }

    public static bool TryGetAirframeIdentity(Aircraft aircraft, out string id, out string displayName) =>
        TryGetDefinitionIdentity(_identity?.Definition.GetValue(aircraft) as UnitDefinition, out id, out displayName);

    public static bool TryGetDefinitionIdentity(UnitDefinition? definition, out string id, out string displayName)
    {
        id = displayName = string.Empty;
        if (_identity is not { } identity || definition is null)
        {
            return false;
        }

        id = identity.Id.GetValue(definition) as string ?? string.Empty;
        displayName = identity.Name.GetValue(definition) as string ?? string.Empty;
        return !string.IsNullOrEmpty(id);
    }

    public static void ResolveAirbrakeFields() =>
        _airbrake = (DeclaredRef<Airbrake, Aircraft>("aircraft"), DeclaredRef<Airbrake, Aircraft>("attachedAircraft"));

    public static void ResolveSplitAirbrakeFields() =>
        _split = (DeclaredRef<ControlSurface, Aircraft>("aircraft"), DeclaredRef<ControlSurface, float>("maxSplit"));

    public static void ResolveJetNozzleFields()
    {
        _nozzleAircraft = DeclaredRef<JetNozzle, Aircraft>("aircraft");
        var afterburners = AccessTools.DeclaredField(typeof(JetNozzle), "afterburners") ??
                           throw new MissingFieldException(typeof(JetNozzle).FullName, "afterburners");
        var afterburnerType = afterburners.FieldType.GetElementType() ??
                              throw new InvalidOperationException("JetNozzle.afterburners is not an array.");
        _afterburners = (afterburners,
            RequireField(afterburnerType, "throttleStart", typeof(float), declared: true),
            RequireField(afterburnerType, "throttleEnd", typeof(float), declared: true));
    }

    public static Airbrake[]? FindOwnedAirbrakes(Aircraft aircraft) =>
        _airbrake is { } brakes
            ? Find<Airbrake>(brake => ReferenceEquals(brakes.Serialized(brake), aircraft) ||
                                      ReferenceEquals(brakes.Attached(brake), aircraft))
            : null;

    public static ControlSurface[]? FindOwnedSplitSurfaces(Aircraft aircraft) =>
        _split is { } split
            ? Find<ControlSurface>(surface => ReferenceEquals(split.Aircraft(surface), aircraft) && split.MaxSplit(surface) > 0f)
            : null;

    public static JetNozzle[]? FindOwnedNozzles(Aircraft aircraft) =>
        _nozzleAircraft is { } owner
            ? Find<JetNozzle>(nozzle => ReferenceEquals(owner(nozzle), aircraft))
            : null;

    // Aircraft parts can be unparented by the game, so ownership is read from the component instead of the hierarchy.
    private static T[] Find<T>(Func<T, bool> ownedByAircraft) where T : UnityEngine.Object =>
        Resources.FindObjectsOfTypeAll<T>().Where(component => component != null && ownedByAircraft(component)).ToArray();

    public static IReadOnlyList<AfterburnerRangeSample>? ReadAfterburnerRanges(JetNozzle nozzle)
    {
        if (_afterburners is not { } fields || fields.Array.GetValue(nozzle) is not Array afterburners)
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
