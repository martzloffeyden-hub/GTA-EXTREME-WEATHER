<p align="center"><img src="docs/media/banner.png" alt="Extreme Weather - Named hurricanes and EF0-EF5 tornadoes with real wind, surge and city fallout" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-EXTREME-WEATHER/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-loaded%20in%20game-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-72%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-not%20yet-5A6478?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-EXTREME-WEATHER/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">Spectacle mods in Los Santos Atelier</a>
</p>

---

**Extreme Weather** · A hurricane season for Los Santos: named storms are announced by advisories, make landfall with rain bands, a roaring eyewall, a calm eye and wind from the other side. Tornadoes pull in and throw cars, people and debris, while the sea floods the coast and the city evacuates, boards up and loses power.

## Highlights

- Real vortex wind model: eyewall, calm eye, reversed wind on the back wall, weakening over land
- EF0-EF5 tornadoes with suction, updraft and thrown debris, also spawned by hurricane rain bands
- Real sea rise: the game's own water rectangles are raised and spill into the streets (self-disabling)
- Evacuation jams, boarded windows, power cuts, fallen palms and an aftermath report
- Map palms lean downwind and sway with gusts; wind pushes vehicles, debris and NPCs
- Hand-over flags let Reality Engine V give up weather, wind and crowd during the storm

## Status

> [!NOTE]
> **Loaded in game, lightly played.** ExtremeWeather.log shows 4 INIT lines over 2026-11-14 and 2026-11-15 and no errors; no storm event lines are logged, so the full storm sequence is not confirmed in logs. Bug reports from longer sessions are very welcome.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookV | matching your game build | [link](http://www.dev-c.com/gtav/scripthookv/) |
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |
| Reality Engine V *(optional)* | optional, reads the hand-over flags |  |

**2. [Download Extreme Weather](https://github.com/martzloffeyden-hub/GTA-EXTREME-WEATHER/releases/latest)** (`GTA-EXTREME-WEATHER-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/ExtremeWeather.dll
scripts/ExtremeWeather.ini
```

**3. Play.** Load story mode and press <kbd>Ctrl</kbd>+<kbd>N</kbd> to start a hurricane; press again to speed it up x6; again to end it.

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>N</kbd> | Start a hurricane; press again to speed it up x6; again to end it |
| <kbd>Ctrl</kbd>+<kbd>B</kbd> | Spawn a demo tornado in front of you (EF0, then EF1 up to EF5) |

## How it works

The storm is simulated in virtual kilometres (Los Santos at the origin) and advanced with a time compression. Each tick, StormRules (pure, tested) gives the vortex wind, rain, surge and stage at the player; HurricaneScript posts bulletins, sets game weather and applies forces from HurricaneForces and Tornado to nearby entities. SeaLevel validates and edits GTA's water-rectangle array in memory and restores it afterwards. Shield keeps the player collision-proof while the storm is near.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| publishes | `LS_WEATHER_OVERRIDE` | bool | True while a storm or tornado runs: weather and wind belong to Extreme Weather |
| publishes | `LS_POPULATION_OVERRIDE` | bool | True from the hurricane Warning stage: the storm decides who is outside |

**Player safety.** Default WindAffectsPlayer = false: the storm hurts NPCs only. Shield.cs makes the player and the current car collision-proof while a storm is near, and clears the proof only if it set it. Drowned-engine damage skips the player's car.

## Configuration

Everything lives in `scripts/ExtremeWeather.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 23 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[General]` `Enabled` | `true` | Master switch |
| `[General]` `Notifications` | `true` | Show bulletins and alerts |
| `[General]` `Hud` | `true` | Info block on the left (hurricane, wind, rain, eye, shelter, tornado) |
| `[General]` `WindAffectsPlayer` | `false` | Wind pushes, slows and knocks down the player and pushes the player's car |
| `[Season]` `Enabled` | `true` | Automatic June-November season (peak September, by game date) |
| `[Season]` `FrequencyMultiplier` | `1.0` | Multiplier on the formation chance |
| `[Storm]` `TimeCompression` | `75` | 75 = one storm hour passes in 48 s; higher = shorter storm |
| `[Storm]` `StartDistanceKm` | `520` | Virtual distance at which a storm forms |
| `[Wind]` `MaxDebris` | `18` | Maximum flying debris objects |
| `[Wind]` `BendPalms` | `true` | Map palms lean and sway in the wind |
| `[Wind]` `MaxPalmLean` | `45` | Maximum palm lean in degrees (reached around 55 m/s) |
| `[Coast]` `StormSurge` | `true` | Giant waves and drowned engines on the low coast |
| `[Coast]` `RealFlood` | `true` | Raise the game's real water so it floods streets near you (disables itself if the build does not match) |
| `[Coast]` `FloodReachMeters` | `400` | Maximum distance the sea can enter inland from the beach |
| `[City]` `Evacuation` | `true` | Coastal evacuation and freeway jams |
| `[City]` `BoardUpWindows` | `true` | Shopkeepers board up windows |
| `[City]` `MaxBoards` | `24` | Maximum boards spawned |
| `[City]` `AftermathMinutes` | `8` | Aftermath length in real minutes (fallen palms, debris) |
| `[Tornado]` `Enabled` | `true` | Enable tornadoes |
| `[Tornado]` `HurricaneTornadoesPerMinute` | `0.25` | Weak (EF0-EF2) tornadoes spun up in a hurricane's rain bands |
| `[Tornado]` `SupercellChancePerDay` | `0.04` | Chance per game day of a supercell tornado (April-July) |
| `[Keys]` `Hurricane` | `Control+N` | Start / speed up / end a hurricane |
| `[Keys]` `Tornado` | `Control+B` | Demo tornado |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | not yet: GTA.Prop.Create missing (compile probe against ScriptHookVDotNet Enhanced 3.9.0) |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 72 automated checks in `tests/StormTests.cs` - StormRules physics: categories and pressure, vortex wind field, rain, surge, drag and side push, EF scale and climatology, tornado velocity, season odds, sea-spill geometry, palm lean.

## Limitations

- Full storm sequence not confirmed in logs
- RealFlood depends on a memory pattern for one game build; it disables itself on mismatch
- Legacy SHVDN3 only (Enhanced compile fails on GTA.Prop.Create)
- Interiors are not simulated

## Roadmap

- Validate a full storm in game and tune the stage timings
- Enhanced SHVDN support for the prop spawn call

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- The project owner asked for storms that never hurt the player: WindAffectsPlayer defaults to false and the Shield makes the player and car collision-proof
- The project owner wanted Reality Engine V to hand over weather, wind and crowd during storms, hence the two override flags

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Extreme Weather is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
