# Extreme Weather - architecture

## The problem

Los Santos has no weather beyond clear/rain/thunder cycles. Extreme Weather adds a hurricane season (named storms
with advisories, landfall, eyewall, calm eye, reverse wind) and EF0-EF5 tornadoes, with the consequences a city
would see: wind that moves vehicles and debris, storm surge, power cuts, evacuation jams, boarded shops and fallen
palms. It is one SHVDN3 script (`ExtremeWeather.HurricaneScript`, split in partial-class files).

## Files

| File | Role |
| --- | --- |
| `src/StormRules.cs` | Pure meteorology and physics, no GTA types (unit tested): Saffir-Simpson categories, wind-pressure relation, inland decay, Rankine vortex wind field, rain profile, surge height, grid failure, EF scale, tornado air velocity, season/formation odds, palm lean, sea-rectangle spill |
| `src/HurricaneScript.cs` | Entry script: config, storm life cycle and stages, bulletins and HUD, keys, shared flags |
| `src/HurricaneForces.cs` | What wind does to things: debris, street furniture, side push on vehicles, knockdown, drowned engines |
| `src/Tornado.cs` | Tornado funnel (smoke columns on invisible anchors), Rankine vortex with inflow and updraft |
| `src/SeaLevel.cs` | Real flooding: raises the game's own water rectangles |
| `src/HurricaneCity.cs` | Evacuation, boarded windows, empty streets, aftermath report |
| `src/Palms.cs` | Map palms lean downwind |
| `src/Shield.cs` | Player/vehicle protection |
| `tests/StormTests.cs` | Test bench for `StormRules` |

## Main loop

A storm is simulated in virtual kilometres with Los Santos at the origin. It forms south-west offshore, is aimed at
the coast with a random miss distance, and advances with a time compression (`[Storm] TimeCompression`, default 75:
one storm hour in 48 real seconds). Each tick `HurricaneScript` computes the vortex wind at the player position
from `StormRules`, derives a stage (Forming, Watch, Warning, OuterBands, Eyewall, Eye, BackEyewall, Leaving,
Aftermath), posts a bulletin when the stage changes and then applies weather, wind, forces and city behaviour.
Past the coastline the storm weakens with an exponential inland decay. A hurricane can start on its own in the
June-November season (peak September, by game date) or with Ctrl+N; Ctrl+N again speeds up x6 then ends it.
Ctrl+B spawns a demo tornado of increasing rating. Supercell tornadoes can also appear April-July.

## Key design decisions

- **Physics in a GTA-free file.** `StormRules` has no game dependency, so formulas are tested outside the game
  (72 checks) and tuned without launching GTA.
- **Real vortex, not scripted weather.** Wind at a point is a modified Rankine vortex, counter-clockwise with a
  20 degree inflow, stronger right of the track. That gives a calm eye and a reversed wind on the back eyewall
  without special cases.
- **Cheap on a laptop GPU.** Forces are applied to nearby entities only, the sea level is updated every 200 ms and
  debris is capped by `[Wind] MaxDebris`.
- **Hand-over instead of fighting other mods.** While a storm runs the mod sets two AppDomain flags so Reality
  Engine V can give up weather, wind and crowd control (see Interop).
- **Everything reversible.** Weather, palm matrices and sea rectangles are restored when the storm ends or the
  script is aborted.

## Real flooding (SeaLevel)

GTA keeps its water (`water.xml`) in memory as an array of 28-byte rectangles with a height each. `SeaLevel.cs`
locates that array with a byte pattern scan and writes new heights/bounds only after the array passes several checks
(plausible count, rectangles that look like water, a cross-check with the game's own water-height query). The
pattern and layout come from the knowledge of FiveM's runtime water natives (credited in a source comment); no FiveM
code is included. Every byte changed is put back when the storm ends or the script stops, and a replaced array (e.g.
when entering Cayo Perico) makes the mod forget it. If the game build does not match, the feature disables itself and
the surge is limited to waves and flooded engines (`[Coast] RealFlood` can also be set to false).

## Player safety

The project owner's rule is that hazards never kill the player. With `[General] WindAffectsPlayer = false` (default)
wind and tornado forces skip the player and the player's vehicle, and the storm hurts NPCs only. `Shield.cs` also
makes the player and the current car collision-proof (`IsCollisionProof`) while a storm is near (wind >= 18 m/s or
within 3 x core radius + 80 m of a tornado), so flung debris and cars cannot hit them, and removes the proof when
the storm is no longer near. It sets one flag only, on the player and the current car, and clears it only if this mod
set it. Drowned-engine damage skips the player's car. Setting `WindAffectsPlayer = true` lets the wind push, slow and
knock down the player: this is an explicit opt-in.

## Interop (AppDomain keys)

- `LS_WEATHER_OVERRIDE` (bool): true from the moment a storm forms (and while any tornado exists), false when it ends.
- `LS_POPULATION_OVERRIDE` (bool): true from the Warning stage, when the storm decides who is outside, false at the end.

Reality Engine V (not a dependency) reads them. Nothing is read by this mod.

## Game-engine facts relied on

- GTA's wind visual (trees, flags, rain angle) maxes out at 12, so palm leaning rotates the world matrix itself.
- Sea rectangles are axis-aligned, whole-metre, int16 in memory.
- Density natives last one frame, so crowd control is renewed every tick during the storm.

## Test bench

`tests/StormTests.cs` compiles with `src/StormRules.cs` only. It checks categories and pressure, wind field shape
(eyewall maximum, outward decay, counter-clockwise with inflow, calm centre), rain and stage ordering, surge scale,
physics (drag, side push, walking into the wind), EF scale and climatology, tornado velocity field, season odds,
sea-spill geometry (never into another rectangle) and palm lean.

## Limitations

- The game was started on four sessions but no storm event is logged: the full storm sequence has not been
  validated in the logs.
- `RealFlood` depends on a memory pattern for one game build and disables itself on mismatch.
- Legacy SHVDN3 only: the Enhanced compile probe fails on `GTA.Prop.Create`.
- Interiors are not simulated.
