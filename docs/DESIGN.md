# How the detents work

The mod adds a Harmony postfix to the local pilot's throttle method,
`PilotPlayerState.PlayerThrottleAxis1Controls()`. After the game updates the
throttle each frame, `DetentController.ObserveThrottle` reads everything the
decision needs into one `ThrottleFrame`. `ThrottleDetents.Update` applies
sensitivity first, checks custom detents, then updates the endpoint detents.
The controller publishes the resulting public throttle and private
`simulatedThrottle` together. A hold parks both just inside the stop, so input
cannot build up behind it. When the hold completes, the game can move past the
stop again.

Two smaller patches support that one. A postfix on `PlayerControls()` cancels
a pending hold on frames where the throttle method did not run, and a prefix
on `LeaveState()` resets everything when the pilot leaves the seat.

The source has three parts:

- `Core` decides what the throttle does. It holds no game types. A
  `SeatedAircraft` is everything known about the aircraft the player flies,
  and it is thrown away when the player leaves the seat.
- `Game` reads and writes the game: the patches, the controller, the live
  parts, the HUD label, and Network Validation.
- `Config` holds the settings and the saved aircraft profiles. Settings are
  read every frame, so a change applies in flight.

## A detent needs the local pilot, matching parts, and incremental input

The runtime writes nothing unless all of these hold:

- `GameManager.IsLocalAircraft` accepts the aircraft.
- A built-in preset, an enabled custom profile for that exact ID, or a
  fixed-wing throttle gauge declares the endpoint.
