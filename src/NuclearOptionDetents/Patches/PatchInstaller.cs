using System;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOptionDetents.Compatibility;

namespace NuclearOptionDetents.Patches;

internal sealed class PatchInstaller
{
    internal const string HarmonyId = "com.baanish.nuclearoption.detents";
    private readonly Harmony _harmony = new(HarmonyId);
    private readonly ManualLogSource _log;

    public PatchInstaller(ManualLogSource log)
    {
        _log = log;
    }

    public (bool Active, string Status) Install()
    {
        try
        {
            RuntimeCompatibility.ResolveThrottleObserverFields();
            ResolveOptionalCapability("airbrake", RuntimeCompatibility.ResolveAirbrakeFields);
            ResolveOptionalCapability("split airbrake", RuntimeCompatibility.ResolveSplitAirbrakeFields);
            ResolveOptionalCapability("afterburner", RuntimeCompatibility.ResolveJetNozzleFields);

            var target = AccessTools.DeclaredMethod(typeof(PilotPlayerState), "PlayerThrottleAxis1Controls", Type.EmptyTypes)
                         ?? throw new MissingMethodException(nameof(PilotPlayerState), "PlayerThrottleAxis1Controls");
            _harmony.Patch(
                target,
                postfix: new HarmonyMethod(typeof(ThrottleInputPatch), nameof(ThrottleInputPatch.Postfix)) { priority = Priority.Last });

            var controlFrameTarget = AccessTools.DeclaredMethod(typeof(PilotPlayerState), "PlayerControls", Type.EmptyTypes)
                                     ?? throw new MissingMethodException(nameof(PilotPlayerState), "PlayerControls");
            _harmony.Patch(
                controlFrameTarget,
                postfix: new HarmonyMethod(typeof(PlayerControlsPatch), nameof(PlayerControlsPatch.Postfix)) { priority = Priority.Last });

            var leaveTarget = AccessTools.DeclaredMethod(typeof(PilotPlayerState), "LeaveState", Type.EmptyTypes);
            if (leaveTarget is not null)
            {
                _harmony.Patch(
                    leaveTarget,
                    prefix: new HarmonyMethod(typeof(PilotStateLeavePatch), nameof(PilotStateLeavePatch.Prefix)));
            }
            else
            {
                _log.LogWarning("PilotPlayerState.LeaveState() was not found. Scene, identity, and observer-gap resets remain active.");
            }

            return (true, $"active: {target.ReturnType.FullName} {target.DeclaringType?.FullName}::{target.Name}()");
        }
        catch (Exception exception)
        {
            _harmony.UnpatchSelf();
            return (false, $"unavailable: {exception.Message}");
        }
    }

    public void Uninstall() => _harmony.UnpatchSelf();

    private void ResolveOptionalCapability(string name, Action resolver)
    {
        try
        {
            resolver();
        }
        catch (Exception exception)
        {
            _log.LogWarning($"{name} capability discovery unavailable: {exception.Message}");
        }
    }
}
