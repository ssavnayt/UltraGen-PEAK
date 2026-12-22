# UltraGen

**Procedural Generation Mod for PEAK**

UltraGen adds custom, seed-driven stages and run modes to PEAK. The plugin includes an in-game configuration panel and multiplayer plan synchronization.

## Features

- Custom procedural stages:
  - Roblox Parkour
  - Long Road
  - Backrooms
  - Minefield
  - Lava Floor
  - Tower of Hell
  - Find the Button
  - Minecraft Parkour
- Run modes:
  - **Off** — use the normal game flow.
  - **AllInOne** — play the full custom stage sequence.
  - **OnlyModded** — build a run from custom stages.
  - **Mix** — mix custom and vanilla stages.
  - **Single** — select one custom stage.
- Seed-based stage planning.
- Multiplayer run-plan and stage-event synchronization.
- In-game settings panel: press **F4** to open or close it.

## Installation

Install with a PEAK-compatible Thunderstore mod manager, or install manually:

1. Install the PEAK BepInEx pack.
2. Extract this package into your PEAK game directory.
3. Make sure `UltraGen.dll` is located in `BepInEx/plugins/`.

The package declares `BepInEx-BepInExPack_PEAK` as a dependency so a compatible mod manager can install it automatically.

## Multiplayer

For the intended synchronized experience, **all players in a lobby should install the same UltraGen version**. Players without the mod may not receive the custom stage content or synchronized events correctly.

## Configuration

Launch PEAK and press **F4** to open the UltraGen panel. Choose a run mode and, when using **Single**, select the custom stage.

The plugin also stores its BepInEx configuration in the normal `BepInEx/config` directory.

## Compatibility and support

- Game: PEAK
- Loader: BepInEx 5 (PEAK pack)
- Package version: 1.0.0 (nightly)

This release is packaged from the supplied UltraGen project build. It has not been live-tested in-game as part of package creation. Please report the game version, mod-manager profile, BepInEx log, and reproduction steps when reporting a problem.