- Live components confirm the capability the detent protects (see
  [capability discovery](#capability-discovery-confirms-parts-at-seat-entry)).
- The Throttle action comes from a key, a button, or an analog axis used
  as relative input. Rewired `GetCurrentInputSources` identifies the device.
  An axis that sets an absolute throttle position stays untouched.
- The aircraft is not collective.
- Auto Hover is off, and no unrecognized patch owns the throttle output.

Every other path is a pass-through. AI, remote aircraft, missiles, spectators,
networking, damage, weapons, and aircraft definitions stay vanilla. While Auto
Hover is on, the observer tracks the accumulator without changing it, and
turning Auto Hover off starts both detents locked.

## Each endpoint detent locks, holds, and unlocks

`EndpointDetent` moves between `Locked`, `Holding`, and `Unlocked`, or is
`Off` while it does not apply. A hold starts when the throttle is at the
boundary and the player commands past it. Any throttle input that moves the
throttle counts as a command: an axis magnitude above 0.1, the game's own
deadzone.

The command must stay active for the configured dwell. The dwell accumulates
elapsed simulation time, not frames. Release, an opposite command, Axis
Modifier, disabled flight controls, pause, pilot strength below `0.2`, or a
lost input reference cancels an unfinished hold.

With `DoubleTapAfterburner` or `DoubleTapAirbrake` on, a double tap skips
that end's dwell. Releasing a press shorter than the hold time at the
boundary arms the detent, and a new command toward the same boundary within
`DoubleTapMilliseconds` of that release unlocks it on that frame, the same
path as a zero dwell. Any other cancellation disarms it. Both toggles are off
by default, and custom detents still need the full hold. With `HoldToRelease`
off, an end with double tap on never releases on a hold, so only a double tap
passes it, and the HUD shows it as `LOCK` rather than hold progress. An end
without double tap always keeps its hold, and a zero hold time still lets the
throttle through on the first push.

Once unlocked, the detent lets the throttle pass until it moves
`ResetHysteresis` back from the boundary, which locks it again. Scene,
aircraft, and mode changes reset both detents. `Core` holds no game
references, so `tests/NuclearOptionDetents.Tests` exercises it without the
game.

## The parked throttle sits 0.0001 inside the boundary

`EndpointDetent` parks the throttle `0.0001` above idle or `0.0001`
below the preset's upper boundary. The offset survives the game's
half-precision network throttle value and stays inside the vanilla
changeover, so the aircraft's own airbrake, split-surface, engine, and
afterburner code sees an ordinary throttle value. Neutral input keeps an
already parked detent in place but cannot start a new hold.

The upper boundary is normally the captured afterburner start. A preset can
place it earlier: the F-22E stops at its HUD MIL limit, `0.90`, while its
nozzles still have to match `0.95..1.0`. A confirmed live nozzle start below
the preset boundary lowers the stop.

The mod never writes an afterburner decision. Holding the throttle below the
boundary is the only way it delays one.

## Custom detents follow the throttle gauge's percentages

Custom detents use the percentage range the aircraft's `ThrottleGauge`
displays, so the hold label and the gauge agree; a gauge with no percentage
regions, like the C-75's, displays the whole throttle travel. They stop crossings in either
direction and track release state per position, so nearby positions cannot
mask one another. Each profile matches one exact `UnitDefinition.jsonKey`, and
a malformed list disables that aircraft's custom detents.

A built-in preset always wins for the endpoint detents. Otherwise, a profile
that only adds custom stops keeps the gauge-detected endpoints unless
**Detect endpoints from gauge** is off. A profile with invalid endpoint
settings leaves the endpoints to the game rather than using the gauge.

## Capability discovery confirms parts at seat entry

When the local player enters an aircraft, the runtime scans `Airbrake`,
`ControlSurface`, and `JetNozzle` components and keeps only those whose owner
field points at that aircraft, even if the game unparented the part. A preset
and the live components must agree:

- A component-airbrake preset needs at least one owned `Airbrake`.
- A split-airbrake preset needs an owned `ControlSurface` with positive
  `maxSplit`.
- An afterburner preset needs exactly its nozzle count, with every nozzle's
  afterburner range matching the preset. The AB-4 therefore needs all four.

For an aircraft without a built-in or custom endpoint preset, see the
[aircraft discovery rules](AIRFRAME-PRESETS.md#aircraft-without-a-preset).

If an expected part is still missing, the runtime rescans: up to 12 scans
0.25 s apart, about three seconds. A capability still unconfirmed after that
stays vanilla for the rest of the seat.

## Sensitivity rescales the game's own step

The multiplier recomputes the game's keyboard throttle step with a scaled
`deltaTime` before the detents see the value. It runs only on aircraft with a
live detent, endpoint or custom. It first checks that the accumulator moved
by the step vanilla should have taken, and leaves the frame alone if not.
`1x` changes nothing.

## Other throttle mods take priority

The throttle postfix runs at Harmony `Priority.Last`. It checks patch
ownership again when Harmony changes the throttle method's patch list.

- With PauelsRandomFixes' `ThrottleInputFix` or `ThrottleRelativeVelocity`,
  detents use that prefix's accumulator mapping and leave sensitivity to it.
- With a positive `ThrottleInputFix` hold, Nuclear Option Detents steps aside
  only at each endpoint PauelsRandomFixes has initialized for that seat.
  Custom dry detents still work. The F1 status names the endpoints handled by
  PauelsRandomFixes, and the Info log records changes in ownership.
- Any other prefix that skips the original turns the detents off, because its
  accumulator mapping is unknown.
- A foreign patch that publishes a throttle value different from the
  accumulator makes detents and sensitivity yield until the values match.

## The HUD indicator mirrors the hold

The indicator clones the game's throttle-label style below the active HUD's
throttle gauge: the 3D HUD's gauge by default, or the legacy flight HUD's
gauge when that one shows. It shows only while a hold parks the throttle, and disappears
on release, bypass, or reset. A render failure disables the indicator and
leaves the detents running.

## Runtime cost stays on one aircraft

Each frame does constant work on the local pilot's throttle and never iterates
over the aircraft in a mission. Component scans run only at seat entry and
during the bounded rescan above. Network Validation, when enabled, samples the
local aircraft and one selected remote at 10 Hz
([NETWORK-VALIDATION.md](NETWORK-VALIDATION.md)).

## Failures leave the game vanilla

The build publicizes its reference to the game's assembly, so the code reads
the private members listed in [COMPATIBILITY.md](COMPATIBILITY.md) directly and
a renamed one is a compile error. In an installed game, the runtime looks a
member up when it compiles the method that uses it. The plugin compiles
`DetentController` before it patches anything, so a member the throttle needs
and a game update removed leaves the throttle vanilla. Everything else fails
alone: an endpoint whose parts cannot be read stays vanilla, and the HUD label
or Network Validation stops. The load line in `BepInEx\LogOutput.log` states the
throttle patch status. A runtime exception resets the detent state and is
logged once per operation.

Debug logging records aircraft attachment, capability scans, lifecycle resets,
and changes to the throttle input device. Network Validation records
session player indexes, not player names or platform IDs. The plugin has no
telemetry, network access, or self-update. BepInEx writes the config and log.

To add or change an airframe, follow
[AIRFRAME-PRESETS.md](AIRFRAME-PRESETS.md).
