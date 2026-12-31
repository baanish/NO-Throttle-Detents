using System.Reflection;
using BepInEx;
using HarmonyLib;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Game;
using UnityEngine.SceneManagement;

namespace NuclearOptionDetents;

/// <summary>Starts the mod's parts and passes on the game's events.</summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.baanish.nuclearoption.detents";
    public const string PluginName = "Nuclear Option Detents";
    public const string PluginVersion = "0.8.1";

    private readonly Harmony _harmony = new(PluginGuid);
    private ModConfig _config = null!;
    private DetentController _controller = null!;
    private NetworkValidation _networkValidation = null!;

    /// <summary>Null once drawing has failed. The detents run on without it.</summary>
    private DetentHud? _hud = new();

    private void Awake()
    {
        _config = new ModConfig(Config);
        _controller = new DetentController(_config, Logger);
        _networkValidation = new NetworkValidation(_config, _controller, Logger);
        DetentController.Current = _controller;
        SceneManager.activeSceneChanged += OnSceneChanged;
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded. Throttle={InstallPatches()}.");
    }

    private void Start() => _config.Profiles.AddInstalled();

    private void LateUpdate()
    {
        _networkValidation.Update();
        _controller.FindGauge();
        try
        {
            _hud?.Show(_controller.Indicator);
        }
        catch (Exception exception)
        {
            _hud?.Remove();
            _hud = null;
            Logger.LogWarning($"HUD indicator unavailable: {exception.Message}");
        }
    }

    private void OnSceneChanged(Scene previous, Scene current) =>
        ResetAll($"scene changed from '{previous.name}' to '{current.name}'");

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnSceneChanged;
        ResetAll("plugin unload");
        DetentController.Current = null;
        _harmony.UnpatchSelf();
    }

    private void ResetAll(string reason)
    {
        _hud?.Remove();
        _networkValidation.Reset();
        _controller.Reset(reason);
    }

    /// <summary>
    /// Installs all patches or none. Returns the outcome for the log.
    /// </summary>
    private string InstallPatches()
    {
        try
        {
            // The runtime looks up a game member when it compiles the method that uses it. Asking for a method's address
            // compiles it, so a member that a game update removed fails here, which leaves the throttle vanilla.
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(DetentController)))
            {
                method.MethodHandle.GetFunctionPointer();
            }

            _harmony.PatchAll(typeof(PilotPatches));
            _controller.IsPatched = true;
            return $"active: {typeof(void).FullName} {nameof(PilotPlayerState)}::{nameof(PilotPlayerState.PlayerThrottleAxis1Controls)}()";
        }
        catch (Exception exception)
        {
            _harmony.UnpatchSelf();
            return $"unavailable: {exception.Message}";
        }
    }
}
