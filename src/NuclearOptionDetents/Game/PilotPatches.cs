using System.Reflection;
using HarmonyLib;

namespace NuclearOptionDetents.Game;

/// <summary>
/// The mod's only patches, all on the local player's own controls. They only report to the controller.
/// </summary>
internal static class PilotPatches
{
    /// <summary>Runs last, so it sees the throttle any other mod produced. A failure here never reaches the game.</summary>
    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.PlayerThrottleAxis1Controls))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void AfterThrottle(PilotPlayerState __instance, MethodBase __originalMethod, bool __runOriginal)
    {
        var controller = DetentController.Current;
        try
        {
            controller?.ObserveThrottle(__instance, __originalMethod, __runOriginal);
        }
        catch (Exception exception)
        {
            controller!.Reset("throttle observation failed");
            controller.LogFailureOnce("Throttle observation", exception);
        }
    }

    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.PlayerControls))]
    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    private static void AfterControls(PilotPlayerState __instance) => DetentController.Current?.ObserveControls(__instance);

    [HarmonyPatch(typeof(PilotPlayerState), nameof(PilotPlayerState.LeaveState))]
    [HarmonyPrefix]
    private static void BeforeLeaving(PilotPlayerState __instance) => DetentController.Current?.LeaveSeat(__instance);
}
