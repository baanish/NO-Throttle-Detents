using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Patches;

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
/// Observes the local pilot's throttle after vanilla (or a replacement) has updated it. Running at
/// last priority means this sees the final value another mod produced instead of racing it.
/// </summary>
internal static class ThrottleInputPatch
{
    private static PatchArrays _patches;
    private static bool _foreignPatches;
    private static bool _legacyPrf;
    private static PrfThrottleInput? _prf;

    [HarmonyPriority(Priority.Last)]
    public static void Postfix(
        PilotPlayerState __instance,
        MethodBase __originalMethod,
        bool __runOriginal)
    {
        try
        {
            ReadPatchOwnership(__originalMethod);
            var source = __runOriginal ? ThrottleInputSource.Original
                : _legacyPrf ? ThrottleInputSource.LegacyPrf
                : _prf is not null ? ThrottleInputSource.Prf
                : ThrottleInputSource.UnknownReplacement;
            RuntimeController.Current?.ObserveThrottle(__instance,
                new ThrottlePatchObservation(source, HasForeignPatches: _foreignPatches, Prf: __runOriginal ? null : _prf));
        }
        catch (Exception exception)
        {
            RuntimeController.Current?.ResetIfLocalState(__instance);
            RuntimeController.Current?.ReportPatchFailure("Throttle ownership", exception);
        }
    }

    private static void ReadPatchOwnership(MethodBase method)
    {
        var info = method.GetPatchInfo();
        if (info is null)
        {
            _patches = default;
            _legacyPrf = _foreignPatches = false;
            _prf = null;
            return;
        }

        var patches = new PatchArrays(info.prefixes, info.postfixes, info.transpilers, info.finalizers, info.ilmanipulators);
        if (_patches == patches)
        {
            return;
        }

        _legacyPrf = false;
        _prf = null;
        var skippers = info.prefixes.Where(patch => patch.PatchMethod.ReturnType == typeof(bool)).ToArray();
        var replacement = skippers.Length == 1 ? skippers[0] : null;
        if (replacement?.PatchMethod is { } prefix &&
            prefix.DeclaringType is { } type &&
            type.Assembly.GetName().Name == "Pauel3312.PauelsRandomFixes")
        {
            if (type.FullName == "PRF.Fixes.ThrottleRelativeVelocity" &&
                prefix.Name == "ThrottleAxis1ControlsReplacer")
            {
                _legacyPrf = true;
            }
            else if (type.FullName == "PRF.Fixes.ThrottleInputFix" &&
                     prefix.Name == "PlayerThrottleAxis1ControlsPrefix")
            {
                _prf = PrfThrottleInput.TryBind(type);
            }
        }

        _foreignPatches = info.prefixes.Concat(info.postfixes).Concat(info.transpilers)
            .Concat(info.finalizers).Concat(info.ilmanipulators)
            .Any(patch => patch.owner != PatchInstaller.HarmonyId &&
                          (patch != replacement || (!_legacyPrf && _prf is null)));
        _patches = patches;
    }

    private readonly record struct PatchArrays(
        Patch[] Prefixes, Patch[] Postfixes, Patch[] Transpilers, Patch[] Finalizers, Patch[] IlManipulators);
}

internal sealed class PrfThrottleInput(
    Func<float, float> relativeInput,
    MethodInfo shouldUseRelative,
    object[] buttonArg,
    object[] splitAxisArg,
    (ConfigEntry<bool> Toggle, ConfigEntry<int> Hold, FieldInfo Airbrake, FieldInfo Afterburner)? detents)
{
    public (bool IsRelative, float Input, EndpointDetents Detents) ReadFrame(
        ThrottleInputDevice device, bool relativeAxis, float rawThrottle)
    {
        var isRelative = relativeAxis ||
            (device == ThrottleInputDevice.Digital && (bool)shouldUseRelative.Invoke(null, buttonArg)!) ||
            (device == ThrottleInputDevice.SplitAnalog && (bool)shouldUseRelative.Invoke(null, splitAxisArg)!);
        if (!isRelative)
        {
            return default;
        }

        var active = detents is { } d && d.Toggle.Value && d.Hold.Value > 0
            ? new EndpointDetents(Idle: (bool)d.Airbrake.GetValue(null)!, Afterburner: (bool)d.Afterburner.GetValue(null)!)
            : default;
        return (true, relativeInput(rawThrottle), active);
    }

    public static PrfThrottleInput? TryBind(Type type)
    {
        try
        {
            if (AccessTools.DeclaredMethod(type, "GetRelativeInput", new[] { typeof(float) }) is not { } input ||
                AccessTools.DeclaredMethod(type, "ShouldUseRelativeHandling") is not { IsStatic: true } relative ||
                relative.ReturnType != typeof(bool) ||
                relative.GetParameters() is not [{ ParameterType.IsEnum: true } mode])
            {
                return null;
            }

            var enabled = AccessTools.DeclaredField(type, "_relativeThrottleDetents");
            var duration = AccessTools.DeclaredField(type, "_relativeDetentHoldMilliseconds");
            var airbrake = AccessTools.DeclaredField(type, "_hasAirbrakeDetent");
            var afterburner = AccessTools.DeclaredField(type, "_hasAfterburnerDetent");
            (ConfigEntry<bool>, ConfigEntry<int>, FieldInfo, FieldInfo)? detentFields = null;
            if (enabled is not null || duration is not null || airbrake is not null || afterburner is not null)
            {
                if (enabled?.GetValue(null) is not ConfigEntry<bool> toggle ||
                    duration?.GetValue(null) is not ConfigEntry<int> hold ||
                    airbrake is not { IsStatic: true } || airbrake.FieldType != typeof(bool) ||
                    afterburner is not { IsStatic: true } || afterburner.FieldType != typeof(bool))
                {
                    return null;
                }
                detentFields = (toggle, hold, airbrake, afterburner);
            }

            return new PrfThrottleInput(
                (Func<float, float>)input.CreateDelegate(typeof(Func<float, float>)),
                relative,
                new[] { Enum.Parse(mode.ParameterType, "IncrementalButton") },
                new[] { Enum.Parse(mode.ParameterType, "IncrementalAxis") },
                detentFields);
        }
        catch (Exception exception)
        {
            RuntimeController.Current?.ReportPatchFailure("PRF ThrottleInputFix", exception);
            return null;
        }
    }
}

/// <summary>Drops all cached local-player state when the pilot leaves the seat.</summary>
internal static class PilotStateLeavePatch
{
    public static void Prefix(PilotPlayerState __instance) => RuntimeController.Current?.ResetIfLocalState(__instance);
}

/// <summary>Catches frames where the throttle observer did not run, so pending holds are cancelled when controls are interrupted.</summary>
internal static class PlayerControlsPatch
{
    public static void Postfix(PilotPlayerState __instance) => RuntimeController.Current?.ObserveControlFrame(__instance);
}
