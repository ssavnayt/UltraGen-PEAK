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

## Credits & Sound Effects

Third-party sound effects are licensed separately from the mod's source code:

- **Vehicle crash / screech / horn** (`sfx_car_crash.wav`, `sfx_car_screech.wav`, `sfx_car_horn.wav`) — [vinish.dev](https://vinish.dev/free-sound-effects/vehicle-extras) (CC BY 4.0)
- **Lava loop** (`sfx_lava_loop.wav`) — *Lava loop.wav* by Audionautics — [Freesound](https://freesound.org/s/133901/) (CC BY 3.0)
- **Pickaxe hit** (`sfx_pickaxe_hit.wav`) — by bigal13 — [Freesound](https://freesound.org/s/654499/) (CC BY 4.0)
- **Door creak / lock** (`sfx_door_creak.wav`) — [Freesound #455753](https://freesound.org/s/455753/) *(проверь автора и лицензию)*
- **Blizzard loop** (`sfx_blizzard_loop.wav`) — *blizzard looped.aif* by m0ments — [Freesound](https://freesound.org/s/679941/) (CC0 1.0)
- **Electric switch** (`sfx_switch_on.wav`, 4th click extracted) — [BigSoundBank s0026](https://bigsoundbank.com/electric-switch-s0026.html) (CC0 1.0)
- **Fluorescent buzz** (`sfx_fluorescent_buzz.wav`) — by Rvgerxini — [Freesound](https://freesound.org/people/Rvgerxini/sounds/474312/) (CC0 1.0)
- **UI click** (`sfx_ui_click.wav`) — by Qvantor — [Freesound pack #46659](https://freesound.org/people/Qvantor/packs/46659/) (CC0 1.0)

*Note: All embedded SFX were converted to mono 22050 Hz 16-bit PCM WAV; `sfx_switch_on.wav` was trimmed to the 4th click.*
