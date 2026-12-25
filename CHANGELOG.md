# Changelog

## 0.8.1

- Detents work again with PauelsRandomFixes 0.35.0.1 and newer. With its `ThrottleInputFix` on, which is the default, v0.8.0 turned every detent off.
- Automated in-game checks on Nuclear Option 0.35.4, Steam build 27635720, flew the KR-67 Ifrit four times with button throttle and longer hold times than the defaults. v0.8.0 with PauelsRandomFixes 0.35.1.0 had no stops. With the fix, the full dry and idle stops held with PauelsRandomFixes 0.35.1.0, with 0.35.0.0, and without it, and a longer hold passed into afterburner. Custom detents with PauelsRandomFixes 0.35.0.1 or newer, analog axes, physical controllers, and multiplayer were not tested.

## 0.8.0

- Supports Nuclear Option 0.35. This build does not load on 0.34.6.
- Shows the detent label under the throttle gauge on the 3D HUD, the game's default HUD in 0.35.
- Custom detents work on the C-75 Mercator, whose throttle gauge has no percentage regions.
- Automated in-game checks on Nuclear Option 0.35, Steam build 27462665, flew the KR-67 Ifrit, FS-20 Vortex, F-4E Phantom II 1.1.5 with Blueprinter 2.2.0, and C-75 Mercator. Buttons and relative axes reached the full dry and idle stops with PauelsRandomFixes absent, its endpoint detents off, and its endpoint detents on, and passed into afterburner in the Ifrit and Vortex. The checks covered live ownership changes, absolute-axis bypass, double-tap-only hold, valid, dry-only, and invalid profiles, a 67% custom stop on the C-75, and the 3D HUD label. The F-4E 1.1.5 afterburner does not light on 0.35 with or without Detents, so its pass into afterburner was not checked. Physical controllers and multiplayer were not tested.

## 0.7.0

- Restores detents with PauelsRandomFixes' `ThrottleInputFix`.
- Adds detents for relative analog throttle axes.
- Detects airbrake and afterburner detents on eligible add-on aircraft without presets.
- Keeps detected endpoints when a profile only adds dry detents, with an option to turn detection off.
- Names endpoints handled by PauelsRandomFixes in the F1 status.
- Automated in-game checks on Nuclear Option 0.34.6, Steam build 26327221, passed 20 cases in the KR-67 Ifrit and F-4E Phantom II 1.1.5. Buttons and relative axes reached both stops with PauelsRandomFixes absent, its endpoint detents off, and its endpoint detents on. The checks covered live ownership changes, absolute-axis bypass, double-tap-only hold, and valid, dry-only, and invalid F-4E profiles.
- A user flight check on Nuclear Option 0.34.6, Steam build 26327221, flew the KR-67 Ifrit, FR-80 Huntsman, and F-4E Phantom II on this release's code. Keyboard throttle passed with PauelsRandomFixes off, with its `ThrottleInputFix` on, and with its own relative throttle detent on. A relative throttle on an analog gamepad trigger passed, as did a modded jet without a profile. A dedicated HOTAS throttle axis and multiplayer were not tested.

## 0.6.0

- Adds an optional double tap at each end. With `DoubleTapAfterburner` or `DoubleTapAirbrake` on, a second tap within `DoubleTapMilliseconds` of letting go of the first goes straight into afterburner or the airbrake. Both are off by default. The window defaults to 200 ms, with a range of 50 to 500 ms.
- Adds `HoldToRelease`, on by default. With it off, a detent with double tap on passes only on a double tap, whose first tap must be shorter than that detent's hold time, and the HUD shows it as locked. A detent without double tap keeps its hold, a hold time of 0 still passes on the first push, and custom detents are unchanged.
- The F1 menu lists `HoldToRelease` and `DoubleTapMilliseconds` only while a double tap setting is on, from the next time the window opens.
- An automated in-game check on Nuclear Option 0.34.6, Steam build 26327221, flew the KR-67 Ifrit with 2,000 ms holds, on a build before the first-tap length rule and the HUD lock label. At full dry, a quick double tap entered afterburner, and a slow second tap stopped. With `HoldToRelease` off, a 4 s hold stayed at the stop while a double tap still passed. With `DoubleTapAfterburner` off, the same hold released. The same four checks passed at idle against the airbrake's open state, with a 400 ms window, because the scripted taps landed up to 0.25 s apart. No manual flight check covers double tap yet.

## 0.5.2

