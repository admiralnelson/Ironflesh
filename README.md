# Ironflesh

A Mount & Blade II: Bannerlord (v1.5.7) mod that replaces the flat 100 HP everyone gets with Warband-style
asymmetric HP. A peasant has about 40-45 HP, a levy about 45-55, an elite knight about 75-85, a starting lord
about 88-90, and a maxed veteran hero about 130-140.

The name comes from Warband's Ironflesh skill, which added 2 HP per point.

Status (2026-11-28): PLAN steps 2-7 are built. Steps 2-5 (HP formulas, perk scaling, custom battle, wounded limit,
clamp, Veteran counter) have passed in-game tests. Steps 6-7 (body snapshot with `ironflesh.json`, Harmony body
lock) pass the offline tests and have in-game tests written, but have **not run in game yet**. Bannerlord.Harmony
is a required dependency. See:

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
- **Body (heroes):** `12×(height − 0.5) + 10×(build − 0.5)`, about ±11 by default. It is computed from a snapshot
  of the sliders, taken once per hero, and can be tuned in `ironflesh.json` (see below). After character creation,
  Harmony locks height, build, weight, race and gender; face and hair stay editable.
- Athletics does not count.
- A hero is wounded at 20% of max HP instead of a flat 20.

## Configuration: `ironflesh.json`

`Modules\Ironflesh\ironflesh.json`, next to `SubModule.xml`, tunes the body-shape term. It is read once when the
game starts, so restart the game after editing it. Each hero's sliders are snapshotted once, and the settings are
applied on that snapshot, so changing the file never takes a new snapshot. For each slider (0..1, as in the
character editor):

```
effective = clamp(slider + offset, 0, 1)
HP       += points × (effective − 0.5)
```

| Key | Slider | Default | Range |
|---|---|---|---|
| `body.height.offset` / `.points` | Height | 0 / 12 (−6..+6 HP) | −1..1 / 0..50 |
| `body.build.offset` / `.points` | Build (muscle) | 0 / 10 (−5..+5 HP) | −1..1 / 0..50 |
| `body.weight.offset` / `.points` | Weight (fat) | 0 / 0 (off) | −1..1 / 0..50 |
| `body.normaliseHeightByGender` | centres each gender's height on its median first | `false` | true/false |

Example: `"height": { "offset": 0.6 }` makes an average height (0.5) count as the maximum (1.0, +6 HP). If a key
is missing, its default is used. JSON comments and keys starting with `_` are ignored. A missing file, invalid
JSON, a wrong type or an out-of-range value never crashes the game: Ironflesh uses the default, or clamps the
value, and writes a `[Ironflesh] Config:` line to the game log (`rgl_log_*.txt`). `deploy.ps1` replaces the whole
module folder, so keep your edits in the repo's `Module\ironflesh.json`, or copy the file back after a deploy.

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
- Layer 2 has run in game for steps 2-5 (19 tests pass); the step 6-7 tests (`body_snapshot`, `body_config`,
  `body_lock`, `body_death_cleanup`, `body_new_hero`, and the body checks in `hero_hp_fresh`, `veteran_death_cleanup`
  and `veteran_save_roundtrip`) have not run yet.

## License

WTFPL v2. See `LICENSE`.
