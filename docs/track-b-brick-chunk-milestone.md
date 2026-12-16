# Track B milestone: the brick-chunk demo

A Unity scene in which one unit walks over terrain built from cubes. The camera snaps
through a ladder of zoom scales, from single cubes out to a world overview. The terrain sits
on a bricklayer-offset grid of 2 x 2 x 2-cube chunks, with hexes on the walkable surfaces. A
click on a hex commits a route, and the unit walks it a turn at a time, or on its own in live
mode. This note covers how to build it, run it and check it at this milestone.

## Prerequisites

| Need | Version | Used for |
|---|---|---|
| Unity Editor, Windows Standalone (Win64) build support | 6000.4.2f1 (`LedgeRPG/ProjectSettings/ProjectVersion.txt`) | the scene, the build, the player self-tests |
| .NET SDK | 10 (checked with 10.0.302). Libraries target `netstandard2.1`, tests `net10.0`, xUnit 2.9.2 | the rules libraries and the .NET tests |
| Sibling checkout `../MagiUnityTools` | tested at `e7de647e` | the Unity project: `LedgeRPG/Packages/manifest.json` loads `com.magi.unitytools` from it by a `file:` path |
| Sibling checkout `../LedgeBoardGame` | tested at `159349cc` | **only** `LedgeRPG.Adapter` and `LedgeRPG.Adapter.Tests`. Both are in `LedgeRPG.slnx`, so building the whole solution needs it too |

Both siblings sit next to this repo's folder (for example `Magi-AGI/LedgeRPG`,
`Magi-AGI/MagiUnityTools`, `Magi-AGI/LedgeBoardGame`). Other revisions of them may work, but
only the ones above were tested. The other Unity packages are pinned in
`LedgeRPG/Packages/manifest.json` (Input System 1.19.0, URP 17.4.0, uGUI 2.0.0). To change a
dependency, edit `LedgeRPG/depfile.yaml`, not the manifest.

## Where things are

- Scene: `LedgeRPG/Assets/Scenes/BrickChunkDemo.unity`. Its bootstrap object builds everything at run time.
- Scripts: `LedgeRPG/Assets/_Project/Scripts/Brick*.cs`, in the `Magi.LedgeRPG` assembly. The
  pure C# ones (no `UnityEngine`) are also compiled into the .NET tests, so there is one copy of each.
- Build entry: `Magi.LedgeRPG.EditorTools.LedgeRPGBuildEntry.BuildBrickChunkDemo`
  (`LedgeRPG/Assets/Editor/LedgeRPGBuildEntry.cs`). It builds this one scene, whatever is in Build Settings.
- Rules libraries: `LedgeRPG.Core`, `LedgeRPG.Lattice` and `LedgeRPG.Scaled` at the repo root. Their DLLs are
  committed under `LedgeRPG/Assets/Plugins/LedgeRPG/`.

## Build and run

In the Editor, open the scene and press Play.

The commands below are for **PowerShell**, one command per line. Run them from the repo root,
the folder that holds `LedgeRPG.slnx`. They assume Unity sits at its default Hub install path;
change that one path if yours differs. Logs and results go to a scratch folder. This line makes
it:

```powershell
New-Item -ItemType Directory -Force "$env:TEMP\ledgerpg-checks" | Out-Null
```

