# Project agent guide

## Scope

Nuclear Option Detents is a client-side BepInEx 5 prototype for keyboard-throttle
detents. Keep the runtime local: it may gate the local pilot's existing
airbrake and afterburner decisions, but it must not patch remote aircraft,
weapons, network transport, or server logic.

This is a v0.1 prototype. Prefer small, readable changes that a future
contributor can remove, replace, or extend. Keep the behavior obvious; do not
add infrastructure to make a prototype look production-ready.

## Workflow

1. Read the relevant source and the installed-build snapshot in
   `docs/COMPATIBILITY.md` before changing a Harmony target.
2. Run `pwsh ./build/Build.ps1` for the focused tests, Release build, and
   package validation. Pass `-GameDir 'C:\path\to\Nuclear Option'` when the
   game is not discoverable, or set `NUCLEAR_OPTION_DIR` for the same override.
3. Flight-test behavior changes in the installed game; `-Install` copies the
   built plugin into the game, waiting for the game to close. Record what was tested,
   with the game build and aircraft, in the release's changelog entry.
4. For NOMM version updates, publish a GitHub release with only the three zips
   and `SHA256SUMS.txt` from `dist/`, the flat `-nomm.zip` as its first asset.
   Verify the published asset order and SHA-256.
   The existing listing has `autoUpdateArtifacts = "True"`; NOMNOM's
   [hourly updater](https://github.com/KopterBuzz/NOMNOM/blob/main/.github/workflows/hourly_update.yml)
   imports newer release versions using the first asset's URL and digest.
   Do not open upstream NOMNOM PRs for version updates.

## Invariants

- Match built-in presets by `UnitDefinition.jsonKey`. Preserve their
  exclusions and pinned capabilities. Never add a preset at runtime.
- For an ID without a preset, use an enabled exact-ID custom profile first.
  Otherwise infer each endpoint only when the fixed-wing throttle gauge and
  owned local parts agree. Leave an unconfirmed endpoint vanilla.
- Collective controls, absolute throttle axes, and absent systems stay vanilla.
- Afterburner code may only suppress an existing vanilla `true` decision.
- AB-4 requires all four expected afterburner nozzles to match the preset.
- Release packages ship with `DebugLogging = false`.
- Label code inspection and capability capture as inspection evidence. Claim
  flight or multiplayer verification only when a manual record exists.

## Context pointers

- New or changed airframe: read `docs/AIRFRAME-PRESETS.md` and update the
  capture/test record.
- Harmony or field compatibility: read `docs/COMPATIBILITY.md` and run the
  focused build/tests after changing a target.
- Behavior or performance change: read `docs/DESIGN.md`, run focused tests,
  and flight-check the affected behavior in game.
- Packaging or NOMM distribution: the build/package scripts and
  `packaging/NOMNOM-MANIFEST.template.json` are the source of truth for
  archive contents and listing metadata.

Keep documentation concise. Do not duplicate values that can be read directly
from project files or build output.
