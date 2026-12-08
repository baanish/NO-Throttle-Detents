using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using NuclearOptionDetents.Compatibility;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Patches;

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
            RuntimeController.ObserveThrottle(__instance,
                new ThrottlePatchObservation(source, HasForeignPatches: _foreignPatches, Prf: __runOriginal ? null : _prf));
        }
        catch (Exception exception)
        {
            RuntimeController.ResetIfLocalState(__instance);
            RuntimeController.ReportPatchFailure("Throttle ownership", exception);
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

/// <summary>Drops all cached local-player state when the pilot leaves the seat.</summary>
internal static class PilotStateLeavePatch
{
    public static void Prefix(PilotPlayerState __instance) => RuntimeController.ResetIfLocalState(__instance);
}

/// <summary>Catches frames where the throttle observer did not run, so pending holds are cancelled when controls are interrupted.</summary>
internal static class PlayerControlsPatch
{
    public static void Postfix(PilotPlayerState __instance) =>
        RuntimeController.ObserveControlFrame(__instance);
}
