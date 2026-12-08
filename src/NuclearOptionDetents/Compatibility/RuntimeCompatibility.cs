using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOptionDetents.Core;
using Rewired;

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
    public static AccessTools.FieldRef<Airbrake, Aircraft>? AirbrakeSerializedAircraft { get; private set; }
    public static AccessTools.FieldRef<Airbrake, Aircraft>? AirbrakeAttachedAircraft { get; private set; }
    public static AccessTools.FieldRef<ControlSurface, Aircraft>? ControlSurfaceAircraft { get; private set; }
    public static AccessTools.FieldRef<ControlSurface, float>? ControlSurfaceMaxSplit { get; private set; }
    public static AccessTools.FieldRef<JetNozzle, Aircraft>? JetNozzleAircraft { get; private set; }
    private static (FieldInfo Array, FieldInfo Start, FieldInfo End)? _afterburnerFields;
    private static FieldInfo? _aircraftDefinition;
    private static (FieldInfo Id, FieldInfo Name)? _definitionIdentity;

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
        if (_aircraftDefinition?.GetValue(aircraft) is not UnitDefinition definition)
        {
            return false;
        }

        return TryGetDefinitionIdentity(definition, out id, out displayName);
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

    public static void ResolveAirbrakeFields()
    {
        (AirbrakeSerializedAircraft, AirbrakeAttachedAircraft) =
            (DeclaredRef<Airbrake, Aircraft>("aircraft"), DeclaredRef<Airbrake, Aircraft>("attachedAircraft"));
    }

    public static void ResolveSplitAirbrakeFields()
    {
        (ControlSurfaceAircraft, ControlSurfaceMaxSplit) =
            (DeclaredRef<ControlSurface, Aircraft>("aircraft"), DeclaredRef<ControlSurface, float>("maxSplit"));
    }

    public static void ResolveJetNozzleFields()
    {
        JetNozzleAircraft = DeclaredRef<JetNozzle, Aircraft>("aircraft");
        var array = AccessTools.DeclaredField(typeof(JetNozzle), "afterburners") ??
                    throw new MissingFieldException(typeof(JetNozzle).FullName, "afterburners");
        var afterburnerType = array.FieldType.GetElementType() ??
                              throw new InvalidOperationException("JetNozzle.afterburners is not an array.");
        _afterburnerFields = (array,
            RequireField(afterburnerType, "throttleStart", typeof(float), declared: true),
            RequireField(afterburnerType, "throttleEnd", typeof(float), declared: true));
    }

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

    public static string FormatMethod(MethodBase method)
    {
        var parameters = string.Join(", ", method.GetParameters().Select(parameter =>
            $"{parameter.ParameterType.FullName} {parameter.Name}"));
        var returnType = method is MethodInfo methodInfo ? methodInfo.ReturnType.FullName : "System.Void";
        return $"{returnType} {method.DeclaringType?.FullName}::{method.Name}({parameters})";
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

    private static FieldInfo RequireField(Type type, string name, Type expectedType, bool declared = false)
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

}