- Adds presets for the F-204 Icarus II 0.4.2 (component airbrake, one afterburner nozzle at `0.9..1.0`), the PB-22 Trident 1.2.2 (split airbrake, two afterburner nozzles at `0.9..1.0`), and the MRB-100 Centurion 0.2.0 (split airbrake, no afterburner).
- Rechecks the latest MC-260 1.2.4, F-16M 1.2.5, F-22E 1.0.5, F-99 1.1.4, FS-41 1.2.0, OA-27 1.0.3, FS-3 1.0.1, and KR-33 1.0.2 releases: their aircraft IDs, airbrake paths, nozzle counts, and ranges still match the existing presets.
- An automated in-game check on Nuclear Option 0.34.6, Steam build 26327221, loaded each new aircraft with Detents 0.5.2 and Blueprinter 2.1.1. The live logs confirmed each airbrake path and the matching afterburner nozzles on the F-204 and PB-22. The F-204 and PB-22 stopped at MIL and at idle with 2,000 ms holds, released on continued input, then released with the default 200 ms holds. The PB-22 check loaded the bundle extracted from its DLL, without the add-on's own plugin code. The MRB-100 reached full throttle with no MIL stop, then stopped at idle and released the same way.
- A user play-test of the F-204 Icarus II 0.4.2, MRB-100 Centurion 0.2.0, and PB-22 Trident 1.2.2, installed as its plugin folder, with Detents 0.5.2 on Nuclear Option 0.34.6, Steam build 26327221, reported no problems. The live log confirmed the expected detent capabilities on each. Multiplayer behavior remains unverified.

## 0.5.1

- Adds a preset for Phoenix1509's KR-33 Agni 1.0.1, with a component airbrake and one afterburner nozzle at `0.9..1.0`.
- An in-game framework check used the throttle action through Rewired to confirm both stops and continued-input release with 2,000 ms holds, then release with the default 200 ms holds, in an isolated Detents and Blueprinter profile.
- A user play-test of the KR-33 Agni 1.0.1 with Detents 0.5.1 on Nuclear Option 0.34.2, Steam build 24724372, reported no problems. The live log confirmed both detent capabilities. Multiplayer behavior remains unverified.

## 0.5.0

- Runs detents for keyboard and button throttles with the game's `Use Throttle Relative Axis` setting on or off. The game ships that setting off, and players could not find it.
- Drops analog throttle axes (HOTAS levers, sliders, sticks): they stay vanilla, and the F1 status reads `NOT APPLICABLE - Analog throttle axis not supported`. Until the first throttle key press of a flight, it reads `WAITING - Press a throttle key`.
- Removes the `CommandThreshold` setting, which has no effect on keys. Existing config files keep an unused key.
- Custom detents release at low frame rates; a slow frame no longer restarts the hold.
- Releasing a custom detent no longer skips a second stop right behind it, a stop released into a chained hold rearms, and a custom stop at the edge of the dry range can no longer park the throttle in afterburner or at idle.
- The Network Validation analyzer uses the F-22E's `0.95` nozzle start, standalone package validation requires the BepInEx loader files, the first build on a machine without the pinned .NET SDK no longer fails, and `Build.ps1 -Install` installs a test build once the game closes.
- Rewrites the README, docs, and packaged READMEs.
- A user flight check on Nuclear Option 0.34.2, Steam build 24724372, flew the KR-67 Ifrit with a keyboard throttle and `Use Throttle Relative Axis` off on a combined build of these changes, and found no problems. The log confirmed keyboard input detection and no exceptions. The release adds only the waiting status and the `CommandThreshold` removal on top of that build. The custom-detent fixes are covered by automated tests, not flight. Multiplayer behavior remains unverified.

## 0.4.3

- Adds an explicit preset for Aryx's F-22E Strike Raptor 1.0.0, with component airbrakes and two afterburner nozzles at `0.95..1.0`.
- Places the F-22E's upper detent at its HUD MIL boundary, `0.90`, while still requiring both nozzles to match their actual range.
- Separates an aircraft's upper detent position from its nozzle compatibility range. Other aircraft retain their existing boundaries.
- A regression test pins the F-22E hold at `0.8999`, its signed throttle accumulator, and release after the configured dwell.
- A user flight check on Nuclear Option 0.34.2, Steam build 24724372, confirmed the MIL stop in the F-22E Strike Raptor 1.0.0 with Detents 0.4.3. The live log confirmed both detent capabilities; this check does not establish multiplayer behavior.

## 0.4.1

- Replaces the ambiguous absolute-throttle status with a direct instruction to enable `Use Throttle Relative Axis`.
- Records `throttleUseRelative` when Detents attaches and whenever the setting changes during a flight.
- A manual check on Nuclear Option 0.34.2 with the AB-4 confirmed the new status in absolute mode and the debug transition after enabling relative throttle.

