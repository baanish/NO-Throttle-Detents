using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using NuclearOptionDetents.Core;

namespace NuclearOptionDetents.Game;

internal enum ThrottleStepper
{
    Game,
    PauelsInputFix,

    /// <summary>What PauelsRandomFixes had before ThrottleInputFix.</summary>
    PauelsRelativeVelocity,
    Unknown,
}

/// <summary>Who stepped the throttle accumulator, read from the patches on the game's throttle method.</summary>
/// <param name="InputFix">Set when the stepper is PauelsRandomFixes' ThrottleInputFix.</param>
/// <param name="PatchedByOthers">A patch other than this mod's and the stepper's is on the method too.</param>
internal readonly record struct ThrottleOwnership(ThrottleStepper Stepper, PauelsInputFix? InputFix, bool PatchedByOthers)
{
    private static (Patch[], Patch[], Patch[], Patch[], Patch[]) _seenPatches;

    /// <summary>What owns the throttle on frames where the game's own method is skipped.</summary>
    private static ThrottleOwnership _replacement;

    public static ThrottleOwnership Read(MethodBase throttleMethod, bool gameMethodRan)
    {
        // Harmony makes new arrays whenever a mod patches or unpatches the method, also in flight.
        var info = throttleMethod.GetPatchInfo();
        var patches = (info.prefixes, info.postfixes, info.transpilers, info.finalizers, info.ilmanipulators);
        if (patches != _seenPatches)
        {
            _replacement = FindReplacement(info);
            _seenPatches = patches;
        }

        return gameMethodRan ? new(ThrottleStepper.Game, null, _replacement.PatchedByOthers) : _replacement;
    }

    private static ThrottleOwnership FindReplacement(PatchInfo info)
    {
        // Only a prefix that returns bool can skip the game's method. With two, there is no telling which one did.
        var skippers = info.prefixes.Where(patch => patch.PatchMethod.ReturnType == typeof(bool)).ToArray();
        var replacement = skippers.Length == 1 ? skippers[0] : null;
        var type = replacement?.PatchMethod.DeclaringType;
        var (stepper, inputFix) = type?.Assembly.GetName().Name != "Pauel3312.PauelsRandomFixes"
            ? (ThrottleStepper.Unknown, null)
            : (type.FullName, replacement!.PatchMethod.Name) switch
            {
                ("PRF.Fixes.ThrottleRelativeVelocity", "ThrottleAxis1ControlsReplacer") =>
                    (ThrottleStepper.PauelsRelativeVelocity, null),
                ("PRF.Fixes.ThrottleInputFix", "PlayerThrottleAxis1ControlsPrefix" or "PlayerThrottleAxis1ControlsReplacer")
                    when PauelsInputFix.TryBind(type) is { } bound => (ThrottleStepper.PauelsInputFix, bound),
                _ => (ThrottleStepper.Unknown, default(PauelsInputFix)),
            };
        var others = info.prefixes.Concat(info.postfixes).Concat(info.transpilers).Concat(info.finalizers).Concat(info.ilmanipulators)
            .Any(patch => patch.owner != Plugin.PluginGuid && (stepper == ThrottleStepper.Unknown || patch != replacement));
        return new(stepper, inputFix, others);
    }
}

/// <summary>
/// The parts of PauelsRandomFixes' ThrottleInputFix this mod has to follow: how it reads input, and the endpoints it
/// holds itself.
/// </summary>
internal sealed class PauelsInputFix
{
    private readonly Func<float, float> _relativeInput;
    private readonly MethodInfo _usesRelativeHandling;
    private readonly object[] _button;
    private readonly object[] _splitAxis;
    private readonly (ConfigEntry<bool> Enabled, ConfigEntry<int> Hold,
        AccessTools.FieldRef<bool> Airbrake, AccessTools.FieldRef<bool> Afterburner)? _detents;

    private PauelsInputFix(Type fix)
    {
        _relativeInput = AccessTools.MethodDelegate<Func<float, float>>(AccessTools.DeclaredMethod(fix, "GetRelativeInput"));
        _usesRelativeHandling = AccessTools.DeclaredMethod(fix, "ShouldUseRelativeHandling");
        var inputKind = _usesRelativeHandling.GetParameters().Single().ParameterType;
        _button = new[] { Enum.Parse(inputKind, "IncrementalButton") };
        _splitAxis = new[] { Enum.Parse(inputKind, "IncrementalAxis") };

        var fields = new[] { "_relativeThrottleDetents", "_relativeDetentHoldMilliseconds", "_hasAirbrakeDetent", "_hasAfterburnerDetent" }
            .Select(name => AccessTools.DeclaredField(fix, name)).ToArray();
        if (fields.Any(field => field is not null))
        {
            _detents = ((ConfigEntry<bool>)fields[0].GetValue(null), (ConfigEntry<int>)fields[1].GetValue(null),
                AccessTools.StaticFieldRefAccess<bool>(fields[2]), AccessTools.StaticFieldRefAccess<bool>(fields[3]));
        }
    }

    /// <summary>The endpoints it holds on the seated aircraft. Its first version, 0.34.2.1, held none.</summary>
    public Endpoints HeldEndpoints => _detents is { } detents && detents.Enabled.Value && detents.Hold.Value > 0
        ? new(detents.Airbrake(), detents.Afterburner())
        : default;

    /// <summary>The input it steps the throttle by, or null when it lets the device set the throttle's position.</summary>
    public float? RelativeInput(ThrottleDevice device, bool relativeAxis, float rawInput)
    {
        var relative = relativeAxis ||
            device == ThrottleDevice.Digital && (bool)_usesRelativeHandling.Invoke(null, _button) ||
            device == ThrottleDevice.SplitAnalog && (bool)_usesRelativeHandling.Invoke(null, _splitAxis);
        return relative ? _relativeInput(rawInput) : null;
    }

    /// <summary>Null when a later version no longer has these members. It then counts as unknown and the detents stay off.</summary>
    public static PauelsInputFix? TryBind(Type fix)
    {
        try
        {
            return new PauelsInputFix(fix);
        }
        catch (Exception exception)
        {
            DetentController.Current?.LogFailureOnce("PRF ThrottleInputFix patch", exception);
            return null;
        }
    }
}
