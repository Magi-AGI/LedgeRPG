# Track B checkpoint: the a20 terrain trial on the x1 start board

An opt-in, view-only trial: the x1 start board's land is drawn as a smooth terrain mesh (the "a20" terrain study, fitted to this
board) instead of cubes. The cubes stay the rule surface. Picking, cells, links, the walker, the hex grid and the cutaway are unchanged
and still run on them. Without the flag the demo is unchanged.

This branch builds on `0232c48` (the rounds 17-38 checkpoint: encounters, planet prototypes, the cube planet, the Wheel, performance).
The trial adds new files only; no existing script was edited.

## Source

| Commit | What |
|---|---|
| `127ffc7` | the opt-in view (`Lane2A20Terrain.cs`), its shader, the terrain asset, and a test-only self-test |
| `26974a1` | the trial's label, at the bottom right, clear of the HUD panels |
| `25c32f2` | exact restore (a mesh gets its original indices back only if it still holds exactly what was written), restore on disable and destroy, the deck clipped exactly at the cutaway, depth yield 0.7 m, lifetime tests |
| `8794a72` | a destroyed mesh is skipped in restore; a stricter way-back test |

New files:
- `LedgeRPG/Assets/_Project/Scripts/Lane2A20Terrain.cs`: the view.
- `LedgeRPG/Assets/_Project/Resources/LedgeRPG/Lane2A20Terrain.shader`: URP, vertex colour, main light plus ambient probe; the cutaway
  clip and cut face; the depth yield.
- `LedgeRPG/Assets/_Project/Resources/LedgeRPG/lane2-a20-g11v3.bytes`: the mesh (35,124 vertices, 69,335 triangles), its baked colours,
  a ground-height grid for the cut cap, and per-vertex overhang flags. The format is in `Lane2A20Terrain.Load`.
- `LedgeRPG/Assets/_Project/Scripts/Lane2A20SelfTest.cs`: test only.

## Flags

| Flag | Default | Use |
|---|---|---|
| `--lane2-a20` | off | draw the a20 terrain on the x1 start board's land (with `--cube-planet --scaled`) |
| `--lane2-a20-selftest` (+ `--lane2-a20-selftest-out FILE`, `--lane2-a20-selftest-capture DIR`) | off | test only: plays the board through the production input path (virtual mouse and keyboard), with or without `--lane2-a20` |

Build as in `track-b-brick-chunk-milestone.md` (`LedgeRPGBuildEntry.BuildBrickChunkDemo`). Then:

    LedgeRPGBrickChunks.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 --cube-planet --scaled --lane2-a20

The same line without `--lane2-a20` is the original, for comparison. There is no in-game key to switch the look; the A/B is two
launches.

## Where to try it

1. **H** hides the info panel.
2. **The bridge deck:** point at the rock bridge just up and to the right of the unit (its hexagon lights up), left-click, then Enter
   until the unit stands on the deck.
3. **The underpass:** **PgUp** three times, then **C** four times (the cutaway down to just above the road), point at the road under
   the deck, click, and Enter until the unit stands under the deck.
4. **Back:** **V** turns the cutaway off, **PgDn** three times. The trial shows at x1 only: wheel out to see the cubes.

## How it works

- **Hiding the cubes:** after each terrain commit, the drawn cube triangles over the board's land (31 x 24 m) are made zero-area. The
  index count and order are kept, so the demo's per-face records still line up.
- **Restoring them:** they come back exactly when the view leaves x1, the view is switched off, or the component is disabled or
  destroyed. A mesh the demo has rebuilt since is left as built.
- **The mesh:** the a20 method (a continuous density field with erosion, soil and rock layers, beds and joints, polygonised by marching
  cubes) fitted to this board's own floors, road cells and 2 x 2 m deck. Its material is baked into vertex colours.
  - It sits within a few tenths of a metre of the cube tops: on the board's land, median 0.00 m, 83% of columns within 0.5 m and 96%
    within 1 m.
- **Placement:** checked at load against the board's own patch corner, drawn through the demo's floating origin.
- **The cutaway:**
  - the ground is clipped 0.25 m above the cut, with a flat cap where it rises above it;
  - overhangs (the deck) are clipped exactly at the cut.
- **The depth yield:** the surface is depth-tested 0.7 m further along each view ray (its screen position is unchanged), so the hex
  lines and the unit stay visible where it runs a little above the cube tops.

## Verification at this checkpoint

**The a20 self-test** (hidden players, the same scripted inputs):

| Run | Result |
|---|---|
| no flag | 9/9 |
| `--lane2-a20` | 20/20 |

The `--lane2-a20` run covered:
- the deck pick and the move onto it;
- C down to the road, the road pick under the deck, and the move under it;
- V;
- a terrain commit while on;
- the switch off, with the restored indices identical to a fresh build by the demo (28 renderers; none missing or extra);
- on again;
- the component's own disable;
- the wheel out of x1 and back.

The unit's feet measured +0.31 m (start), 0.00 m (deck) and -0.08 m (road under the deck) from the drawn surface.

**The stock self-test,** `--cube-planet --scaled --cube-selftest`, flag off: 96/104. That is identical to a build of `0232c48` without
this work: the same 8 failures, which this trial did not introduce. One earlier run of the same check set missed a timing-sensitive
check ("fast return") once; it passed on the two later runs.

Not covered: a hand at the controls in a window, walk mode, frame rate, and clearance at body width along the whole path.

## Known limitations

- **Hex lines:** where the smooth ground runs more than about 0.7 m (along the view) above the cube tops, a line is hidden. About 3-5%
  of the board's land columns sit 0.45-0.6 m or more above. Conversely, a line or the unit can show through a rock lip.
- **Clicks follow the cubes,** not the drawn rock. The lit hexagon is the true answer.
- **The cut face** is a flat cap in 0.2 m steps.
- **Coverage:** the board's land only, at x1 only; the sea around it and every other level are the game's cubes.
- **Not carried over** from the study: grass, sky, bump detail, shadows and the game's cube-material colours (sand, red, grey).
- **The landform is a fit:** it is regenerated on this board's floors, road and deck. It is not the study's own arch and channel.
- **Cost:** the cube-hiding pass runs once per terrain commit on the main thread. It was recorded (not timed) at about 4-10 ms in hidden
  runs.