## 0.4.0

- Adds explicit presets for Aryx's MC-260 Chimera, F-16M King Viper, F-99 Shrike, FS-41 Eclipse, and OA-27 Cavalier, plus the FS-3 Ternion.
- Pins each add-on aircraft's serialized `jsonKey`, airbrake path, afterburner range, and nozzle count. Unexpected or missing runtime components still leave that capability vanilla.
- Adds an Aircraft Profile selector populated from the installed aircraft catalog, with seat entry as a fallback. Every aircraft keeps independent custom settings, while the runtime always selects by the local aircraft ID.
- Keeps the expanded aircraft selector to eight visible rows with a scrollbar for larger installed-aircraft catalogs.
- Adds Reset Profile to restore only the selected aircraft's custom settings.
- Adds up to eight custom interior detents per aircraft profile. Positions use idle-to-MIL percentages, work in both directions, share that profile's hold time, and appear on the flight HUD.
- Keeps the add-on mods optional: Nuclear Option Detents has no Blueprinter or aircraft-mod assembly dependency.
- Live checks on Nuclear Option 0.34.2, Steam build 24724372, loaded all six add-on aircraft and confirmed the expected components without a Detents exception. The OA-27 held a custom 67% detent, and an MC-260 ground roll confirmed its separate Brake-plus-throttle reverser still works.

## 0.3.0

- Moves detent enforcement to the local pilot's throttle path and removes the per-aircraft airbrake, control-surface, and nozzle patches.
- Requires `GameManager.IsLocalAircraft(Aircraft)` before changing throttle state. AI and remote aircraft no longer run detent logic.
- Confirms supported airbrakes and afterburners through read-only owner-field scans, with a bounded retry while an expected component is still loading.
- Bypasses detents and sensitivity while Auto Hover is on. Turning Auto Hover off resumes from the current throttle state.
- Yields while another Harmony patch actively owns the local throttle output, then resumes from a fresh lock when vanilla ownership returns.
- Refreshes throttle-patch ownership on each seat entry and accounts for inverted collective output when comparing another mod's throttle value.
- Adds opt-in Network Validation logs and a PowerShell analyzer for two-client checks. The observer always includes the local aircraft, accepts one remote owner, and caches components by aircraft identity. Both diagnostic switches remain off in release packages.
- Parks active holds `0.0001` inside each changeover so the value survives the game's half-precision throttle transport.
- Live QA on Nuclear Option 0.34.2, Steam build 24724372, covered all 13 selectable airframes. Vortex and Ifrit exercised both detents, Auto Hover bypassed the mod, and an active external throttle writer received control without detent interference. Collective and unsupported aircraft remained unaffected. Remote-owner two-client validation remains outstanding.

## 0.2.0

- Adds a native flight-HUD indicator below the throttle gauge while either detent is locked or counting its hold.
- Adds a 0.25x to 4x relative-throttle sensitivity multiplier for aircraft with a supported detent; 1x preserves the game rate.
- Coexists with PauelsRandomFixes' `ThrottleRelativeVelocity`: Detents follows its signed throttle mapping and leaves sensitivity control to that fix while it is active.
- Falls back to vanilla when throttle prefixes are ambiguous, and disables the HUD indicator after a render failure.
- Keeps absolute/HOTAS, collective, unsupported aircraft, and missing systems vanilla.
- Adds focused mapping, sensitivity-ownership, aircraft-bypass, and indicator-policy tests.
- Manual testing of the final DLL on Nuclear Option 0.34.2, Steam build 24724372, covered Cricket, FS-20 Vortex, KR-67 Ifrit, and Tarantula.

## 0.1.0

- Initial prototype. Recorded testing covered identity and readiness across all 13 selectable airframes; FS-12, FS-20, KR-67, and AB-4 also passed reduced-dwell upper and lower control-path checks.
- Adds configurable 200 ms relative-throttle detents for automatic airbrake and afterburner changeovers.
- Pins compatibility to the 13 selectable airframes captured from the installed game; unknown aircraft remain vanilla until explicitly added.
- Handles component and split-surface airbrakes, and filters only an existing vanilla afterburner decision.
- Requires the captured afterburner nozzle count and range to match before enabling the upper detent, including all four AB-4 engines.
- Keeps collective and absolute/HOTAS throttle modes vanilla.
- Includes a pinned BepInEx 5.4.23.5 standalone package, a configuration-preserving plugin-only package, and a flat NOMM package.
- Includes a generated NOMNOM manifest draft for the public registry submission.
- Includes focused state-machine tests and package validation.
