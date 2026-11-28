# Ironflesh

A Mount & Blade II: Bannerlord (v1.5.7) mod that replaces the flat 100 HP everyone gets with Warband-style
asymmetric HP. A peasant has about 40-45 HP, a levy about 45-55, an elite knight about 75-85, a starting lord
about 88-90, and a maxed veteran hero about 130-140.

The name comes from Warband's Ironflesh skill, which added 2 HP per point.

Status: design done, including veteran growth, honourable battles and body shape (2026-11-28); project skeleton
builds (C# latest on net472), no gameplay code yet. Bannerlord.Harmony will become a required dependency. See:

- [docs/DESIGN.md](docs/DESIGN.md): how HP works in vanilla and in Dell'Arte Della Guerra, the formula, veteran
  growth and the honourable-battle rule, the body-shape term, the list of places that assume 100 HP, and C#
  sketches.
- [docs/PLAN.md](docs/PLAN.md): implementation steps and test checklist.

## Formula in short

- **Troops:** `clamp(36 + 0.6 × Level + bestMelee / 8, 35, 90)`. Here `bestMelee` is the highest of OneHanded,
  TwoHanded and Polearm.
- **Heroes:** `35 + 3×Vigor + Endurance + (0.8 × bestMelee + 0.2 × Leadership) / 15 + Body`, never below the
  troop formula for their level. Half of the vanilla HP perks are added on top. There is no cap.
- **Veteran growth (heroes):** `+1.48 × log2(1 + TotalXp/20000)` (at most about +25, since XP stops near level 62)
  and `+2.15 × log2(1 + battles/12.5)` (+5 at 50 battles, +10 at 300). Only honourable battles count: per side,
  enemy-to-own initial strength `D ≥ 0.5`, the enemy side had at least minimal strength (`E0 ≥ 3`), a real fight
  with a winner, and not a raid attack (village defenders count). A siege assault that was long (≥ 7 days) or
  gruesome (≥ 25% own losses) counts even when it was too easy (`D < 0.5`). A chat line shows "Battle difficulty: N (label)".
- **Body (heroes):** `12×(height − 0.5) + 10×(build − 0.5)`, about ±11, taken from a snapshot. Body edits after
  character creation are locked (face and hair stay editable), which needs Harmony.
- Athletics does not count.
- A hero is wounded at 20% of max HP instead of a flat 20.

## Target setup

- Bannerlord 1.5.7 (Steam, `D:\steam\steamapps\common\Mount & Blade II Bannerlord`)
- Dell'Arte Della Guerra (DADG) v0.1.0 beta. It changes damage and armour, not HP. Ironflesh has to chain with
  its models.

## Build and deploy

```powershell
dotnet build                      # writes Module\bin\Win64_Shipping_Client\Ironflesh.dll
.\deploy.ps1                      # build, then copy Module\ to <Game>\Modules\Ironflesh
.\deploy.ps1 -Action Uninstall
```

The game folder defaults to the Steam path; override with `-GameDir` or the `BANNERLORD_DIR` environment
variable. The project targets net472 (Bannerlord's runtime) with `LangVersion latest`; `Polyfills.cs` supplies
the compiler types .NET Framework lacks.

## Testing

See [docs/TESTING.md](docs/TESTING.md).

```powershell
dotnet test tests/Ironflesh.Tests          # layer 1: offline formula and decorator tests (no game needed)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -DryRun -SkipBuild -SkipUnitTests
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1    # layer 2: real in-game run
```

**Layer 2 run:**
- Steps: build, deploy `Modules\Ironflesh` and the temporary `Modules\IronfleshTests`, launch Bannerlord without
  the launcher, start a sandbox campaign by script, then write `out\test-runs\<run>\results.jsonl`.
- Steam must be running and the game must be closed.
- While the game runs, the script sets autosave off and display mode to windowed, and restores both afterwards.
- Exit codes: 0 pass, 1 test failures, 2 incomplete or harness error, 3 build or unit-test failure.
- Layer 2 has not yet run in game (unverified).
