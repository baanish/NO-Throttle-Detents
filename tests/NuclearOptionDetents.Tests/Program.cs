using System.Reflection;
using NuclearOptionDetents.Config;
using NuclearOptionDetents.Core;
using NuclearOptionDetents.Diagnostics;

namespace NuclearOptionDetents.Tests;

internal static class Program
{
    private static int Main()
    {
        var tests = typeof(Program)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.ReturnType == typeof(void) && !method.IsGenericMethod && method.GetParameters().Length == 0)
            .Select(method => (method.Name, Test: method.CreateDelegate<Action>()))
            .ToArray();

        int failures = 0;
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed");
        return failures == 0 ? 0 : 1;
    }

    private static void NetworkValidationAlwaysObservesLocal()
    {
        True(NetworkValidationSelection.ShouldObserve(local: true, owner: 30, requestedRemoteOwner: -1));
        True(NetworkValidationSelection.ShouldObserve(local: true, owner: 30, requestedRemoteOwner: 8));
    }

    private static void NetworkValidationRequiresSelectedRemote()
    {
        False(NetworkValidationSelection.ShouldObserve(local: false, owner: 8, requestedRemoteOwner: -1));
    }

    private static void NetworkValidationObservesOnlySelectedRemote()
    {
        True(NetworkValidationSelection.ShouldObserve(local: false, owner: 8, requestedRemoteOwner: 8));
        False(NetworkValidationSelection.ShouldObserve(local: false, owner: 3, requestedRemoteOwner: 8));
    }

    private static EndpointDetent Lower(double milliseconds = 200)
        => new(DetentDirection.Lower, milliseconds / 1000.0, 0);

    private static void ApproachingLowerDoesNotCount()
    {
        var detent = Lower();
        detent.Update(new EndpointDetentInput(0, 0.5, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(1, 0.0011, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Locked, detent.State);
        detent.Update(new EndpointDetentInput(1.1, 0, ThrottleCommand.Neutral));
        detent.Update(new EndpointDetentInput(1.1, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(1.2, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(1.2999, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, detent.State);
    }

    private static void SecondAttemptStartsAtZero()
    {
        var detent = Lower();
        detent.Update(new EndpointDetentInput(0, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(0.199, 0, ThrottleCommand.Neutral));
        detent.Update(new EndpointDetentInput(1, 0, ThrottleCommand.Decrease));
        Near(0, detent.ElapsedHoldSeconds);
        detent.Update(new EndpointDetentInput(1.1, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(1.199, 0, ThrottleCommand.Decrease));
        True(detent.IsHolding);
        detent.Update(new EndpointDetentInput(1.2, 0, ThrottleCommand.Decrease));
        True(detent.IsUnlocked);
    }

    private static void MovingAwayRelocks()
    {
        var detent = Lower();
        UnlockLower(detent);
        detent.Update(new EndpointDetentInput(1, 0.021, ThrottleCommand.Neutral));
        True(detent.IsLocked);
    }

    private static void ReverseTravelStaysUnlockedUntilClear()
    {
        var detent = new EndpointDetent(DetentDirection.Upper, 0.2, 0.9, 0.001, 0.02);
        detent.Update(new EndpointDetentInput(0, 0.9, ThrottleCommand.Increase));
        detent.Update(new EndpointDetentInput(0.1, 0.9, ThrottleCommand.Increase));
        detent.Update(new EndpointDetentInput(0.2, 0.9, ThrottleCommand.Increase));
        True(detent.IsUnlocked);
        detent.Update(new EndpointDetentInput(0.3, 0.95, ThrottleCommand.Decrease));
        True(detent.IsUnlocked);
        detent.Update(new EndpointDetentInput(0.4, 0.879, ThrottleCommand.Decrease));
        True(detent.IsLocked);
    }

    private static void UpperDetentUsesPresetBoundary()
    {
        var detent = new EndpointDetent(DetentDirection.Upper, 2, 0.9, 0.000001, 0.02);
        detent.Update(new EndpointDetentInput(0, 0.899998, ThrottleCommand.Increase));
        True(detent.IsLocked);
        detent.Update(new EndpointDetentInput(1, 0.9, ThrottleCommand.Increase));
        True(detent.IsHolding);
    }

    private static void ZeroDurationUnlocksImmediately()
    {
        var detent = Lower(0);
        detent.Update(new EndpointDetentInput(4, 0, ThrottleCommand.Decrease));
        True(detent.IsUnlocked);
    }

    private static void DisabledDetentIsTransparent()
    {
        var runtime = new DetentRuntime();
        runtime.Update(new DetentRuntimeInput(
            0,
            0,
            ThrottleCommand.Neutral,
            IdleEnabled: false,
            AfterburnerEnabled: false));
        True(runtime.IdleDetent.IsUnlocked);
    }

    private static void AutoHoverBypassRestartsPendingHold()
    {
        var runtime = new DetentRuntime(200, 200);
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease));

        var bypassed = runtime.Update(new DetentRuntimeInput(
            0.15,
            0.4,
            ThrottleCommand.Neutral,
            MasterEnabled: false));
        True(bypassed.IsBypassed);
        Equal(EndpointDetentState.Unlocked, bypassed.IdleState);

        var resumed = runtime.Update(new DetentRuntimeInput(1, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, resumed.IdleState);
        Near(0, resumed.IdleElapsedSeconds);
    }

    private static void LowFrequencyObserverGapCountsElapsedDwell()
    {
        var detent = Lower();
        detent.Update(new EndpointDetentInput(0, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(
            0.15,
            0,
            ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, detent.State);
        Near(0.15, detent.ElapsedHoldSeconds);
        detent.Update(new EndpointDetentInput(
            0.2,
            0,
            ThrottleCommand.Decrease));

        True(detent.IsUnlocked);
    }

    private static void ExplicitCancellationResetsPendingHolds()
    {
        var runtime = new DetentRuntime();
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease));

        runtime.CancelPendingHolds();
        var resumed = runtime.Update(new DetentRuntimeInput(1, 0, ThrottleCommand.Decrease));

        Equal(EndpointDetentState.Holding, resumed.IdleState);
        Near(0, resumed.IdleElapsedSeconds);
    }

    private static void InterruptedControlsCancelHold()
    {
        foreach (var interrupt in new Func<DetentRuntimeInput, DetentRuntimeInput>[]
        {
            input => input with { Paused = true },
            input => input with { AxisModifierHeld = true },
            input => input with { ControlsEnabled = false },
        })
        {
            var lower = new DetentRuntime();
            lower.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
            False(lower.Update(interrupt(new DetentRuntimeInput(1, 0, ThrottleCommand.Decrease))).IdleHeld);
            True(lower.IdleDetent.IsLocked);

            var upper = new DetentRuntime();
            upper.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
            False(upper.Update(interrupt(new DetentRuntimeInput(1, 1, ThrottleCommand.Increase))).AfterburnerHeld);
            True(upper.AfterburnerDetent.IsLocked);
        }
    }

    private static void AxisModifierPreservesUnlockedLatch()
    {
        var runtime = new DetentRuntime();
        UnlockRuntimeLower(runtime);
        var result = runtime.Update(new DetentRuntimeInput(
            0.3,
            0,
            ThrottleCommand.Increase,
            AxisModifierHeld: true));
        True(runtime.IdleDetent.IsUnlocked);
        False(result.IdleHeld);
    }

    private static void OppositeLowerCommandPassesGate()
    {
        var runtime = new DetentRuntime();
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        var snapshot = runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Increase));
        True(runtime.IdleDetent.IsLocked);
        False(snapshot.IdleHeld);
    }

    private static DetentRuntimeSnapshot ApplyBoundaryHold(
        double requestedThrottle,
        double simulatedThrottle,
        ThrottleCommand command,
        double idleBoundary,
        double afterburnerBoundary,
        double endpointEpsilon,
        bool enabled = true,
        bool relativeThrottleMode = true,
        SimulatedThrottleRange throttleRange = SimulatedThrottleRange.NegativeOneToOne,
        bool idleApplies = true,
        bool afterburnerApplies = true) =>
        new DetentRuntime(200, 200, endpointEpsilon, Math.Max(endpointEpsilon, 0.02), idleBoundary, afterburnerBoundary)
            .Update(new DetentRuntimeInput(0, requestedThrottle, command, enabled,
                idleApplies, afterburnerApplies, RelativeThrottleMode: relativeThrottleMode,
                SimulatedThrottle: simulatedThrottle, ThrottleRange: throttleRange));

    private static void LockedIdlePublishesInwardThrottle()
    {
        var result = ApplyBoundaryHold(
            0, -1, ThrottleCommand.Decrease,
            0, 0.9, 0.001,
            afterburnerApplies: false);
        Near(DetentRuntime.InwardOffset, result.EffectiveThrottle);
        True(result.IdleHeld);
        False(result.AfterburnerHeld);
    }

    private static void LockedAfterburnerPublishesInwardThrottle()
    {
        var result = ApplyBoundaryHold(
            0.91, 0.82, ThrottleCommand.Increase,
            0, 0.9, 0.001,
            idleApplies: false);
        Near(0.9 - DetentRuntime.InwardOffset, result.EffectiveThrottle);
        Near(((0.9 - DetentRuntime.InwardOffset) * 2) - 1, result.SimulatedThrottle);
        False(result.IdleHeld);
        True(result.AfterburnerHeld);
    }

    private static void NeutralEndpointDoesNotInitiateBoundaryHold()
    {
        var idle = ApplyBoundaryHold(
            0, -1, ThrottleCommand.Neutral,
            0, 0.9, 0.001,
            afterburnerApplies: false);
        Near(0, idle.EffectiveThrottle);
        False(idle.IsHeld);

        var afterburner = ApplyBoundaryHold(
            1, 1, ThrottleCommand.Neutral,
            0, 0.9, 0.001,
            idleApplies: false);
        Near(1, afterburner.EffectiveThrottle);
        False(afterburner.IsHeld);
    }

    private static void BoundaryOffsetIsPinnedForNetworkTransport()
    {
        Near(0.0001, DetentRuntime.InwardOffset);
        var idlePin = (Half)DetentRuntime.InwardOffset;
        var idleBits = (ushort)BitConverter.HalfToInt16Bits(idlePin);
        True((idleBits & 0x7c00) != 0);
        True((double)idlePin > 0);

        var afterburnerPin = (Half)(0.9 - DetentRuntime.InwardOffset);
        True((double)afterburnerPin < 0.9);
    }

    private static void NeutralMaintainsFloatRoundtrippedParkedHold()
    {
        var simulated = (float)SimulatedThrottleMapping.ToSimulated(
            DetentRuntime.InwardOffset,
            SimulatedThrottleRange.NegativeOneToOne);
        var requested = (float)SimulatedThrottleMapping.ToPublic(
            simulated,
            SimulatedThrottleRange.NegativeOneToOne);
        var result = ApplyBoundaryHold(
            requested, simulated, ThrottleCommand.Neutral,
            0, 0.9, 0.001,
            afterburnerApplies: false,
            throttleRange: SimulatedThrottleRange.NegativeOneToOne);

        True(result.IdleHeld);
        Near(DetentRuntime.InwardOffset, result.EffectiveThrottle);
    }

    private static void EarlyReleaseStaysBehindBoundary()
    {
        var runtime = new DetentRuntime(2000, 2000, 0.001, 0.02, 0, 0.9);
        runtime.Update(new DetentRuntimeInput(0, 0.91, ThrottleCommand.Increase, IdleEnabled: false));
        var snapshot = runtime.Update(new DetentRuntimeInput(
            0.5,
            0.9 - DetentRuntime.InwardOffset,
            ThrottleCommand.Neutral,
            IdleEnabled: false,
            SimulatedThrottle: 0.8));
        Equal(EndpointDetentState.Locked, snapshot.AfterburnerState);
        Near(0.9 - DetentRuntime.InwardOffset, snapshot.EffectiveThrottle);
        True(snapshot.AfterburnerHeld);
    }

    private static void NonnegativeAccumulatorFollowsBoundary()
    {
        var result = ApplyBoundaryHold(
            0.91, 0.91, ThrottleCommand.Increase,
            0, 0.9, 0.001,
            throttleRange: SimulatedThrottleRange.ZeroToOne,
            idleApplies: false);
        Near(0.9 - DetentRuntime.InwardOffset, result.SimulatedThrottle);
    }

    private static void AbsoluteThrottleBypassesBoundaryHold()
    {
        var result = ApplyBoundaryHold(
            0.95, 0.9, ThrottleCommand.Increase,
            0, 0.9, 0.001,
            relativeThrottleMode: false,
            idleApplies: false);
        Near(0.95, result.EffectiveThrottle);
        Near(0.9, result.SimulatedThrottle);
        False(result.AfterburnerHeld);
        False(result.IsHeld);
    }

    private static void RawButtonReleaseBecomesNeutral()
    {
        Equal(ThrottleCommand.Increase, ThrottleCommands.FromRawAxis(1));
        Equal(ThrottleCommand.Neutral, ThrottleCommands.FromRawAxis(0));
        Equal(ThrottleCommand.Decrease, ThrottleCommands.FromRawAxis(-1));
    }

    private static void ReverseTravelBypassesBoundaryHold()
    {
        var result = ApplyBoundaryHold(
            0.95, 0.9, ThrottleCommand.Decrease,
            0, 0.9, 0.001,
            idleApplies: false);
        Near(0.95, result.EffectiveThrottle);
        False(result.IsHeld);
    }

    private static void DisabledBoundaryHoldIsVanilla()
    {
        var result = ApplyBoundaryHold(
            0, -1, ThrottleCommand.Decrease,
            0, 0.9, 0.001,
            enabled: false);
        Near(0, result.EffectiveThrottle);
        Near(-1, result.SimulatedThrottle);
        False(result.IsHeld);
    }

    private static void LargeEpsilonPreservesSafeIdleRequest()
    {
        var result = ApplyBoundaryHold(
            0.03, -0.94, ThrottleCommand.Decrease,
            0, 0.9, 0.05,
            afterburnerApplies: false);
        Near(0.03, result.EffectiveThrottle);
        True(result.IdleHeld);
    }

    private static void RuntimeSnapshotGovernsIdleFlow()
    {
        var runtime = new DetentRuntime();
        var snapshot = runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, snapshot.IdleState);
        Near(0, snapshot.IdleElapsedSeconds);
        True(snapshot.IdleHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, snapshot.IdleState);
        Near(0.1, snapshot.IdleElapsedSeconds);
        True(snapshot.IdleHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.2, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Unlocked, snapshot.IdleState);
        Near(0, snapshot.IdleElapsedSeconds);
        False(snapshot.IdleHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.3, 0, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Unlocked, snapshot.IdleState);
        False(snapshot.IdleHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.4, 0.03, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Locked, snapshot.IdleState);
        False(snapshot.IdleHeld);
    }

    private static void RuntimeSnapshotGovernsAfterburnerFlow()
    {
        var runtime = new DetentRuntime();
        var snapshot = runtime.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Holding, snapshot.AfterburnerState);
        Near(0, snapshot.AfterburnerElapsedSeconds);
        True(snapshot.AfterburnerHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Holding, snapshot.AfterburnerState);
        Near(0.1, snapshot.AfterburnerElapsedSeconds);
        True(snapshot.AfterburnerHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.2, 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Unlocked, snapshot.AfterburnerState);
        Near(0, snapshot.AfterburnerElapsedSeconds);
        False(snapshot.AfterburnerHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.3, 1, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Unlocked, snapshot.AfterburnerState);
        False(snapshot.AfterburnerHeld);

        snapshot = runtime.Update(new DetentRuntimeInput(0.4, 0.8, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Locked, snapshot.AfterburnerState);
        False(snapshot.AfterburnerHeld);
    }

    private static void OutputMappingFollowsConfiguredMode()
    {
        Near(0, SimulatedThrottleMapping.ToPublic(-0.016, SimulatedThrottleRange.ZeroToOne));
        Near(0.492, SimulatedThrottleMapping.ToPublic(-0.016, SimulatedThrottleRange.NegativeOneToOne));
        Near(0, SimulatedThrottleMapping.ToSimulated(0, SimulatedThrottleRange.ZeroToOne));
        Near(-1, SimulatedThrottleMapping.ToSimulated(0, SimulatedThrottleRange.NegativeOneToOne));
    }

    private static void SensitivityScalesObservedVanillaMovement()
    {
        Near(-0.032, RelativeThrottleSensitivity.Apply(0, -0.016, -1, 0.016, 2, enabled: true));
        Near(0.908, RelativeThrottleSensitivity.Apply(0.9, 0.916, 1, 0.016, 0.5, enabled: true));
        Near(1, RelativeThrottleSensitivity.Apply(0.99, 1, 1, 0.016, 4, enabled: true));
        Near(-1, RelativeThrottleSensitivity.Apply(-0.99, -1, -1, 0.016, 4, enabled: true));
        Near(-0.016, RelativeThrottleSensitivity.Apply(0, -0.016, -1, 0.016, 1, enabled: true));
    }

    private static void UnexpectedThrottleWriteRebasesSensitivity()
    {
        Near(0.7, RelativeThrottleSensitivity.Apply(0.4, 0.7, 1, 0.016, 4, enabled: true));
    }

    private static void ForeignThrottleWriterYieldsOnlyWhileActive()
    {
        False(ThrottleOutputOwnership.IsForeignControlActive(
            foreignThrottlePatchPresent: false,
            publicThrottle: 1,
            simulatedThrottle: 0,
            SimulatedThrottleRange.NegativeOneToOne));
        False(ThrottleOutputOwnership.IsForeignControlActive(
            foreignThrottlePatchPresent: true,
            publicThrottle: 0.5,
            simulatedThrottle: 0,
            SimulatedThrottleRange.NegativeOneToOne));
        False(ThrottleOutputOwnership.IsForeignControlActive(
            foreignThrottlePatchPresent: true,
            publicThrottle: 0,
            simulatedThrottle: -0.4,
            SimulatedThrottleRange.ZeroToOne));
        False(ThrottleOutputOwnership.IsForeignControlActive(
            foreignThrottlePatchPresent: true,
            publicThrottle: 0.5009,
            simulatedThrottle: 0,
            SimulatedThrottleRange.NegativeOneToOne));
        True(ThrottleOutputOwnership.IsForeignControlActive(
            foreignThrottlePatchPresent: true,
            publicThrottle: 0.5011,
            simulatedThrottle: 0,
            SimulatedThrottleRange.NegativeOneToOne));
    }

    private static void ExternalIntegratorOwnsSensitivity()
    {
        True(RelativeThrottleSensitivity.ShouldApply(
            enabled: true,
            relativeThrottleMode: true,
            detentedAircraft: true,
            controlsEnabled: true,
            paused: false,
            axisModifierHeld: false,
            externalIntegratorActive: false,
            hasPreviousValue: true));
        False(RelativeThrottleSensitivity.ShouldApply(
            enabled: true,
            relativeThrottleMode: true,
            detentedAircraft: true,
            controlsEnabled: true,
            paused: false,
            axisModifierHeld: false,
            externalIntegratorActive: true,
            hasPreviousValue: true));
    }

    private static void NonDetentAircraftBypassesSensitivity()
    {
        False(RelativeThrottleSensitivity.ShouldApply(
            enabled: true,
            relativeThrottleMode: true,
            detentedAircraft: false,
            controlsEnabled: true,
            paused: false,
            axisModifierHeld: false,
            externalIntegratorActive: false,
            hasPreviousValue: true));
    }

    private static void IndicatorHidesWhenBoundaryHoldBypasses()
    {
        var runtime = new DetentRuntimeSnapshot(
            IsBypassed: false,
            EndpointDetentState.Holding,
            IdleElapsedSeconds: 0.1,
            EndpointDetentState.Locked,
            AfterburnerElapsedSeconds: 0);
        var indicator = DetentIndicator.FromEndpoint(runtime, 200, 200, enabled: true);

        False(indicator.Visible);
    }

    private static void IndicatorShowsIdleLockProgress()
    {
        var runtime = new DetentRuntimeSnapshot(
            IsBypassed: false,
            EndpointDetentState.Holding,
            IdleElapsedSeconds: 0.1,
            EndpointDetentState.Locked,
            AfterburnerElapsedSeconds: 0,
            0.0001, -0.9998, IdleHeld: true);
        var indicator = DetentIndicator.FromEndpoint(runtime, 200, 200, enabled: true);

        True(indicator.Visible);
        Equal("IDLE HOLD 50%", indicator.ToString());
    }

    private static void IndicatorShowsAfterburnerLock()
    {
        var runtime = new DetentRuntimeSnapshot(
            IsBypassed: false,
            EndpointDetentState.Locked,
            IdleElapsedSeconds: 0,
            EndpointDetentState.Locked,
            AfterburnerElapsedSeconds: 0,
            0.8999, 0.7998, AfterburnerHeld: true);
        var indicator = DetentIndicator.FromEndpoint(runtime, 200, 200, enabled: true);

        True(indicator.Visible);
        Equal("AB LOCK", indicator.ToString());
    }

    private static void IndicatorTextIsEmptyWhileHidden()
    {
        Equal(string.Empty, default(DetentIndicator).ToString());
    }

    private static void ReadinessNamesWhatIsMissing()
    {
        foreach (var (input, expected) in new[]
        {
            (ReadyFlight with { MasterEnabled = false }, "OFF - Mod disabled"),
            (ReadyFlight with { ThrottleInput = ThrottleInputState.Unobserved }, "WAITING - Press a throttle key"),
            (ReadyFlight with { ThrottleInput = ThrottleInputState.Absolute }, "NOT APPLICABLE - Absolute throttle axis"),
            (ReadyFlight with { ThrottleObserver = ThrottleObserverState.Starting }, "WAITING - Mod is starting"),
            (ReadyFlight with { ThrottleObserver = ThrottleObserverState.Unavailable }, "NO - Throttle observer unavailable"),
            (ReadyFlight with { Confirmed = new EndpointDetents(false, true) }, "CAUTION - Systems not confirmed"),
            (ReadyFlight with { HasPlayerAircraft = false }, "WAITING - Start or resume a flight"),
            (ReadyFlight with { Expected = default(EndpointDetents), Confirmed = default }, "NOT APPLICABLE - No matching capability"),
        })
        {
            Equal(expected, RuntimeReadinessPolicy.Evaluate(input));
        }
    }

    private static void ReadinessNamesUnsupportedBeforeThrottleMode()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight with { AirframeSupported = false, ThrottleInput = ThrottleInputState.Absolute });
        Equal("UNSUPPORTED - Not in preset", result);
    }

    private static void ReadinessNamesCollectiveBeforeThrottleMode()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight with { IsCollective = true, ThrottleInput = ThrottleInputState.Absolute });
        Equal("NOT APPLICABLE - Collective aircraft", result);
    }

    private static void ReadinessIgnoresAbsentNonApplicableSystem()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight with
        {
            Expected = new EndpointDetents(false, true),
            Confirmed = new EndpointDetents(false, true),
        });
        Equal("Detected afterburner", result);
    }

    private static void ReadinessBecomesLikelyAfterInput()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight);
        Equal("Detected airbrake and afterburner", result);
    }

    private static void ReadinessNamesOnlyEnabledDetent()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight with { Enabled = new EndpointDetents(true, false) });
        Equal("Detected airbrake", result);
    }

    private static void ReadinessReportsPrfDetentOwnership()
    {
        Equal("NOT APPLICABLE - Airbrake and afterburner (PauelsRandomFixes)", RuntimeReadinessPolicy.Evaluate(ReadyFlight with
        {
            Yielded = new EndpointDetents(Idle: true, Afterburner: true),
        }));
        Equal("Detected airbrake | Afterburner (PauelsRandomFixes)", RuntimeReadinessPolicy.Evaluate(ReadyFlight with
        {
            Yielded = new EndpointDetents(Idle: false, Afterburner: true),
        }));
        Equal("Airbrake and afterburner (PauelsRandomFixes) | Custom detents enabled", RuntimeReadinessPolicy.Evaluate(ReadyFlight with
        {
            Yielded = new EndpointDetents(Idle: true, Afterburner: true),
            CustomDetents = CustomDetentState.Enabled,
        }));
    }

    private static void AirframePresetAllowlistIsPinned()
    {
        var expected = new (string Id, string Name, bool Collective, AirbrakePath AirbrakePath, bool Afterburner, float? IdleBoundary, int? Nozzles, float? AbStart, float? AbEnd)[]
        {
            ("1509_palafighter1", "KR-33 Agni", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
            ("AttackHelo1", "SAH-46 Chicane", true, AirbrakePath.None, false, null, null, null, null),
            ("Aryx_CargoPlane1", "MC-260 Chimera", false, AirbrakePath.Split, false, 0f, null, null, null),
            ("Aryx_F16M_KingViper", "F-16M King Viper", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
            ("Aryx_F22E_StrikeRaptor", "F-22E Strike Raptor", false, AirbrakePath.Component, true, 0f, 2, 0.95f, 1f),
            ("Aryx_Interceptor1", "FS-41 Eclipse", false, AirbrakePath.Component, true, 0f, 2, 0.9f, 1f),
            ("Aryx_LightFighter1", "F-99 Shrike", false, AirbrakePath.Component, true, 0f, 2, 0.9f, 1f),
            ("Aryx_PropAttacker1", "OA-27 Cavalier", false, AirbrakePath.Split, false, 0f, null, null, null),
            ("baanish_centurion", "MRB-100 Centurion", false, AirbrakePath.Split, false, 0f, null, null, null),
            ("baanish_icarus", "F-204 Icarus II", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
            ("CAS1", "A-19 Brawler", false, AirbrakePath.Split, false, 0f, null, null, null),
            ("COIN", "CI-22 Cricket", false, AirbrakePath.None, false, null, null, null, null),
            ("Darkreach", "SFB-81 Darkreach", false, AirbrakePath.Split, false, 0f, null, null, null),
            ("EW1", "EW-25 Medusa", false, AirbrakePath.None, false, null, null, null, null),
            ("FastBomber1", "Alkyon AB-4", false, AirbrakePath.Split, true, 0f, 4, 0.9f, 1f),
            ("Multirole1", "KR-67 Ifrit", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
            ("P_Trisurface1", "FS-3 Ternion", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
            ("PB22Trident", "PB-22 Trident", false, AirbrakePath.Split, true, 0f, 2, 0.9f, 1f),
            ("QuadVTOL1", "VL-49 Tarantula", true, AirbrakePath.None, false, null, null, null, null),
            ("Fighter1", "FS-12 Revoker", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
            ("SmallFighter1", "FS-20 Vortex", false, AirbrakePath.Component, true, 0f, 1, 0.9f, 1f),
            ("trainer", "T/A-30 Compass", false, AirbrakePath.Component, false, 0f, null, null, null),
            ("UtilityHelo1", "UH-90 Ibis", true, AirbrakePath.None, false, null, null, null, null),
            ("VTOLTrainer1", "VT-7 Vagrant", false, AirbrakePath.Component, false, 0f, null, null, null),
        };

        Equal(expected.Length, AirframePresetCatalog.All.Count);
        foreach (var row in expected)
        {
            True(AirframePresetCatalog.TryGet(row.Id, out var preset));
            Equal(row.Id, preset.Id);
            Equal(row.Name, preset.DisplayName);
            Equal(row.Collective, preset.Collective);
            Equal(row.AirbrakePath, preset.AirbrakePath);
            Equal(row.Afterburner, preset.HasAfterburner);
            Equal(row.IdleBoundary, preset.IdleAirbrakeBoundary);
            Equal(row.Nozzles, preset.AfterburnerNozzleCount);
            Equal(row.AbStart, preset.AfterburnerStart);
            Equal(row.AbEnd, preset.AfterburnerEnd);
        }
    }

    private static void SensitivityScopeIsLimitedToDetentedAircraft()
    {
        var detentedIds = new[]
        {
            "CAS1", "Darkreach", "FastBomber1", "Multirole1",
            "Fighter1", "SmallFighter1", "trainer", "VTOLTrainer1",
            "Aryx_CargoPlane1", "Aryx_F16M_KingViper", "Aryx_Interceptor1",
            "Aryx_LightFighter1", "Aryx_PropAttacker1", "P_Trisurface1",
            "Aryx_F22E_StrikeRaptor",
            "1509_palafighter1",
            "baanish_centurion", "baanish_icarus", "PB22Trident",
        };
        foreach (var id in detentedIds)
        {
            True(AirframePresetCatalog.TryGet(id, out var preset));
            True(AirframePresetCatalog.AllowsNonCollectiveDetents(preset, runtimeCollective: false) &&
                (preset.HasAirbrake || preset.HasAfterburner));
        }

        foreach (var id in new[] { "COIN", "EW1", "AttackHelo1", "UtilityHelo1", "QuadVTOL1" })
        {
            True(AirframePresetCatalog.TryGet(id, out var preset));
            False(AirframePresetCatalog.AllowsNonCollectiveDetents(preset, runtimeCollective: false) &&
                (preset.HasAirbrake || preset.HasAfterburner));
        }

        Equal<float?>(null, AfterburnerCompatibility.InferDetentBoundary(0.9f, Array.Empty<AfterburnerRangeSample[]>()));
    }

    private static void AllAfterburnerNozzlesMustMatch()
    {
        True(AirframePresetCatalog.TryGet("Multirole1", out var ifrit));
        var nozzles = new[]
        {
            NozzleWithRange(0.9f, 1f),
            NozzleWithRange(0.9f, 1f),
        };

        True(AfterburnerCompatibility.TryAggregatePinnedRanges(ifrit, nozzles, out var start, out var end));
        Near(0.9, start);
        Near(1, end);

        nozzles[1] = NozzleWithRange(0.85f, 1f);
        False(AfterburnerCompatibility.TryAggregatePinnedRanges(ifrit, nozzles, out _, out _));
    }

    private static void CustomPresetIsExactFailOpenFallback()
    {
        var custom = CustomAirframe(
            "Test_CustomJet",
            AirbrakePath.Component,
            hasAfterburner: true,
            nozzleCount: 2,
            afterburnerStart: 0.82f);

        True(AirframePresetCatalog.TryGet("Test_CustomJet", custom, out var resolved));
        Equal("Test_CustomJet", resolved.Id);
        Equal(AirbrakePath.Component, resolved.AirbrakePath);
        Equal(2, resolved.AfterburnerNozzleCount);
        Equal(0.82f, resolved.AfterburnerStart);
        False(AirframePresetCatalog.TryGet("Test_CustomJet_2", custom, out _));
        True(custom.AllowsGaugeDetection("Test_CustomJet_2"));

        var collision = CustomAirframe(
            "MULTIROLE1",
            AirbrakePath.Component,
            hasAfterburner: true,
            nozzleCount: 1,
            afterburnerStart: 0.8f);
        True(AirframePresetCatalog.TryGet("Multirole1", collision, out var ifrit));
        Equal("KR-67 Ifrit", ifrit.DisplayName);
        Equal(AirbrakePath.Split, ifrit.AirbrakePath);
        Equal(2, ifrit.AfterburnerNozzleCount);

        var invalid = CustomAirframe(
            "BrokenJet",
            AirbrakePath.None,
            hasAfterburner: true,
            nozzleCount: 0,
            afterburnerStart: 1f);
        False(AirframePresetCatalog.TryGet("BrokenJet", invalid, out _));

        var invalidRange = CustomAirframe("BrokenJet", AirbrakePath.None, hasAfterburner: true, afterburnerStart: 1f);
        False(AirframePresetCatalog.TryGet("BrokenJet", invalidRange, out _));
        False(invalidRange.AllowsGaugeDetection("BrokenJet"));

        var dryOnly = CustomAirframe("Test_CustomJet", AirbrakePath.None, hasAfterburner: false, dryDetents: "67");
        False(AirframePresetCatalog.TryGet("Test_CustomJet", dryOnly, out _));
        True(dryOnly.AllowsGaugeDetection("Test_CustomJet"));
        var optedOut = CustomAirframe("Test_CustomJet", AirbrakePath.None, hasAfterburner: false,
            dryDetents: "67", detectEndpoints: false);
        False(optedOut.AllowsGaugeDetection("Test_CustomJet"));
    }

    private static void CustomDryDetentPercentagesAreValidated()
    {
        var custom = CustomAirframe(
            "Test_CustomJet",
            AirbrakePath.None,
            hasAfterburner: false,
            dryDetents: "67, 82.5,67");
        True(custom.TryGetDryDetentFractions(out var fractions));
        Equal(2, fractions.Length);
        Near(0.67, fractions[0]);
        Near(0.825, fractions[1]);

        False(CustomAirframe("Test", AirbrakePath.None, false, dryDetents: "67,nope")
            .TryGetDryDetentFractions(out _));
        False(CustomAirframe("Test", AirbrakePath.None, false, dryDetents: "0")
            .TryGetDryDetentFractions(out _));
        False(CustomAirframe("Test", AirbrakePath.None, false, dryDetents: "100")
            .TryGetDryDetentFractions(out _));
        False(CustomAirframe("Test", AirbrakePath.None, false, dryDetents: "10,20,30,40,50,60,70,80,90")
            .TryGetDryDetentFractions(out _));
    }

    private static void DetectedAircraftProfilesRoundTripIndependently()
    {
        var catalog = new DetectedAircraftCatalog(string.Empty);
        True(catalog.Register("aryx.f16m", "F-16M Viper"));
        True(catalog.Register("blueprinter.ternion", "FS-3 Ternion / Prototype"));

        var restored = new DetectedAircraftCatalog(catalog.Serialize());

        Equal(2, restored.All.Count);
        Equal("F-16M Viper", restored.DisplayNameFor("ARYX.F16M"));
        Equal("FS-3 Ternion / Prototype", restored.DisplayNameFor("blueprinter.ternion"));
    }

    private static void DetectedAircraftIdentityUpdatesWithoutDuplicates()
    {
        var catalog = new DetectedAircraftCatalog(string.Empty);
        True(catalog.Register("aryx.f99", "F-99"));
        True(catalog.Register("ARYX.F99", "F-99 Shrike"));
        False(catalog.Register("aryx.f99", "F-99 Shrike"));

        Equal(1, catalog.All.Count);
        Equal("F-99 Shrike", catalog.DisplayNameFor("aryx.f99"));
    }

    private static void MalformedDetectedAircraftRecordsAreIgnored()
    {
        var catalog = new DetectedAircraftCatalog("broken;%=bad;valid=Valid%20Aircraft;=missing-id");

        Equal(1, catalog.All.Count);
        True(catalog.Contains("valid"));
        Equal("Valid Aircraft", catalog.DisplayNameFor("valid"));
    }

    private static void InteriorDetentHoldsInBothDirections()
    {
        var upward = new InteriorDetentRuntime(new[] { 0.67 }, 0, 0.9, 200, 0.001, 0.02);
        upward.Update(InteriorInput(0, 0.59, ThrottleCommand.Neutral));
        var heldUp = upward.Update(InteriorInput(0.01, 0.61, ThrottleCommand.Increase));
        True(heldUp.IsHeld);
        Near(0.603 - DetentRuntime.InwardOffset, heldUp.EffectiveThrottle);
        Near((heldUp.EffectiveThrottle * 2) - 1, heldUp.SimulatedThrottle);
        Near(67, heldUp.DryPercent);

        var downward = new InteriorDetentRuntime(new[] { 0.67 }, 0, 0.9, 200, 0.001, 0.02);
        downward.Update(InteriorInput(0, 0.62, ThrottleCommand.Neutral));
        var heldDown = downward.Update(InteriorInput(
            0.01,
            0.59,
            ThrottleCommand.Decrease,
            SimulatedThrottleRange.ZeroToOne));
        True(heldDown.IsHeld);
        Near(0.603 + DetentRuntime.InwardOffset, heldDown.EffectiveThrottle);
        Near(heldDown.EffectiveThrottle, heldDown.SimulatedThrottle);
    }

    private static void InteriorDetentFollowsCockpitPercentageRange()
    {
        var runtime = new InteriorDetentRuntime(
            new[] { 0.67 },
            0.05,
            0.95,
            200,
            0.001,
            0.02);
        runtime.Update(InteriorInput(0, 0.64, ThrottleCommand.Neutral));

        var held = runtime.Update(InteriorInput(0.01, 0.67, ThrottleCommand.Increase));

        True(held.IsHeld);
        Near(0.653 - DetentRuntime.InwardOffset, held.EffectiveThrottle);
        Near(67, held.DryPercent);
    }

    private static void InteriorDetentDoesNotSnapAndCatchesFirstCrossing()
    {
        var above = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        above.Update(InteriorInput(0, 0.75, ThrottleCommand.Neutral));
        False(above.Update(InteriorInput(0.01, 0.76, ThrottleCommand.Increase)).IsHeld);

        var multiple = new InteriorDetentRuntime(new[] { 0.4, 0.67, 0.8 }, 0, 1, 200, 0.001, 0.02);
        multiple.Update(InteriorInput(0, 0.3, ThrottleCommand.Neutral));
        var first = multiple.Update(InteriorInput(0.01, 0.9, ThrottleCommand.Increase));
        True(first.IsHeld);
        Near(0.4 - DetentRuntime.InwardOffset, first.EffectiveThrottle);
        Near(40, first.DryPercent);
    }

    private static void InteriorDetentRequiresContinuousHold()
    {
        var runtime = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        runtime.Update(InteriorInput(0, 0.65, ThrottleCommand.Neutral));
        var first = runtime.Update(InteriorInput(0.01, 0.69, ThrottleCommand.Increase));
        True(first.IsHeld);
        var parked = first.EffectiveThrottle;

        False(runtime.Update(InteriorInput(0.11, parked, ThrottleCommand.Neutral)).IsHeld);
        var restarted = runtime.Update(InteriorInput(0.12, 0.69, ThrottleCommand.Increase));
        True(restarted.IsHeld);
        Near(0, restarted.ElapsedHoldSeconds);
        True(runtime.Update(InteriorInput(0.22, 0.69, ThrottleCommand.Increase)).IsHeld);
        True(runtime.Update(InteriorInput(0.319, 0.69, ThrottleCommand.Increase)).IsHeld);
        False(runtime.Update(InteriorInput(0.32, 0.69, ThrottleCommand.Increase)).IsHeld);

        // Slow frames still count toward the dwell, as endpoint detents do.
        var slow = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        slow.Update(InteriorInput(0, 0.65, ThrottleCommand.Neutral));
        slow.Update(InteriorInput(0.01, 0.69, ThrottleCommand.Increase));
        var afterSlowFrame = slow.Update(InteriorInput(0.135, 0.69, ThrottleCommand.Increase));
        True(afterSlowFrame.IsHeld);
        Near(0.125, afterSlowFrame.ElapsedHoldSeconds);
        False(slow.Update(InteriorInput(0.26, 0.69, ThrottleCommand.Increase)).IsHeld);
    }

    private static void RepeatedNeutralPreservesInteriorApproachSide()
    {
        var upward = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        upward.Update(InteriorInput(0, 0.65, ThrottleCommand.Neutral));
        var upperHold = upward.Update(InteriorInput(0.01, 0.69, ThrottleCommand.Increase));
        True(upperHold.IsHeld);
        False(upward.Update(InteriorInput(0.02, upperHold.EffectiveThrottle, ThrottleCommand.Neutral)).IsHeld);
        False(upward.Update(InteriorInput(0.03, upperHold.EffectiveThrottle, ThrottleCommand.Neutral)).IsHeld);
        var decreased = upward.Update(InteriorInput(0.04, 0.64, ThrottleCommand.Decrease));
        False(decreased.IsHeld);
        Near(0.64, decreased.EffectiveThrottle);

        var downward = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        downward.Update(InteriorInput(0, 0.69, ThrottleCommand.Neutral));
        var lowerHold = downward.Update(InteriorInput(0.01, 0.65, ThrottleCommand.Decrease));
        True(lowerHold.IsHeld);
        False(downward.Update(InteriorInput(0.02, lowerHold.EffectiveThrottle, ThrottleCommand.Neutral)).IsHeld);
        False(downward.Update(InteriorInput(0.03, lowerHold.EffectiveThrottle, ThrottleCommand.Neutral)).IsHeld);
        var increased = downward.Update(InteriorInput(0.04, 0.70, ThrottleCommand.Increase));
        False(increased.IsHeld);
        Near(0.70, increased.EffectiveThrottle);
    }

    private static void NearbyInteriorDetentsUnlockIndependently()
    {
        var runtime = new InteriorDetentRuntime(new[] { 0.67, 0.68 }, 0, 1, 10, 0.001, 0.02);
        runtime.Update(InteriorInput(0, 0.66, ThrottleCommand.Neutral));
        True(runtime.Update(InteriorInput(0.01, 0.675, ThrottleCommand.Increase)).IsHeld);
        False(runtime.Update(InteriorInput(0.02, 0.675, ThrottleCommand.Increase)).IsHeld);

        var second = runtime.Update(InteriorInput(0.03, 0.69, ThrottleCommand.Increase));
        True(second.IsHeld);
        Near(68, second.DryPercent);
    }

    private static void ReleasedInteriorDetentCatchesNextStop()
    {
        var upward = new InteriorDetentRuntime(new[] { 0.50, 0.51 }, 0, 1, 10, 0.001, 0.02);
        upward.Update(InteriorInput(0, 0.49, ThrottleCommand.Neutral));
        True(upward.Update(InteriorInput(0.0167, 0.506667, ThrottleCommand.Increase)).IsHeld);
        var nextUp = upward.Update(InteriorInput(0.0334, 0.516567, ThrottleCommand.Increase));
        True(nextUp.IsHeld);
        Near(51, nextUp.DryPercent);
        Near(0.51 - DetentRuntime.InwardOffset, nextUp.EffectiveThrottle);

        var downward = new InteriorDetentRuntime(new[] { 0.50, 0.51 }, 0, 1, 10, 0.001, 0.02);
        downward.Update(InteriorInput(0, 0.52, ThrottleCommand.Neutral));
        True(downward.Update(InteriorInput(0.0167, 0.503333, ThrottleCommand.Decrease)).IsHeld);
        var nextDown = downward.Update(InteriorInput(0.0334, 0.493433, ThrottleCommand.Decrease));
        True(nextDown.IsHeld);
        Near(50, nextDown.DryPercent);
        Near(0.50 + DetentRuntime.InwardOffset, nextDown.EffectiveThrottle);
    }

    private static void ChainedInteriorHoldRearmsEarlierStop()
    {
        foreach (var releaseSecond in new[] { true, false })
        {
            var runtime = new InteriorDetentRuntime(new[] { 0.50, 0.53 }, 0, 1, 10, 0.001, 0.02);
            runtime.Update(InteriorInput(0, 0.49, ThrottleCommand.Neutral));
            True(runtime.Update(InteriorInput(0.01, 0.51, ThrottleCommand.Increase)).IsHeld);
            var chained = runtime.Update(InteriorInput(0.02, 0.54, ThrottleCommand.Increase));
            True(chained.IsHeld);
            Near(53, chained.DryPercent);
            if (releaseSecond)
            {
                False(runtime.Update(InteriorInput(0.03, 0.54, ThrottleCommand.Increase)).IsHeld);
            }

            False(runtime.Update(InteriorInput(0.04, 0.515, ThrottleCommand.Decrease)).IsHeld);
            False(runtime.Update(InteriorInput(0.05, 0.51, ThrottleCommand.Decrease)).IsHeld);
            var back = runtime.Update(InteriorInput(0.06, 0.49, ThrottleCommand.Decrease));
            True(back.IsHeld);
            Near(50, back.DryPercent);
        }
    }

    private static void InteriorDetentParksInsideDryRange()
    {
        var nearAfterburner = new InteriorDetentRuntime(new[] { 0.99995 }, 0, 0.9, 200, 0.001, 0.02);
        nearAfterburner.Update(InteriorInput(0, 0.905, ThrottleCommand.Neutral));
        var belowBurner = nearAfterburner.Update(InteriorInput(0.01, 0.88, ThrottleCommand.Decrease));
        True(belowBurner.IsHeld);
        True(belowBurner.EffectiveThrottle < 0.9);

        var nearIdle = new InteriorDetentRuntime(new[] { 0.00005 }, 0.05, 0.95, 200, 0.001, 0.02);
        nearIdle.Update(InteriorInput(0, 0.04, ThrottleCommand.Neutral));
        var aboveIdle = nearIdle.Update(InteriorInput(0.01, 0.06, ThrottleCommand.Increase));
        True(aboveIdle.IsHeld);
        True(aboveIdle.EffectiveThrottle > 0.05);
    }

    private static void InteriorDetentInterruptionClearsCrossingHistory()
    {
        var runtime = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        runtime.Update(InteriorInput(0, 0.65, ThrottleCommand.Neutral));
        True(runtime.Update(InteriorInput(0.01, 0.69, ThrottleCommand.Increase)).IsHeld);
        runtime.Reset();
        False(runtime.Update(InteriorInput(0.02, 0.8, ThrottleCommand.Increase)).IsHeld);

        var bypassed = runtime.Update(new DetentRuntimeInput(
            0.03,
            0.6,
            ThrottleCommand.Decrease,
            AxisModifierHeld: true,
            SimulatedThrottle: 0.6));
        False(bypassed.IsHeld);
        False(runtime.Update(InteriorInput(0.04, 0.59, ThrottleCommand.Decrease)).IsHeld);
    }

    private static void InteriorDetentReconfigureUpdatesThresholds()
    {
        var crossing = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        crossing.Update(InteriorInput(0, 0.66, ThrottleCommand.Neutral));
        crossing.Reconfigure(crossingEpsilon: 0.02, resetHysteresis: 0.05);
        False(crossing.Update(InteriorInput(0.01, 0.68, ThrottleCommand.Increase)).IsHeld);
        True(crossing.Update(InteriorInput(0.02, 0.70, ThrottleCommand.Increase)).IsHeld);

        var relock = new InteriorDetentRuntime(new[] { 0.67 }, 0, 1, 200, 0.001, 0.02);
        relock.Update(InteriorInput(0, 0.66, ThrottleCommand.Neutral));
        True(relock.Update(InteriorInput(0.01, 0.68, ThrottleCommand.Increase)).IsHeld);
        True(relock.Update(InteriorInput(0.11, 0.68, ThrottleCommand.Increase)).IsHeld);
        False(relock.Update(InteriorInput(0.21, 0.68, ThrottleCommand.Increase)).IsHeld);
        relock.Reconfigure(crossingEpsilon: 0.001, resetHysteresis: 0.10);
        False(relock.Update(InteriorInput(0.22, 0.72, ThrottleCommand.Increase)).IsHeld);
        False(relock.Update(InteriorInput(0.23, 0.66, ThrottleCommand.Decrease)).IsHeld);
        relock.Update(InteriorInput(0.24, 0.80, ThrottleCommand.Neutral));
        True(relock.Update(InteriorInput(0.25, 0.66, ThrottleCommand.Decrease)).IsHeld);
    }

    private static void InteriorDetentPrecedesEndpointHold()
    {
        var interior = new InteriorDetentRuntime(new[] { 0.99 }, 0, 0.9, 200, 0.001, 0.02);
        var endpoints = new DetentRuntime(200, 200, 0.001, 0.02, 0, 0.9);
        interior.Update(InteriorInput(0, 0.88, ThrottleCommand.Neutral));
        endpoints.Update(new DetentRuntimeInput(
            0, 0.88, ThrottleCommand.Neutral, IdleEnabled: false));

        var first = interior.Update(InteriorInput(0.01, 0.905, ThrottleCommand.Increase));
        True(first.IsHeld);
        var whileInteriorHeld = endpoints.Update(new DetentRuntimeInput(
            0.01,
            first.EffectiveThrottle,
            ThrottleCommand.Increase,
            IdleEnabled: false,
            SuspendState: first.IsHeld));
        Equal(EndpointDetentState.Locked, whileInteriorHeld.AfterburnerState);

        True(interior.Update(InteriorInput(0.11, 0.905, ThrottleCommand.Increase)).IsHeld);
        var released = interior.Update(InteriorInput(0.21, 0.905, ThrottleCommand.Increase));
        False(released.IsHeld);
        var endpoint = endpoints.Update(new DetentRuntimeInput(
            0.21,
            released.EffectiveThrottle,
            ThrottleCommand.Increase,
            MasterEnabled: true,
            IdleEnabled: false));
        Equal(EndpointDetentState.Holding, endpoint.AfterburnerState);

        var unlockedEndpoints = new DetentRuntime(200, 200, 0.001, 0.02, 0, 0.9);
        unlockedEndpoints.Update(new DetentRuntimeInput(0, 0.905, ThrottleCommand.Increase, IdleEnabled: false));
        unlockedEndpoints.Update(new DetentRuntimeInput(0.2, 0.905, ThrottleCommand.Increase, IdleEnabled: false));
        Equal(EndpointDetentState.Unlocked, unlockedEndpoints.Snapshot.AfterburnerState);
        var suspended = unlockedEndpoints.Update(new DetentRuntimeInput(
            0.3,
            0.8995,
            ThrottleCommand.Increase,
            IdleEnabled: false,
            SuspendState: true));
        Equal(EndpointDetentState.Unlocked, suspended.AfterburnerState);
    }

    private static void CustomDetentReadinessAndHudAreExplicit()
    {
        var runtime = new InteriorDetentSnapshot(
            IsHeld: true,
            EndpointDetentState.Holding,
            ElapsedHoldSeconds: 0.1,
            DryPercent: 67,
            EffectiveThrottle: 0.67,
            SimulatedThrottle: 0.34);
        var indicator = DetentIndicator.FromInterior(runtime, 200, enabled: true);
        Equal("67% HOLD 50%", indicator.ToString());

        var locked = new InteriorDetentSnapshot(
            IsHeld: true,
            EndpointDetentState.Locked,
            ElapsedHoldSeconds: 0,
            DryPercent: 82.5,
            EffectiveThrottle: 0.825,
            SimulatedThrottle: 0.65);
        Equal("82.5% LOCK", DetentIndicator.FromInterior(locked, 200, enabled: true).ToString());

        var customOnly = ReadyFlight with
        {
            Enabled = default,
            Expected = null,
            Confirmed = default,
            CustomDetents = CustomDetentState.Enabled,
        };
        Equal("Custom detents enabled", RuntimeReadinessPolicy.Evaluate(customOnly));
        Equal("Detected airbrake | Custom detents enabled", RuntimeReadinessPolicy.Evaluate(customOnly with
        {
            Enabled = new EndpointDetents(true, false),
            Expected = new EndpointDetents(true, false),
            Confirmed = new EndpointDetents(true, false),
        }));
        Equal("CAUTION - Custom detent range unavailable", RuntimeReadinessPolicy.Evaluate(customOnly with
        {
            CustomDetents = CustomDetentState.RangeUnavailable,
        }));
    }

    private static CustomAirframeConfig CustomAirframe(
        string id,
        AirbrakePath airbrakePath,
        bool hasAfterburner,
        int nozzleCount = 1,
        float afterburnerStart = 0.9f,
        string dryDetents = "",
        bool detectEndpoints = true) =>
        new(
            Enabled: true,
            id,
            airbrakePath,
            hasAfterburner,
            nozzleCount,
            afterburnerStart,
            AfterburnerEnd: 1f,
            dryDetents,
            DryDetentHoldMilliseconds: 200,
            DetectEndpoints: detectEndpoints);

    private static DetentRuntimeInput InteriorInput(
        double time,
        double throttle,
        ThrottleCommand command,
        SimulatedThrottleRange range = SimulatedThrottleRange.NegativeOneToOne) =>
        new(time, throttle, command, SimulatedThrottle: SimulatedThrottleMapping.ToSimulated(throttle, range),
            ThrottleRange: range);

    private static void ModdedAfterburnerNozzleCountsArePinned()
    {
        var expectedCounts = new (string Id, int Count, float Start, float Boundary)[]
        {
            ("Aryx_F22E_StrikeRaptor", 2, 0.95f, 0.9f),
            ("baanish_icarus", 1, 0.9f, 0.9f),
        };

        foreach (var (id, count, start, boundary) in expectedCounts)
        {
            True(AirframePresetCatalog.TryGet(id, out var preset));
            var nozzles = Enumerable.Repeat(NozzleWithRange(start, 1f), count).ToArray();
            True(AfterburnerCompatibility.TryAggregatePinnedRanges(preset, nozzles, out var liveStart, out var liveEnd));
            Near(start, liveStart);
            Near(1, liveEnd);
            Equal((float?)boundary, preset.AfterburnerDetentBoundary);
            Near(boundary, AfterburnerCompatibility.ResolveDetentBoundary(preset, liveRangeConfirmed: true, liveStart));
            Near(boundary, AfterburnerCompatibility.ResolveDetentBoundary(preset, liveRangeConfirmed: false, 0));
            Near(boundary - 0.0004f, AfterburnerCompatibility.ResolveDetentBoundary(preset, liveRangeConfirmed: true, boundary - 0.0004f));
            False(AfterburnerCompatibility.TryAggregatePinnedRanges(preset, nozzles[..^1], out _, out _));
            False(AfterburnerCompatibility.TryAggregatePinnedRanges(
                preset,
                nozzles.Append(NozzleWithRange(start, 1f)).ToArray(),
                out _,
                out _));

            nozzles[0] = NozzleWithRange(start - 0.05f, 1f);
            False(AfterburnerCompatibility.TryAggregatePinnedRanges(preset, nozzles, out _, out _));
        }
    }

    private static void F22DetentHoldsAtHudMilitaryPower()
    {
        True(AirframePresetCatalog.TryGet("Aryx_F22E_StrikeRaptor", out var preset));
        var boundary = AfterburnerCompatibility.ResolveDetentBoundary(preset, liveRangeConfirmed: true, 0.95f);
        var runtime = new DetentRuntime(afterburnerBoundary: boundary);
        var holding = runtime.Update(new DetentRuntimeInput(0, 0.9, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Holding, holding.AfterburnerState);
        True(holding.AfterburnerHeld);
        Near(0.8999, holding.EffectiveThrottle);
        Near(0.7998, holding.SimulatedThrottle);

        var pending = runtime.Update(new DetentRuntimeInput(0.1, 0.9, ThrottleCommand.Increase));
        True(pending.AfterburnerHeld);
        var released = runtime.Update(new DetentRuntimeInput(0.2, 0.9, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Unlocked, released.AfterburnerState);
        False(released.AfterburnerHeld);
        Near(0.9, released.EffectiveThrottle);
        var burning = runtime.Update(new DetentRuntimeInput(0.3, 0.95, ThrottleCommand.Increase));
        False(burning.AfterburnerHeld);
        Near(0.95, burning.EffectiveThrottle);
    }

    private static void Ab4RequiresFourAfterburnerNozzles()
    {
        True(AirframePresetCatalog.TryGet("FastBomber1", out var ab4));
        var nozzles = new[]
        {
            NozzleWithRange(0.9f, 1f),
            NozzleWithRange(0.9f, 1f),
            NozzleWithRange(0.9f, 1f),
            NozzleWithRange(0.9f, 1f),
        };

        True(AfterburnerCompatibility.TryAggregatePinnedRanges(ab4, nozzles, out _, out _));
        False(AfterburnerCompatibility.TryAggregatePinnedRanges(ab4, nozzles[..3], out _, out _));
        nozzles[3] = NozzleWithRange(0.85f, 1f);
        False(AfterburnerCompatibility.TryAggregatePinnedRanges(ab4, nozzles, out _, out _));
    }

    private static void MixedAfterburnerCapabilityRejectsConfirmation()
    {
        True(AirframePresetCatalog.TryGet("Multirole1", out var ifrit));
        var nozzles = new[]
        {
            NozzleWithRange(0.9f, 1f),
            Array.Empty<AfterburnerRangeSample>(),
        };

        False(AfterburnerCompatibility.TryAggregatePinnedRanges(ifrit, nozzles, out _, out _));
        nozzles[1] = null!;
        False(AfterburnerCompatibility.TryAggregatePinnedRanges(ifrit, nozzles, out _, out _));
    }

    private static void LiveAfterburnerStartIsConservativeBoundary()
    {
        True(AirframePresetCatalog.TryGet("Multirole1", out var ifrit));
        Near(0.9, AfterburnerCompatibility.ResolveDetentBoundary(ifrit, liveRangeConfirmed: false, 0.8996f));
        Near(0.8996, AfterburnerCompatibility.ResolveDetentBoundary(ifrit, liveRangeConfirmed: true, 0.8996f));
        Near(0.9, AfterburnerCompatibility.ResolveDetentBoundary(ifrit, liveRangeConfirmed: true, 0.9004f));
    }

    private static AfterburnerRangeSample[] NozzleWithRange(float start, float end) =>
        new[] { new AfterburnerRangeSample(start, end) };

    private static void UnknownAndMissingAirframesBypass()
    {
        False(AirframePresetCatalog.TryGet("NewAircraft_0", out _));
        False(AirframePresetCatalog.TryGet(string.Empty, out _));
        Equal<float?>(null, AirframePresetCatalog.ResolveIdleBoundary(null, false, 1, 1));
        Equal<float?>(null, AirframePresetCatalog.ResolveIdleBoundary(null, true, 0, 0));
        Equal<float?>(0f, AirframePresetCatalog.ResolveIdleBoundary(null, true, 1, 0));
        Equal<float?>(0f, AirframePresetCatalog.ResolveIdleBoundary(null, true, 0, 1));
    }

    private static void AirframePresetLookupAcceptsRuntimeCasing()
    {
        True(AirframePresetCatalog.TryGet("MULTIROLE1", out var multirole));
        Equal("Multirole1", multirole.Id);
    }

    private static void CollectiveAndRuntimeCollectiveBypass()
    {
        True(AirframePresetCatalog.TryGet("AttackHelo1", out var helo));
        False(AirframePresetCatalog.AllowsNonCollectiveDetents(helo, runtimeCollective: false));

        True(AirframePresetCatalog.TryGet("Multirole1", out var jet));
        False(AirframePresetCatalog.AllowsNonCollectiveDetents(jet, runtimeCollective: true));
    }

    private static void UnsupportedExpectedFeatureBypasses()
    {
        True(AirframePresetCatalog.TryGet("COIN", out var prop));
        Equal<float?>(null, AirframePresetCatalog.ResolveIdleBoundary(prop, true, 1, 1));
        True(AirframePresetCatalog.TryGet("trainer", out var trainer));
        False(AfterburnerCompatibility.TryAggregatePinnedRanges(trainer,
            new[] { NozzleWithRange(0.9f, 1f) }, out _, out _));
    }

    private static void LiveConfirmationIsRequired()
    {
        True(AirframePresetCatalog.TryGet("Multirole1", out var jet));
        Equal<float?>(null, AirframePresetCatalog.ResolveIdleBoundary(jet, false, 0, 0));
        Equal<float?>(null, AirframePresetCatalog.ResolveIdleBoundary(jet, false, 1, 0));
        Equal<float?>(0f, AirframePresetCatalog.ResolveIdleBoundary(jet, false, 0, 1));
    }

    private static void RuntimeReconfigurePreservesLowerHoldingState()
    {
        var runtime = new DetentRuntime();
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease));
        var elapsed = runtime.IdleDetent.ElapsedHoldSeconds;

        runtime.Reconfigure(500, 500, 0.002, 0.03);

        True(runtime.IdleDetent.IsHolding);
        Near(elapsed, runtime.IdleDetent.ElapsedHoldSeconds);
        Near(0.002, runtime.IdleDetent.EndpointEpsilon);
        Near(0.03, runtime.IdleDetent.ResetHysteresis);
    }

    private static void RuntimeReconfigurePreservesUpperUnlockedState()
    {
        var runtime = new DetentRuntime();
        UnlockRuntimeUpper(runtime);

        runtime.Reconfigure(500, 500, 0.002, 0.03);

        True(runtime.AfterburnerDetent.IsUnlocked);
        Near(0.002, runtime.AfterburnerDetent.EndpointEpsilon);
        Near(0.03, runtime.AfterburnerDetent.ResetHysteresis);
    }

    private static void DisabledCapabilityDoesNotBlockReadiness()
    {
        var result = RuntimeReadinessPolicy.Evaluate(ReadyFlight with
        {
            Enabled = new EndpointDetents(false, true),
            Expected = new EndpointDetents(true, true),
            Confirmed = new EndpointDetents(false, true),
        });
        Equal("Detected afterburner", result);
    }

    private static readonly RuntimeReadinessInput ReadyFlight = new(
        MasterEnabled: true,
        Enabled: new EndpointDetents(true, true),
        ThrottleObserver: ThrottleObserverState.Active,
        HasPlayerAircraft: true,
        AirframeSupported: true,
        IsCollective: false,
        ThrottleInput: ThrottleInputState.Relative,
        Expected: new EndpointDetents(true, true),
        Confirmed: new EndpointDetents(true, true));

    private static void UnlockLower(EndpointDetent detent)
    {
        detent.Update(new EndpointDetentInput(0, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(0.1, 0, ThrottleCommand.Decrease));
        detent.Update(new EndpointDetentInput(0.2, 0, ThrottleCommand.Decrease));
    }

    private static void UnlockRuntimeLower(DetentRuntime runtime)
    {
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.2, 0, ThrottleCommand.Decrease));
    }

    private static DetentRuntime DoubleTapRuntime() =>
        new(200, 200, 0.001, 0.02, 0, 1, 200, 200);

    private static DetentRuntime DoubleTapRuntime(bool afterburner, bool airbrake, bool holdToRelease = true) =>
        new(new EffectiveSettings(
            true, false, true, 1f, true, 200, true, 200, afterburner, airbrake, holdToRelease, 200, 0.001f, 0.02f,
            CustomAirframeConfig.Disabled));

    private static EndpointDetentState DoubleTapAtFullDry(DetentRuntime runtime)
    {
        runtime.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        runtime.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        return runtime.Update(new DetentRuntimeInput(0.15, 1, ThrottleCommand.Increase)).AfterburnerState;
    }

    private static EndpointDetentState DoubleTapAtIdle(DetentRuntime runtime)
    {
        runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        runtime.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Neutral));
        return runtime.Update(new DetentRuntimeInput(0.15, 0, ThrottleCommand.Decrease)).IdleState;
    }

    private static void DoubleTapTogglesGateEachEndIndependently()
    {
        Equal(EndpointDetentState.Unlocked, DoubleTapAtFullDry(DoubleTapRuntime(afterburner: true, airbrake: false)));
        Equal(EndpointDetentState.Holding, DoubleTapAtIdle(DoubleTapRuntime(afterburner: true, airbrake: false)));
        Equal(EndpointDetentState.Holding, DoubleTapAtFullDry(DoubleTapRuntime(afterburner: false, airbrake: true)));
        Equal(EndpointDetentState.Unlocked, DoubleTapAtIdle(DoubleTapRuntime(afterburner: false, airbrake: true)));
    }

    private static EndpointDetentState LongHold(DetentRuntime runtime, double throttle, ThrottleCommand command)
    {
        var state = EndpointDetentState.Locked;
        for (var time = 0.0; time <= 5.0; time += 0.1)
        {
            var snapshot = runtime.Update(new DetentRuntimeInput(time, throttle, command));
            state = throttle >= 0.5 ? snapshot.AfterburnerState : snapshot.IdleState;
        }

        return state;
    }

    private static void HoldToReleaseOffWaitsForDoubleTap()
    {
        var upper = DoubleTapRuntime(afterburner: true, airbrake: true, holdToRelease: false);
        Equal(EndpointDetentState.Holding, LongHold(upper, 1, ThrottleCommand.Increase));
        upper.Update(new DetentRuntimeInput(5.05, 1, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Holding, upper.Update(new DetentRuntimeInput(5.15, 1, ThrottleCommand.Increase)).AfterburnerState);
        upper.Update(new DetentRuntimeInput(5.2, 1, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Unlocked, upper.Update(new DetentRuntimeInput(5.3, 1, ThrottleCommand.Increase)).AfterburnerState);

        var lower = DoubleTapRuntime(afterburner: true, airbrake: true, holdToRelease: false);
        Equal(EndpointDetentState.Holding, LongHold(lower, 0, ThrottleCommand.Decrease));
        lower.Update(new DetentRuntimeInput(5.05, 0, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Holding, lower.Update(new DetentRuntimeInput(5.15, 0, ThrottleCommand.Decrease)).IdleState);
        lower.Update(new DetentRuntimeInput(5.2, 0, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Unlocked, lower.Update(new DetentRuntimeInput(5.3, 0, ThrottleCommand.Decrease)).IdleState);
    }

    private static void HoldToReleaseOffKeepsHoldWithoutDoubleTap()
    {
        Equal(EndpointDetentState.Unlocked, LongHold(DoubleTapRuntime(afterburner: true, airbrake: false, holdToRelease: false), 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Unlocked, LongHold(DoubleTapRuntime(afterburner: false, airbrake: true, holdToRelease: false), 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Unlocked, LongHold(DoubleTapRuntime(afterburner: false, airbrake: false, holdToRelease: false), 1, ThrottleCommand.Increase));

        var interrupted = DoubleTapRuntime(afterburner: true, airbrake: false, holdToRelease: false);
        interrupted.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        interrupted.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        interrupted.CancelPendingHolds();
        Equal(EndpointDetentState.Holding, interrupted.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase)).AfterburnerState);

        var instant = new DetentRuntime(0, 0, 0.001, 0.02, 0, 1, 200, 200, idleHoldReleases: false, afterburnerHoldReleases: false);
        Equal(EndpointDetentState.Unlocked, instant.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase)).AfterburnerState);
    }

    private static void IndicatorShowsLockWhenHoldDoesNotRelease()
    {
        var runtime = new DetentRuntimeSnapshot(
            IsBypassed: false,
            EndpointDetentState.Locked,
            IdleElapsedSeconds: 0,
            EndpointDetentState.Holding,
            AfterburnerElapsedSeconds: 0.1,
            0.8999, 0.7998, AfterburnerHeld: true);
        var indicator = DetentIndicator.FromEndpoint(
            runtime, 200, 200, enabled: true, afterburnerHoldReleases: false);

        Equal("AB LOCK", indicator.ToString());
    }

    private static void DoubleTapAtIdleUnlocksAirbrake()
    {
        var runtime = DoubleTapRuntime();
        True(runtime.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease)).IdleHeld);
        runtime.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Neutral));

        var snapshot = runtime.Update(new DetentRuntimeInput(0.20, 0, ThrottleCommand.Decrease));

        Equal(EndpointDetentState.Unlocked, snapshot.IdleState);
        False(snapshot.IdleHeld);
    }

    private static void SlowSecondTapStillHolds()
    {
        var upper = DoubleTapRuntime();
        upper.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        upper.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        var slowUp = upper.Update(new DetentRuntimeInput(0.26, 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Holding, slowUp.AfterburnerState);
        True(slowUp.AfterburnerHeld);

        var lower = DoubleTapRuntime();
        lower.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        lower.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Neutral));
        var slowDown = lower.Update(new DetentRuntimeInput(0.26, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, slowDown.IdleState);
        True(slowDown.IdleHeld);
    }

    private static void DoubleTapLeavesHoldReleaseUnchanged()
    {
        var runtime = DoubleTapRuntime();
        var first = runtime.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        Equal(EndpointDetentState.Holding, first.AfterburnerState);
        Equal(EndpointDetentState.Holding, runtime.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase)).AfterburnerState);
        Equal(EndpointDetentState.Unlocked, runtime.Update(new DetentRuntimeInput(0.2, 1, ThrottleCommand.Increase)).AfterburnerState);

        var unarmed = DoubleTapRuntime();
        unarmed.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Neutral));
        var press = unarmed.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, press.IdleState);
        True(press.IdleHeld);
    }

    private static void InterruptionDisarmsDoubleTap()
    {
        var reversed = DoubleTapRuntime();
        reversed.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        reversed.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        reversed.Update(new DetentRuntimeInput(0.08, 1, ThrottleCommand.Decrease));
        Equal(EndpointDetentState.Holding, reversed.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase)).AfterburnerState);

        var paused = DoubleTapRuntime();
        paused.Update(new DetentRuntimeInput(0, 0, ThrottleCommand.Decrease));
        paused.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Neutral));
        paused.Update(new DetentRuntimeInput(0.05, 0, ThrottleCommand.Neutral, Paused: true));
        Equal(EndpointDetentState.Holding, paused.Update(new DetentRuntimeInput(0.1, 0, ThrottleCommand.Decrease)).IdleState);

        var used = DoubleTapRuntime();
        used.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        used.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        False(used.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase)).AfterburnerHeld);
        used.Update(new DetentRuntimeInput(0.2, 0.9, ThrottleCommand.Decrease));
        used.Update(new DetentRuntimeInput(0.25, 0.9, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Holding, used.Update(new DetentRuntimeInput(0.3, 1, ThrottleCommand.Increase)).AfterburnerState);
    }

    private static void RuntimeReconfigureUpdatesDoubleTapWindow()
    {
        var runtime = DoubleTapRuntime();
        runtime.Reconfigure(200, 200, 0.001, 0.02, 0, 0);
        runtime.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        runtime.Update(new DetentRuntimeInput(0.05, 1, ThrottleCommand.Neutral));
        Equal(EndpointDetentState.Holding, runtime.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase)).AfterburnerState);

        runtime.Update(new DetentRuntimeInput(0.15, 1, ThrottleCommand.Neutral));
        runtime.Reconfigure(200, 200, 0.001, 0.02, 400, 400);
        False(runtime.Update(new DetentRuntimeInput(0.5, 1, ThrottleCommand.Increase)).AfterburnerHeld);
    }

    private static void UnlockRuntimeUpper(DetentRuntime runtime)
    {
        runtime.Update(new DetentRuntimeInput(0, 1, ThrottleCommand.Increase));
        runtime.Update(new DetentRuntimeInput(0.1, 1, ThrottleCommand.Increase));
        runtime.Update(new DetentRuntimeInput(0.2, 1, ThrottleCommand.Increase));
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!Equals(expected, actual))
        {
            throw new InvalidOperationException($"expected {expected}, got {actual}");
        }
    }

    private static void True(bool value)
    {
        if (!value)
        {
            throw new InvalidOperationException("expected true");
        }
    }

    private static void False(bool value)
    {
        if (value)
        {
            throw new InvalidOperationException("expected false");
        }
    }

    private static void Near(double expected, double actual)
    {
        if (Math.Abs(expected - actual) > 0.000001)
        {
            throw new InvalidOperationException($"expected {expected}, got {actual}");
        }
    }
}