This builds the player in batch mode, without an Editor window. `| Out-Null` makes PowerShell
wait until Unity has finished:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.4.2f1\Editor\Unity.exe" -batchmode -nographics -silent-crashes -quit -projectPath "$PWD\LedgeRPG" -buildTarget Win64 -executeMethod Magi.LedgeRPG.EditorTools.LedgeRPGBuildEntry.BuildBrickChunkDemo -logFile "$env:TEMP\ledgerpg-checks\build.log" | Out-Null; "exit code $LASTEXITCODE"
```

The output is `LedgeRPG/Build/BrickChunkDemo/LedgeRPGBrickChunks.exe`, which git ignores. The
log ends with a `[LedgeRPGBuildEntry] RESULT Succeeded ...` line. Close any Editor that has
this project open first, or the batch build cannot take the project lock.

## Checks

**Player self-tests.** The built player drives its own input, checks itself, writes a JSON
report and exits. Exit code 0 means every check passed.

Headless, with no graphics device and no window:

```powershell
& "$PWD\LedgeRPG\Build\BrickChunkDemo\LedgeRPGBrickChunks.exe" -batchmode -nographics -logFile "$env:TEMP\ledgerpg-checks\selftest.log" --brickchunk-selftest --brickchunk-selftest-out "$env:TEMP\ledgerpg-checks\result.json" | Out-Null; "exit code $LASTEXITCODE"
```

Rendered: this run uses the GPU, adds pixel checks, and writes picture files to the capture
folder. It can bring up a window, so run it where that does not matter:

```powershell
& "$PWD\LedgeRPG\Build\BrickChunkDemo\LedgeRPGBrickChunks.exe" -batchmode -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$env:TEMP\ledgerpg-checks\render.log" --brickchunk-selftest --brickchunk-selftest-out "$env:TEMP\ledgerpg-checks\render-result.json" --brickchunk-selftest-capture "$env:TEMP\ledgerpg-checks\frames" | Out-Null; "exit code $LASTEXITCODE"
```

In the result JSON, `result` is `PASS` or `FAIL`, `checksPassed` counts the passes, and
`checks[]` lists every check.

**.NET tests.** One suite per line:

```powershell
dotnet test LedgeRPG.BrickChunks.Tests\LedgeRPG.BrickChunks.Tests.csproj "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
dotnet test LedgeRPG.Core.Tests\LedgeRPG.Core.Tests.csproj "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
dotnet test LedgeRPG.Lattice.Tests\LedgeRPG.Lattice.Tests.csproj "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
dotnet test LedgeRPG.Scaled.Tests\LedgeRPG.Scaled.Tests.csproj "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
dotnet test LedgeRPG.Adapter.Tests\LedgeRPG.Adapter.Tests.csproj "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
```

The last line needs `../LedgeBoardGame`. This runs all five at once, and needs it too:

```powershell
dotnet test LedgeRPG.slnx "-p:UnityPluginsPath=$env:TEMP\ledgerpg-checks\plugins"
```

Why `-p:UnityPluginsPath`: after every build, `Core`, `Lattice` and `Scaled` copy their DLL
into the committed `LedgeRPG/Assets/Plugins/LedgeRPG/`. At this milestone a fresh build came out
byte-different from the committed copies, so a plain `dotnet test` would modify tracked
files. Point the copy at a scratch folder, as above, unless you mean to update the committed
plugins.

Since round 19 those three builds are deterministic and path-mapped (`Directory.Build.targets`):
no drive path is written into the DLLs, and with the same .NET SDK a build anywhere comes out
byte-identical to the committed copies. The plugin `.pdb` files and their Unity `.meta` files are
ignored (`.gitignore`). A different SDK can still produce different bytes, so the scratch folder
stays the safe default.

Results at this milestone:

| Check | Result |
|---|---|
| .NET tests (SDK 10.0.302) | 308 / 308 passed: BrickChunks 164, Core 22, Adapter 19, Lattice 82, Scaled 21 |
| Player self-test, headless | PASS, 2338 / 2338 checks |
| Player self-test, rendered (D3D11, 1280 x 720) | PASS, 2957 / 2957 checks |
| .NET from a fresh clone, with no sibling repos next to it | 289 / 289 passed in the four self-contained suites. The Adapter suite needs `../LedgeBoardGame` |

## Controls

| Input | Does |
|---|---|
| Left click on the unit | select it, or deselect it |
| Left click on a hex, unit selected | commit a route there (the order, drawn dashed teal). The unit walks this turn's part at once |
| Enter (or the keypad's Enter) | end the turn: a new turn starts and the unit walks the next part of its order. Round 19: was Space. The key is one switch, `BrickControls.EnterEndsTurn` |
| Space | nothing: reserved, kept free for a possible jump or similar action |
| L | switch between turn-based and live (live: the order walks on by itself, turn after turn) |
| Esc, right click | cancel the order |
| W / A / S / D | pan the view |
| Middle-drag, Q / E, PgUp / PgDn | turn and tilt the view |
| Mouse wheel | up zooms in to the next finer scale, down zooms out |
| R / F | view home / view the unit |
| C / V | cut away one more floor from the top / show every floor |
| H | hide or show the info panels. The hint in the bottom-left corner stays on screen either way |

View inputs (pan, turn, zoom, cutaway, H) cost no movement and never change the order.

## Known limitations

These were seen in playtesting at this milestone. They have not been diagnosed or fixed yet:

- At the far corners of the map, and past its edges, the smallest steps of movement seem to get lost.
- In the same places the length of a turn seems to change, so the unit can walk very far in one turn.

Movement costs and turn allowances are provisional numbers, as the in-game panel says.
