using System.Runtime.CompilerServices;
using BepInEx;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using NuclearOptionDetents.Diagnostics;
using NuclearOptionDetents.Patches;
using NuclearOptionDetents.UI;
using UnityEngine.SceneManagement;

namespace NuclearOptionDetents;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.baanish.nuclearoption.detents";
    public const string PluginName = "Nuclear Option Detents";
    public const string PluginVersion = "0.6.0";

    private PatchInstaller? _patchInstaller;
    private ModConfig? _modConfig;
    private RuntimeController? _runtime;
    private DetentHudIndicator? _hudIndicator;
    private NetworkValidationObserver? _networkValidation;
    private bool _hudFailureLogged;

    /// <summary>Config, patches, and HUD are installed independently: a HUD failure logs once and leaves the detents running.</summary>
    private void Awake()
    {
        _modConfig = new ModConfig(Config);
        _runtime = new RuntimeController(_modConfig, Logger);
        RuntimeController.Current = _runtime;
        _networkValidation = new NetworkValidationObserver(_modConfig, _runtime, Logger);
        _patchInstaller = new PatchInstaller(Logger);
        var throttleObserver = _patchInstaller.Install();
        try
        {
            InitializeHudIndicator(_runtime);
        }
        catch (Exception exception)
        {
            _hudIndicator = null;
            _hudFailureLogged = true;
            Logger.LogWarning($"HUD indicator unavailable: {exception.Message}");
        }
        SceneManager.activeSceneChanged += HandleActiveSceneChanged;

        _runtime.SetPatchStatus(throttleObserver.Active);
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded. Throttle={throttleObserver.Status}.");
    }

    private void Start() => _modConfig?.RefreshInstalledAircraft();

    /// <summary>
    /// Kept out of <see cref="Awake"/> and un-inlined so a missing TextMeshPro or HUD type fails when this
    /// method is called rather than when the plugin is first loaded.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeHudIndicator(RuntimeController runtime)
    {
        _hudIndicator = new DetentHudIndicator(runtime);
        if (!_hudIndicator.IsAvailable)
        {
            Logger.LogWarning("HUD indicator unavailable: ThrottleGauge.throttleLabel was not found with the expected TextMeshProUGUI type.");
        }
    }

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
        _hudIndicator?.Reset();
        _networkValidation?.Reset();
        _runtime?.ResetAll("plugin unload");
        RuntimeController.Current = null;
        _patchInstaller?.Uninstall();
    }

    /// <summary>Renders after the game's HUD has updated for the frame; a throw tears down the indicator and is logged only once.</summary>
    private void LateUpdate()
    {
        _networkValidation?.Update();
        try
        {
            _hudIndicator?.Update();
        }
        catch (Exception exception)
        {
            _hudIndicator?.Reset();
            _hudIndicator = null;
            if (!_hudFailureLogged)
            {
                Logger.LogWarning($"HUD indicator unavailable: {exception.Message}");
                _hudFailureLogged = true;
            }
        }
    }

    /// <summary>Scene changes destroy the cloned HUD label, so both the indicator and the detent state start over.</summary>
    private void HandleActiveSceneChanged(Scene previous, Scene current)
    {
        _hudIndicator?.Reset();
        _networkValidation?.Reset();
        _runtime?.ResetAll($"scene changed from '{previous.name}' to '{current.name}'");
    }
}
