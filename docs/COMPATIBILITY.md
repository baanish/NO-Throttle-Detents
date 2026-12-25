# Installed-build compatibility snapshot

The game methods and fields the mod patches or reads, as inspected in the
installed build below. This is inspection evidence, not a runtime version
gate or a promise for later builds. After a game update, recheck these
targets, run `pwsh ./build/Build.ps1`, and flight-check the mod.

| Item | Value |
| --- | --- |
| Nuclear Option version | 0.35.4 on the main menu and in `Application.version` |
| Steam build ID | 27635720 |
| Unity version | 6000.3.28f1 |
| `Assembly-CSharp.dll` SHA-256 | `675E0DC4BCFBDA736A83A52C03D519CB88C238F940F6CFCEA5C9026A3468E55C` |
| `Assembly-CSharp.dll` MVID | `1b96e795-8bb8-4ae2-a019-be1a2d0cad41` |

## Patched methods

- Throttle observer: `System.Void PilotPlayerState::PlayerThrottleAxis1Controls()`
- Skipped-throttle interruption observer: `System.Void PilotPlayerState::PlayerControls()`
- Pilot-state reset: `System.Void PilotPlayerState::LeaveState()`

## Fields written

- Throttle field: `System.Single ControlInputs::throttle`
- Pilot simulated-throttle field: `System.Single PilotPlayerState::simulatedThrottle`

## Fields and routes read

- Local aircraft route: `Pilot PilotBaseState::pilot` -> `Aircraft Pilot::aircraft`
- Pilot Rewired field: `Rewired.Player PilotPlayerState::player`
- Throttle input device: `IList<InputActionSourceData> Rewired.Player::GetCurrentInputSources(string)` -> `controllerType`, `actionElementMap.elementType`
- Pilot control input field: `ControlInputs PilotBaseState::controlInputs`
- Pilot collective field: `System.Boolean PilotPlayerState::collective`
- Pilot control-strength field: `System.Single PilotPlayerState::pilotStrength`
- Local-aircraft check: `System.Boolean GameManager::IsLocalAircraft(Aircraft)`
- Auto Hover check: `System.Boolean Aircraft::IsAutoHoverEnabled()`
- Airframe identity route: `UnitDefinition Unit::definition` -> `System.String UnitDefinition::jsonKey` / `System.String UnitDefinition::unitName`
- Airbrake owner fields: `Aircraft Airbrake::aircraft`, `Aircraft Airbrake::attachedAircraft`
- ControlSurface owner field: `Aircraft ControlSurface::aircraft`
- ControlSurface max-split field: `System.Single ControlSurface::maxSplit`
- JetNozzle owner field: `Aircraft JetNozzle::aircraft`
- JetNozzle afterburners field: `JetNozzle/Afterburner[] JetNozzle::afterburners`
- Afterburner throttle range fields: `System.Single JetNozzle/Afterburner::throttleStart`, `System.Single JetNozzle/Afterburner::throttleEnd`
- GameManager flight-controls field: `System.Boolean GameManager::flightControlsEnabled`
- PlayerSettings invert-collective field: `System.Boolean PlayerSettings::invertCollective`
- PlayerSettings throttle-negative field: `System.Boolean PlayerSettings::throttleUseNegative`
- Flight HUD center: `UnityEngine.Transform FlightHud::GetHUDCenter()`
- Flight HUD throttle label: `TMPro.TextMeshProUGUI ThrottleGauge::throttleLabel`
- 3D HUD throttle label: `NuclearOption.PhysicalHUD.PhysicalHUDRoot` scene singleton -> `TMPro.TextMeshPro NuclearOption.PhysicalHUD.PhysicalThrottleGauge::throttleLabel`
- Flight HUD percentage regions: `ThrottleGauge/ThrottleRegion[] ThrottleGauge::throttleRegions` -> `showPercent`, `start`, and `end`

Network Validation also reads, only while both diagnostic switches are on:

- Owner route: `NuclearOption.Networking.Player Aircraft::Player`, `System.Int32 Player::PlayerIndex`, `Aircraft Player::Aircraft`, and the inherited `System.Boolean Mirage.NetworkBehaviour::IsLocalPlayer`
- Aircraft input field: `ControlInputs Aircraft::controlInputs`
- Sampled state: `Airbrake.active`, `Airbrake.openAmount`, `ControlSurface.splitAmount`, and `JetNozzle/Afterburner.afterburnerAmount`

## Throttle mapping

With `throttleUseNegative = false`, the public throttle equals
`simulatedThrottle`. With `throttleUseNegative = true`, the public throttle is
`0.5 * (simulatedThrottle + 1)`, and the inverse is `publicThrottle * 2 - 1`.

## Deviations

- `PilotPlayerState.EnterState(Pilot)` assigns `PilotBaseState.pilot` and
  reads `Pilot.aircraft`, but does not assign the inherited
  `PilotBaseState.aircraft`. The local-aircraft route is therefore
  `PilotBaseState.pilot` -> `Pilot.aircraft`.

## Recognized throttle replacement

The mod recognizes these PauelsRandomFixes prefixes on
`PlayerThrottleAxis1Controls()`:

- `PRF.Fixes.ThrottleInputFix.PlayerThrottleAxis1ControlsPrefix`, up to
  v0.35.0.0
- `PRF.Fixes.ThrottleInputFix.PlayerThrottleAxis1ControlsReplacer`, from
  v0.35.0.1
- `PRF.Fixes.ThrottleRelativeVelocity.ThrottleAxis1ControlsReplacer`

Source inspection of PauelsRandomFixes v0.34.2.1, v0.34.3.0, v0.35.0.0,
v0.35.0.1, and v0.35.1.0 found that an active `ThrottleInputFix` always skips
the original. It uses a signed accumulator when relative or negative throttle
is on. All but v0.34.2.1 have their own endpoint detents. The first recognized
legacy replacement used the same mapping condition when it skipped the
original; later versions of that replacement skip only in relative mode.
[DESIGN.md](DESIGN.md#other-throttle-mods-take-priority) describes who controls
the detents.
