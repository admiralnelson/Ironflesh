# Ironflesh automated testing

Status (2026-11-28): layer 1 (§1.1) is built and passes (190 tests after PLAN step 5, 230 after steps 6-7, `dotnet test tests/Ironflesh.Tests`). Layer 2 is built: the module `tests/IronfleshTests` (§3 and §5) and the runner `tools/Invoke-IronTest.ps1` (§4) compile with 0 warnings. **In game, the 14 tests from before PLAN step 5 have run and pass** (2026-11-28, about 2 minutes per full run): `harness_loaded`, `model_is_wrapper`, `new_hero_hp`, `troop_hp_fresh`, `hero_hp_fresh`, `explained_lines`, `wounded_limit`, `heroes_clamped`, `wounded_cache_sync`, `party_perk_scaling`, `hp_clamp`, `wounded_cache_resync`, `campaign_battle_hp` (a player battle against spawned looters, §3.6 as built) and `custom_battle_hp`. General campaign driving (`CampaignDriver`) and `smoke_dadg` are design only. The PLAN step 5 in-game tests (`veteran_seeding`, `veteran_death_cleanup`, `veteran_player_battle`, `veteran_ai_battle`, `veteran_save_roundtrip`, §5.2) compile and appear in the `-DryRun` plan (a dry run prints the plan and runs no test); they have **not run in game**. `hero_hp_fresh` changed with step 5, and `explained_lines` now also sees the seeded "Veteran (battles)" line; neither has run since. Claims come from the decompiled 1.5.7 code, the Bannerlord-RE kit-test harness, or a throwaway probe. Unverified points are marked **(unverified)**.

Citation prefixes follow `DESIGN.md`. Files cited without a prefix have a unique name under `<RE>/out/decompiled`. Extra prefixes:

| Prefix | Path |
|---|---|
| `KT/` | `<RE>/tools/kit-test/` (`Invoke-KitTest.ps1`, `README.md`, `src/Brd.KitTest/KitTestSubModule.cs`) |
| `WS/` | `D:\steam\steamapps\workshop\content\261550\` |
| `Logs/` | `C:\ProgramData\Mount and Blade II Bannerlord\logs\` |

---

## 1. Two layers

- **Layer 1: offline unit tests.** These run with `dotnet test` and need no engine. They cover the pure formula functions, which take only primitive inputs. Cases are table-driven, and the expected values come from the `DESIGN.md` tables. They are fast and run on every build.
- **Layer 2: in-game tests.** These launch the real game with an `IronfleshTests` module that drives it. They cover anything that needs `Game.Current`, `Campaign.Current`, `DefaultSkills`, models, missions or saves. They are slow (minutes), so run them before a commit or a release.
- **Why the split.** `DefaultSkills` and `DefaultCharacterAttributes` read `Game.Current`, which is null offline (`DefaultSkills.cs:43-45`, `DefaultCharacterAttributes.cs:19`). `new DefaultCharacterDevelopmentModel()` throws at `Campaign.Current.Options` (`DefaultCharacterDevelopmentModel.cs:75-79,102`). As a result, `AsymHpCharacterStatsModel.MaxHitpoints` throws offline through `TroopCore` → `BestMelee` → `DefaultSkills`. The probe asserts this throw.

### 1.1 Offline layer

**Feasibility (probed).**
- `dotnet test` (SDK 10.0.400) builds and runs a net472 xUnit project that loads the real game DLLs. The adapter reports "64-bit .NET Framework 4.8.4811.0".
- The probe has 16 tests: 13 pass and 3 fail as expected (two `Game.Current` reads, one `Campaign.Current.Options` read).
- Probe location: `%TEMP%\ifl_probe` (temporary).

**What works without the engine:**
- `MathF.Clamp` and `MathF.Round(float)`. `Round` is `(int)Math.Round(f)`, which rounds halves to even (`MathF.cs:154-157`).
- `new TextObject(string)` (`TextObject.cs:68-73`).
- `ExplainedNumber`: `Add`, `LimitMin` and `ResultNumber` (`ExplainedNumber.cs:197-209`).
- `new CharacterObject()` and `new BasicCharacterObject()`, but not `GetSkillValue` (`CharacterObject.cs:331-334,676-681`).
- The `AsymHp` static constructor.
- `new AsymHpCharacterStatsModel()` and its forwarding to a fake base model. `CharacterStatsModel` has exactly 4 abstract members.

**Traps:**
- `TextObject.ToString()` swallows every exception and returns `"Error at id: …"` (`TextObject.cs:180-188`). A test that only checks "does not throw" proves nothing, so assert the exact string.
- `new Hero().GetAttributeValue` was only probed with a null key. Real keys need `DefaultCharacterAttributes` (`CS/Hero.cs:1289-1295`).
- `Game.Current`'s setter is internal and raises `OnGameCreated` (`Game.cs:77-84`). Do not fake it.
- `MightyBlowShare`, `HeroCore(Hero)` and `BestMelee` are not offline-capable (`src/Ironflesh/AsymHp.Game.cs`).
- CampaignSystem was not searched for `DllImport`/`extern` **(unverified)**.

**Refactor (done):**
- `AsymHp` is split into `AsymHp.Math.cs` (constants and pure functions) and `AsymHp.Game.cs` (adapters, providers, `MightyBlowShare`). It is one `internal static partial class`, so the constants stay in one place (AGENTS.md rule).
- Pure signatures:
  - `TroopCore(int level, int melee)`
  - `HeroCore(level, vigor, endurance, bestMelee, leadership, body, social, presence)` (social is added only when `presence` is true)
  - `HeroPerkShare`, `VeteranXp`, `VeteranBattles`
  - `BodyTerm(h, b, w)` and, since step 6, `BodyTerm(h, b, w, BodyConfig, isFemale)`, `ApplyOffset`, `SanitiseSlider`, `NormaliseHeight`, `ManagedHeight01`, `BodyKeysDiffer`; `WoundedLimit`
  - `Difficulty`, `TroopPower`, `HeroPower`

  They do not clash with the existing `TroopCore(BasicCharacterObject)`, `HeroCore(Hero)` and `BodyTerm(Hero)` overloads. For a hero, `CharacterObject.Level` returns `HeroObject.Level` (`CS/CharacterObject.cs:196-203`).
- `StrengthSmoothing = 10` and `DCap = 10` are in `AsymHp.Math.cs` because `Difficulty` needs them. Step 5 added the honour rule there as `BattleRule.Evaluate(BattleFacts) -> BattleOutcome` (verdict, D, hard siege, weight) with `DMin = 0.5`, `MinEnemyStrength = 3`, `MinCasualtyStrength = 0`, `SiegeLongDays = 7`, `SiegeGruesomeFrac = 0.25` and `GreatOddsWeight = 1.0`, plus `DifficultyLabel` and the seed helpers `AgeSeed`, `SeedOccupation`, `StatisticsSeed`, `PlayerLooksVeteran` and `MainHeroSeed`. Tested in `BattleRuleTests` and `VeteranSeedTests`; `VeteranSeedTests` also constructs `IronfleshVeteranBehavior` offline (instance, `ResetState`, `SyncData` keys through a fake `IDataStore`). `RecentBufferTests` cover the ring buffer behind the behaviour's test surface (`MessagesSince`, `BattlesSince`).
- Optional: move the `ExplainedNumber` assembly in `MaxHitpoints` into a pure helper. The "Constitution" and "Perks (scaled)" lines would then be testable offline. Until then they belong to layer 2.

**Test project (`tests/Ironflesh.Tests/Ironflesh.Tests.csproj`):**
- Targets net472 and is added to `Ironflesh.slnx`.
- Uses a `ProjectReference` to `src/Ironflesh/Ironflesh.csproj` (works; the probe had used a copied DLL via HintPath). Building it also builds Ironflesh into `Module/bin/Win64_Shipping_Client`, which is harmless: only `Ironflesh.dll` and `.pdb` land there.
- Uses the same `GameDir` property. References Library, Localization, Core, CampaignSystem, ObjectSystem, SaveSystem **and MountAndBlade** with `Private=true`. Without MountAndBlade, anything touching `IronfleshSubModule` or `Assembly.GetTypes()` fails. Since step 6 it also copies the game's `Newtonsoft.Json` and `TaleWorlds.ModuleManager` (for `IronfleshConfig`); `0Harmony` is not needed offline because no test touches `BodyLockPatch`.
- Packages (all in the local NuGet cache): `Microsoft.NET.Test.Sdk 18.12.0`, `xunit 2.9.3`, `xunit.runner.visualstudio 3.1.5`.
- Ironflesh has `<InternalsVisibleTo Include="Ironflesh.Tests" />` in its csproj, because `AsymHp` is internal.
- Run with `dotnet test tests/Ironflesh.Tests`. `deploy.ps1` copies only `Module/` (lines 14, 39-45), so tests are never deployed.

**Cases (all recomputed independently):**
- **`TroopCore(level, melee)`**, the 16 table values:
  - (1,20) 39 · (6,40) 45 · (6,45) 45 · (6,55) 46
  - (11,40) 48 · (6,65) 48 · (6,100) 52 · (12,90) 54
  - (16,120) 61 · (21,150) 67 · (26,190) 75 · (36,145) 76
  - (26,205) 77 · (36,180) 80 · (31,200) 80 · (31,240) 85
  - Edge cases: (0,0) 36; (30,300) 90, the cap from `TroopMax` (`AsymHp.Math.cs`); (25,180) 73.5 → 74; (24,180) 72.9 → 73.
  - Add `MathF.Round(72.5f) == 72`. 73.5 → 74 does not tell half-to-even apart from away-from-zero; only 72.5 does.
- **`HeroCore`** (body 0):
  - New player: 49.267 → 49.
  - Mid player: 67.067 + 15 × 0.5 = 74.567 → 75.
  - DADG lord: 72.9 → 73 (troop floor wins).
  - Maxed fighter: core 91 → HP 107 at every level, including L62.
  - Maxed player: 95 → 111. With Presence on: 105 → 121.
  - `HeroPerkShare(10, 15)` = 0.
- **Level XP totals** (loop from `DefaultCharacterDevelopmentModel.cs:81-92`):

  | Level | Total XP | `VeteranXp` |
  |---|---|---|
  | 1 | 1 | 0.0001 |
  | 5 | 12,209 | 1.017 |
  | 10 | 79,784 | 3.432 |
  | 14 | 225,940 | 5.358 |
  | 24 | 1,842,002 | 9.680 |
  | 25 | 2,234,392 | 10.089 |
  | 30 | 5,758,047 | 12.098 |
  | 40 | 36,510,511 | 16.036 |
  | 50 | 227,181,147 | 19.938 |
  | 62 | 2,027,685,990 | 24.612 |

  Also `VeteranXp(int.MaxValue)` = 24.734, and a negative input gives 0.
- **`VeteranBattles`:** 0 → 0, 50 → 4.992, 60 → 5.453, 300 → 9.984, 1000 → 13.631, 3000 → 17.013.
- **Hero totals:**
  - L24 lord 88.03; L25 lord 89.04; maxed L30 133.08; L40 140.67.
  - L62, 3000 battles, Presence on: **162.75 with TotalXp = `int.MaxValue`** (DESIGN table line 281), or 162.62 with the L62 total. Each test must name which input it uses.
  - With body +11: 173.75.
- **Strength:** `TroopPower(1)` 0.66, `TroopPower(3)` 1.30, `HeroPower(1)` 0.99, `HeroPower(20)` 3.84, `HeroPower(30)` 5.40.
- **`Difficulty(E0, F0)`** (inputs from the DESIGN §4.3.2 worked examples: L1 hero 0.99, looter/recruit 0.66, tier 3 1.30): (3.96, 0.99) 1.2702 · (13.2, 0.99) 2.1110 · (3.96, 7.59) 0.7936 · (13.2, 26.99) 0.6272 · (0.66, 0.99) 0.9700 · (6.6, 78) 0.1886 · (13.2, 260) 0.0859 · (6.6, 650) 0.0252 · (130, 780) 0.1772 / (780, 130) 5.6429, and the cap of 10. Tolerance is 1e-4. (Corrected 2026-11-28: the lord side was listed as 5.643, but 790/140 = 5.642857 is outside 1e-4 of it. The tier-3 F0 of the 20-troop case is 26.99, player included; with 27 it would be 0.6270.)
- **`BodyTerm`** (build 0.2 / 0.5 / 0.8): short −6.6 / −3.6 / −0.6, average −3 / 0 / +3, tall +0.6 / +3.6 / +6.6, extremes ∓11 (DESIGN.md:723).
- **`WoundedLimit`:** 42 → 8, 111 → 22, 133 → 27, 1 → 1.
- **Decorator with a fake base model:**
  - `MaxCharacterTier`, `GetTier` and `WoundedHitPointLimit` (with `ScaledWoundedLimit = false`) forward to the base model.
  - `MaxHitpoints` offline must throw. This documents the boundary; the real value is tested in layer 2.

---

## 2. Launching the game

### 2.1 Recommended path

- Start `Game/bin/Win64_Shipping_Client/Bannerlord.exe` directly. Steam must be running and the working directory must be `bin\Win64_Shipping_Client`.
- **Why the working directory matters.** `Starter.Library.Program.Main` loads `TaleWorlds.DotNet.dll` by relative path (Program.cs:36). It joins args and calls `MBDotNet.WotsMainDotNet` (:42-48, 67). On failure it writes `starter_log.txt` and returns 25 (:29, 58, 65).
- **Arguments:** `/singleplayer _MODULES_*A*B*...*_MODULES_`.
  - This is the exact format the launcher builds: `GameTypeArgument + " " + ModuleListCode + ContinueGameArgument` (`LauncherUI.cs:46`, `LauncherVM.cs:70,81`, `LauncherModsVM.cs:27-40`).
  - The list is parsed by `Utilities.GetCommandLineModuleNames()` (`Utilities.cs:302-318`) and `GetModulesNames()` (:240-243).
- **Proven so far.** Kit-test ran this path with official modules plus one local module. Logs `rgl_log_7964` and `watchdog_log_7964` show a clean `Managed Interface deleted.` (KT/Invoke-KitTest.ps1:149-153).
- **Not proven.** No logged run on this machine passed a workshop Id such as `Bannerlord.Harmony`. Workshop loading by Id rests on code reading only **(unverified)**.
- **Do not:**
  - edit `LauncherData.xml`, which only the launcher's `UserDataManager` reads (`UserDataManager.cs:12,30`);
  - use Steam `-applaunch`, because the managed launcher shows its UI unless `/runtest` is set (Launcher Program.cs:46-55, 98-100), and Steam's argument prompt is **(unverified)**;
  - use `/runTest` (2.4);
  - use `/continuegame`, which loads `LatestSaveGameName` (`SBV/SandBoxViewSubModule.cs:253-280`).

### 2.2 Module list and order

**How the engine loads the list:**
- `Module.Initialize` (`MB/Module.cs:252-280`) runs `ProcessApplicationArguments` (257), then `LoadPlatformServices` (261-264), then `InitializeModules` (266), then `LoadSubModules` (271-272).
- `InitializeModules` (`ModuleHelper.cs:101-139`) matches Ids case-insensitively, in command-line order. It skips missing Ids silently (:120-130).
- There is no managed dependency or version check (apart from a NavalDLC check, 110-117). Load order is the command-line order, so the runner must write it correctly.
- Physical modules come before workshop modules when an Id exists in both.

**Vanilla order.** Harmony goes first. Its `ModulesToLoadAfterThis` lists Native, SandBoxCore, Sandbox, StoryMode and CustomBattle (WS/2859188632/SubModule.xml:13-19). `GetDependentModulesOf` (`ModuleHelper.cs:268-281`) therefore sorts it ahead of Native.

**Profiles:**

| Profile | Module string |
|---|---|
| `default` | `_MODULES_*Bannerlord.Harmony*Native*SandBoxCore*CustomBattle*Sandbox*StoryMode*Ironflesh*IronfleshTests*_MODULES_` |
| `dadg` | `_MODULES_*Bannerlord.Harmony*Bannerlord.UIExtenderEx*Native*SandBoxCore*CustomBattle*Sandbox*StoryMode*DellarteDellaGuerra*Ironflesh*IronfleshTests*_MODULES_` |

Ironflesh comes after DADG so that its `OnGameStart` wraps DADG's models (AGENTS.md).

**Workshop modules on this machine:**

| Folder | Id | Version |
|---|---|---|
| 2859188632 | `Bannerlord.Harmony` | v2.4.2.248 |
| 2859222409 | `Bannerlord.UIExtenderEx` | v2.13.3 |
| 2859232415 | `Bannerlord.ButterLib` (needs `BLSE.AssemblyResolver`) | v2.12.0 |
| 2859238197 | `Bannerlord.MBOptionScreen` | v5.13.1 |

**DADG (`dadg` profile):**
- DADG requires UIExtenderEx **v3.0.3** and NavalDLC v1.3.7 (DADG/SubModule.xml:12-19). The installed UIExtenderEx is v2.13.3, and NavalDLC is not installed.
- The managed loader will not block DADG, but whether DADG's code works in this setup is **(unverified)**.
- `DellarteDellaGuerra.Integration.cs` references UIExtenderEx, so always include it with DADG.
- Keep `dadg` disabled until UIExtenderEx v3.0.3+ is installed. DADG has never been run directly.

### 2.3 Steam and workshop discovery

- `LoadPlatformServices` loads `TaleWorlds.PlatformService.Steam.dll` (`Module.cs:812-862`).
- `SteamPlatformServices.Initialize` needs `SteamAPI.Init()`, then registers `SteamModuleExtension` (`SteamPlatformServices.cs:98-114`).
- The extension enumerates **subscribed** items only (`SteamModuleExtension.cs:16-30`), and `GetPlatformModules` reads their SubModule.xml files (`ModuleHelper.cs:433-467`).
- So Steam must be running and the items must be subscribed. `steam_appid.txt` (261550) is already in `bin\Win64_Shipping_Client`.
- The native engine also scans workshop folders itself (rgl_log_7964 ~lines 16-44). How it finds them is **(unverified)**.

### 2.4 Why not `/runTest`

- `TestContext.RunTestAux` dereferences `TestCommonBase.BaseInstance` (`TestContext.cs:23`). Nothing derives from `TestCommonBase`, and nothing assigns `_baseInstance` (`TestCommonBase.cs:31,61-64`), so it throws a `NullReferenceException`.
- When native code calls `Module.RunTest` is **(unverified)**. Its only caller is `CoreCallbacksGenerated.Module_RunTest`, line 1135.
- `AsyncRunner` runs on a separate thread (`TestContext.cs:56-66`), which is unsafe for game calls.
- The reports disagree on whether `/runTest` skips platform services, and with them workshop modules:
  - `TestModeEnabled` is assigned at `Module.cs:280`, after the check at 261.
  - The only other setter is `TestContext.RunTestAux` (:24).
  - So on the managed side the skip does not happen at startup, unless native code calls `RunTest` first **(unverified)**.
- The NRE alone rules `/runTest` out.

### 2.5 Intro, splash and focus

- **Splash video.** It plays on the first main-menu entry and is skipped only when a file is missing or a debugger is attached (`Module.cs:663-687`). There is no command-line skip, so the runner waits it out. Main menu was measured at 25-64 s after module load (KT/README).
- **Campaign intro video.** Outside development mode, `SandBoxGameManager.OnLoadFinished` pushes it, with `LaunchSandboxCharacterCreation` as the delegate (`SandBoxGameManager.cs:113-131,163-167`). Two ways past it:
  - Read the protected `_videoPlayerView` from `ScreenManager.TopScreen as VideoPlaybackScreen` by reflection and call `StopVideo()`. On the next frame the screen calls `OnVideoFinished()` once (`VideoPlaybackScreen.cs:11-13,29-36`). Do not call `VideoPlaybackState.OnVideoFinished()` (:40-44) directly: it would fire twice **(unverified at runtime)**.
  - Or subclass `SandBoxGameManager`, which is not sealed (:19), and override `OnLoadFinished` **(unverified at runtime)**.
- **Focus loss.** `StopGameOnFocusLost=True` (BannerlordConfig.txt:31) pauses the map and missions (`MapScreen.cs:509`, `MissionGauntletSingleplayerEscapeMenu.cs:69`). Set `BannerlordConfig.StopGameOnFocusLost = false` in memory (as `ManagedOptions.cs:370` does) and never call `Save()`.
- **Display.** Kit-test switches `display_mode` to 1 (1280x720 windowed) and restores it afterwards. The current value is `display_mode = 0`.

### 2.6 Trigger

- `ProcessApplicationArguments` ignores unknown tokens (`Module.cs:337-426`). Native handling of unknown tokens is **(unverified)**, so do not add custom args.
- Use an environment variable `IRONFLESH_TEST_JOB=<abs path to job.txt>`, inherited through `Process.Start`. Without it, `IronfleshTests` does nothing. This makes an accidental deploy harmless.
- No managed switch runs console commands at startup. The only hook, `GameStateManager.StateActivateCommand`, is set only by the CPU benchmark (`CPUBenchmarkMissionLogic.cs:1119,1133`). Call APIs directly.

---

## 3. `IronfleshTests` module

### 3.1 Layout

```
tests/IronfleshTests/
  IronfleshTests.csproj         net472, GameDir, Private=false refs (Core, Library, Localization, Engine,
                                MountAndBlade, CampaignSystem, ObjectSystem, SaveSystem, SandBox, SandBox.View,
                                MountAndBlade.CustomBattle, ScreenSystem), ProjectReference Ironflesh (Private=false)
  Module/SubModule.xml
  src/IronfleshTestsSubModule.cs   entry points, step runner
  src/Runner/Step.cs               Step / StepResult / ITest
  src/Runner/ResultWriter.cs       JSON-lines writer, done marker
  src/Driver/MenuDriver.cs         new campaign, load save, custom battle, EndGame, quit
  src/Driver/CreationDriver.cs     video skip, character creation
  src/Driver/CampaignDriver.cs     time skip, battles, save
  src/Tests/*.cs                   one class per test
```

Model the module on kit-test (KT/src/Brd.KitTest/KitTestSubModule.cs). Assembly locations (checked 2026-11-28): `TaleWorlds.ScreenSystem.dll` in `bin\Win64_Shipping_Client`, `SandBox.View.dll` in `Modules\SandBox\bin\...`, `TaleWorlds.MountAndBlade.CustomBattle.dll` in `Modules\CustomBattle\bin\...`.

**As built (2026-11-28, not yet run in game):**
- References, all `Private=false`: CampaignSystem, Core, DotNet (the compiler needs it for `MBSubModuleBase`'s base type), Engine, Library, Localization, MountAndBlade, ObjectSystem, SaveSystem, ScreenSystem, Newtonsoft.Json, `0Harmony` (from the Bannerlord.Harmony workshop folder, `HarmonyDir` as in src/Ironflesh; since PLAN step 7, for `Harmony.GetPatchInfo` in `body_lock`), SandBox and `TaleWorlds.MountAndBlade.CustomBattle` (`Modules\CustomBattle\bin\Win64_Shipping_Client`, for `CustomGameManager`, `CustomBattleState` and `CustomBattleHelper`; `CustomBattleCombatant` is in MountAndBlade). SandBox.View is not referenced; the video skip uses reflection only.
- The `ProjectReference` to Ironflesh has `Private=false`. Only `IronfleshTests.dll`/`.pdb` land in `tests/IronfleshTests/Module/bin/Win64_Shipping_Client`.
- Ironflesh has `<InternalsVisibleTo Include="IronfleshTests" />`, so the in-game tests call the same pure `AsymHp` functions as layer 1.
- Files:
  - `src/IronfleshTestsSubModule.cs`;
  - `src/Runner/{Job,Step,RunContext,ResultWriter,TestRunner}.cs` (the context class is called `RunContext` because `TaleWorlds.Library.TestContext` exists);
  - `src/Driver/{MenuDriver,CreationDriver,AgentProbe,MissionWait,CampaignBattleDriver}.cs` (`MenuDriver.LoadSavedGame` and `CampaignBattleDriver` since PLAN step 5);
  - `src/Tests/` with `harness_loaded`, `model_is_wrapper`, `new_hero_hp`, `troop_hp_fresh`, `hero_hp_fresh`, `explained_lines`, `wounded_limit` (was `wounded_limit_vanilla`), `heroes_clamped`, `wounded_cache_sync`, `party_perk_scaling`, `hp_clamp`, `wounded_cache_resync`, `campaign_battle_hp`, and since PLAN step 5 `veteran_seeding`, `veteran_death_cleanup`, `veteran_player_battle`, `veteran_ai_battle`, `veteran_save_roundtrip` (campaign) and `custom_battle_hp` (custom battle), and since PLAN steps 6-7 `body_snapshot`, `body_config`, `body_lock`, `body_death_cleanup` and `body_new_hero` (campaign), plus the `GameAccess`, `VeteranAccess` and `BodyAccess` helpers. Registry order in the campaign group: `harness_loaded`, `model_is_wrapper`, `new_hero_hp`, `veteran_seeding`, the read-only checks (with `body_snapshot` and `body_config` after `hero_hp_fresh`), `body_lock`, `hp_clamp`, `wounded_cache_resync`, `veteran_death_cleanup`, `body_death_cleanup`, `body_new_hero` (runs a few game hours), `campaign_battle_hp`, `veteran_player_battle`, `veteran_ai_battle`, `veteran_save_roundtrip` (last, because it replaces the game with the loaded save).

  A general `CampaignDriver` is not written; the step 5 tests drive time and saves themselves (§3.6-3.7 as built).
- Plan order (groups in `TestSetup` enum order; a group with no selected test is left out):
  1. Wait for the menu.
  2. Run the `None` tests.
  3. Start a new campaign and run character creation.
  4. Run the `NewCampaign` tests.
  5. `EndGame`, then wait for the menu.
  6. Start a custom game and wait for `CustomBattleState` (`setup_custom_battle`).
  7. Run the `CustomBattle` tests (each opens and ends its own mission).
  8. Write the summary line and the done marker.
  9. `EndGame`, then wait for the menu.
  10. `QuitGame`.

  The teardown of the last game group always comes after the summary; earlier groups are torn down before the next setup. (Fixed 2026-11-28: the first version queued the previous group's teardown after the next group's tests, which never mattered with a single game group.) A failed setup marks its tests as not run (failed), and its teardown still runs. If the campaign teardown fails, the custom-battle `require_menu` step times out, so the custom-battle group fails as not run.
- **Agent probe.** A test sets `RunContext.ProbeArmed` before it opens a mission; `IronfleshTestsSubModule.OnBeforeMissionBehaviorInitialize` then adds a new `AgentProbe` (a `MissionLogic`) and stores it in `RunContext.Probe`. The probe sits before `AsymHpMissionLogic` in the behaviour list, because Ironflesh adds its logic later in `OnMissionBehaviorInitialize` (`Mission.cs:3369-3383`). So in its own `OnAgentBuild` it records the values *before* Ironflesh (`before_ironflesh` in the results), and it reads the final values on the next flush: its `OnMissionTick` or the test step, whichever comes first. `custom_battle_hp` and `campaign_battle_hp` set `Probe = null` when their `end_mission` step is done, and `TestRunner.FailUnit` clears `ProbeArmed` and `Probe` when any test fails, so a failed test never leaves a probe armed for the next mission. All `OnAgentBuild` calls of one agent run synchronously in `SpawnAgent` (`Mission.cs:3828-3843`), so a flush never sees a half-built agent. Each record also keeps `IsHero`, `HasMount` (at build) and `Combatant` (`agent.Origin.BattleCombatant`, the `PartyBase` in a campaign battle), which `campaign_battle_hp` uses to tell main-party troops from looters.
- Line kinds beyond §3.8: `loaded`, `plan`, `stage`, `test_start`, `test_end`, and `info` (which never fails). The summary also carries `harness_errors` (setup or teardown failures, unknown test names, global timeout) and `pass`.
- `SubModule.xml` lists Harmony as optional: Ironflesh itself requires it (PLAN step 7), and this module only checks that it loaded and reads `Harmony.GetPatchInfo` in `body_lock`.

### 3.2 SubModule.xml

- Id `IronfleshTests`. It depends on Native, SandBoxCore, CustomBattle, Sandbox and `Ironflesh` (v1.5.7); `Bannerlord.Harmony` is optional because the module only checks that it loaded. CustomBattle was added with `custom_battle_hp`; both runner profiles already load it (2.2).
- It has one `SubModule` entry: `IronfleshTests.dll` / `IronfleshTests.IronfleshTestsSubModule`.
- The launcher does not matter here, because load order is the command-line order (2.2).

### 3.3 Entry points

- **`OnSubModuleLoad`:** read `IRONFLESH_TEST_JOB`. If it is set, parse `job.txt` (`result_file`, `done_file`, `tests=`, `profile=`, `timeout_s=`). Open the result writer and write `{"event":"loaded"}`.
- **`OnInitialState`** (`MBSubModuleBase.cs:109`, called from `Module.cs:689-717`):
  - It fires again every time the main menu becomes root, including after `EndGame` (`Module.cs:452-462`).
  - Guard it. On the first call, set `StopGameOnFocusLost = false` and `_atMenu = true`. On later calls, only set `_atMenu = true`. This is the same idea as SandBoxView's `_latestSaveLoaded`.
  - Never start a game here. Kit-test starts one from the tick (KT/KitTestSubModule.cs:58,86,131).
- **`OnApplicationTick(float dt)`** (`MBSubModuleBase.cs:40`, called on the main thread from `Module.cs:472-474`) runs the step runner.
- **`OnBeforeMissionBehaviorInitialize(Mission)`** (`MBSubModuleBase.cs:105`) adds a probe `MissionBehavior`.
  - Do not use `OnMissionBehaviorInitialize`. Behaviours added there miss `OnBehaviorInitialize`, because it runs after that loop (`Mission.cs:3369-3383`).

### 3.4 Step runner and registry

- **Registry.** Each `ITest` has a `Name`, a `Setup` (`NewCampaign`, `LoadSave(name)`, `CustomBattle`) and an ordered list of `Step`s. A step is a `Func<StepResult>` returning `Continue`, `Done`, `Fail(msg)` or `Wait(seconds)`. The job's `tests=` field picks which tests run.
- **Tick loop.** The runner calls the current step once per frame.
- **Exceptions.** Wrap every step call in try/catch. An exception from `OnApplicationTick` reaches native code with no managed catch: `LibraryCallbacksGenerated.cs:172` → `Managed.cs:271-282` → `CoreManaged.cs:107-110` → `Module.cs:428-476`. No `UnhandledException` handler exists in game code. On an exception, write a `fail` line and go to the teardown step.
- **Timeouts.** Each step has its own timeout, and each test has a total timeout.
- **async.** `async`/`await` without `ConfigureAwait(false)` is safe on the main thread. `Module` ticks a `SingleThreadedSynchronizationContext` (`Module.cs:444-446,468`). Never use `Task.Run`.
- **Cleanup.** Teardown steps (delete saves, `EndGame`) always run, even after a failure.
- **As built (PLAN step 5): per-test cleanup.** A test that also implements `ITestCleanup` (`Runner/Step.cs`) gets a unit `<test>/cleanup` right after it in the plan. It always runs, like the group teardown: after a pass, a failure, a skipped test (setup failed) or the global timeout. Its steps must cope with any state the test left. A failing cleanup step counts as a harness error. Used by `veteran_player_battle` (end a mission still open and wait for `MapState`, finish a player encounter still open, remove the looters), `veteran_ai_battle` (stop time, remove the join listener, undo the main party's `IgnoreForHours`, finish a player encounter that opened while time ran, finalise a battle that did not end, remove the looters) and `veteran_save_roundtrip` (delete the save).

### 3.5 Starting a game

**New sandbox campaign** (at the main menu, `_atMenu` set):
```csharp
MBGameManager.StartNewGame(new SandBoxGameManager(
    () => new Campaign(CampaignGameMode.Campaign, new AdvancedStartOptionsData())));
```
- Signatures: `MBGameManager.cs:46-52`, `Campaign.cs:563`, `AdvancedStartOptionsData.cs:17`, `SandBoxGameManager.cs:39`.
- `CampaignOptions` dereferences the options, so they must not be null (`CampaignOptions.cs:223-228`).
- Do not call vanilla `SandBoxViewSubModule.StartGame()`. It may open the advanced-start UI and return (`SBV/SandBoxViewSubModule.cs:287-299`). Whether 1.5.7 builds a non-empty options list is **(unverified)**.
- StoryMode would use `CampaignStoryMode` instead (`SM/StoryModeViewSubModule.cs:96-105`).

**Seed:**
- Add `new AdvancedStartData<uint>("Seed", category, value)` through `AdvancedStartOptionsData.AddData`. The effective value is `value ^ 0x9E3779B1` (`AdvancedStartOptionsExtensions.cs:82-90`, `AdvancedStartData.cs:11`).
- The category string, and whether this makes `MBRandom` deterministic, are **(unverified)**.

**Character creation:**
1. Skip the intro video (2.5).
2. Wait for `GameStateManager.Current.ActiveState is CharacterCreationState`. `OnStateActivated` has already called `NextStage()` once.
3. Set the culture with `SetSelectedCulture(GetCultures().First(...), manager)` (`CharacterCreationContent.cs:114-121,131`) before the final stage. `ApplyFinalEffects` → `ApplyCulture` uses it.
4. Call `NextStage()` once per frame (`CharacterCreationManager.cs:88-105`). The last call runs `ApplyFinalEffects` and `FinalizeCharacterCreationState` → `CleanAndPushState(MapState)` (`CharacterCreationState.cs:48-57`).

Notes and fallback:
- `SetMainHeroInitialStats` sets `Hero.MainHero.HitPoints = 100` (`CharacterCreationContent.cs:41-44,138-148`).
- The hero name is never set if the name stage is skipped **(unverified result)**.
- UI null-refs during scripted stages are **(unverified)**. If they happen, use a fixture save made once by hand with the `default` profile.

**Campaign ready check:**
- Use `ActiveState is MapState && Campaign.Current.GameStarted && MBGameManager.Current.IsLoaded` (`Campaign.cs:128,859-861`).
- `OnCharacterCreationIsOverEvent` is `IMbEvent<int>` and fires 10 times, `i = 0..9` (`CampaignEvents.cs:609,1465-1470`). Act only at `i == 9`.

**Load a named save** (from the main menu only):
```csharp
var r = MBSaveLoad.LoadSaveGameData(name);   // null => Fail
MBSaveLoad.OnStartGame(r);
MBGameManager.StartNewGame(new SandBoxGameManager(r));
```
- Citations: `MBSaveLoad.cs:107-118`, `SandBoxGameManager.cs:45`.
- When loading finishes, the game pushes `MapState`, fires `OnGameLoadFinished` and sets `TimeControlMode = Stop` (`SandBoxGameManager.cs:132-158`, `MapState.cs:170-181`).
- Do not use `SandBoxSaveHelper.TryLoadSave`. It can open modal dialogs on a module mismatch, a disabled save or a load failure (`SandBoxSaveHelper.cs:45-135`).
- Do not use the in-game `SavedGameVM` path. Its `PopScreen` would pop `MapScreen` **(unverified)**.

**Custom battle:**
1. Call `MBGameManager.StartNewGame(new CustomGameManager())` (`CustomBattleProvider.cs:9-12`). Wait for `CustomBattleState` (`CustomGameManager.cs:48-53`).
2. Build each side with `new CustomBattleCombatant(TextObject, BasicCultureObject, Banner, BattleEnvironment)`, `AddCharacter` and `SetGeneral` (`CustomBattleCombatant.cs:39,49,57`).
3. Set `Side`, and add the player character to the player side, as `CustomBattleHelper.cs:202-210` does. `PrepareBattleData` does neither.
4. Call `PrepareBattleData(...)` (16 parameters, `CustomBattleHelper.cs:151`), with a non-`"Siege"` game type, scene `battle_terrain_029` (`CustomBattleData.cs:17`) and season `"summer"`.
5. Call `CustomBattleHelper.StartGame(data)` (:79-87).

`looter` does **not** resolve in a CustomGame (checked in the XML, 2026-11-28): it is defined only in `SandBox/ModuleData/bandits.xml`, whose `NPCCharacters` node lists the `Campaign` and `CampaignStoryMode` game types only (`SandBox/SubModule.xml:73-77`). SandBoxCore's `spnpccharacters` (recruits and other culture troops) includes `CustomGame` (`SandBoxCore/SubModule.xml:69-75`), and `commander_1..24` come from `CustomBattle/ModuleData/custombattlecharacters.xml`.

**As built (2026-11-28, not yet run in game):**
- `MenuDriver.StartCustomBattleGame`: `require_menu` (menu and no game), `StartNewGame(new CustomGameManager())`, then wait for `ActiveState is CustomBattleState`, `MBGameManager.IsLoaded` and `GameType is CustomGame` (timeout 600 s, same as a campaign load), then settle 3 s.
- `custom_battle_hp` builds the sides as `CustomBattleHelper.GetCustomBattleParties` does (`CustomBattleHelper.cs:180-221`): player side `empire`, `Side = Defender`, `commander_1` added and `SetGeneral`; enemy side `sturgia`, `Side = Attacker`, `commander_2` added (no `SetGeneral`, like vanilla). Troops: `imperial_recruit` ×3, `imperial_infantryman` ×3, `imperial_legionary` ×2, `imperial_archer` ×2 against `looter` ×3 (expected missing, logged as `troop_missing` and skipped), `sturgian_recruit` ×3, `sturgian_warrior` ×3, `sturgian_spearman` ×2. Banners are `new Banner(culture.Banner, culture.Color, culture.Color2)` (`Core/Banner.cs:65`).
- `PrepareBattleData(player, null, playerParty, enemyParty, Defender, Commander, "Battle", "battle_terrain_029", "summer", 6f, null, null, null, 0, false, "")`, then `CustomBattleHelper.StartGame` → `BannerlordMissions.OpenCustomBattleMission` (`BannerlordMissions.cs:98-145`), which includes `BattleDeploymentHandler`.
- Steps: arm the probe and start; wait for a mission with at least one probed human (300 s); wait until the expected number of humans spawned or no new agent appeared for 15 s (120 s); wait 3 s; `FinishDeployment` through `GetMissionBehavior<DeploymentHandler>()` (`Mission.cs:4104`) unless `IsDeploymentFinished` (a throw is logged as `info`, because HP is set at spawn); wait 2 s; assert; `EndMission()` and wait for `Mission.Current == null` and `CustomBattleState` (120 s), then clear `ctx.Probe`. The group teardown then calls `EndGame`.
- Assertions: `humans_spawned` (≥ expected), `both_sides_spawned`, per agent `BaseHealthLimit == HealthLimit == Health == MathF.Round(TroopCore(Level, best melee))` (mismatches listed, up to 20), one `character/<id>` line per character with count, level, best melee and the pre-Ironflesh `HealthLimit`, `human_mismatches == 0`, and `mounts_unchanged` (each mount's `HealthLimit` and `Health` equal its build-time values).
- **Unverified:** that spawning happens before `FinishDeployment`, that `FinishDeployment` works without the deployment UI, the settle times, and that `EndMission` during or right after deployment returns cleanly to `CustomBattleState`.

**Deployment and agents:**
- Wait for `DeploymentHandler.OnPlayerSideDeploymentReady` (`DeploymentHandler.cs:20,49-56`), then call `FinishDeployment()` (:63-66). Check with `Mission.IsDeploymentFinished` (`Mission.cs:1131`).
- Agent hooks: `OnAgentBuild` (`MissionBehavior.cs:61`), `OnAgentHit` (:73), `OnAgentRemoved` (:85), `OnMissionTick` (:150).
- End with `Mission.EndMission()` (`Mission.cs:4044`). `MissionState` then pops back to `CustomBattleState` (`MissionState.cs:109-114`).

### 3.6 Advancing time and triggering battles

**Time:**
- Set `Campaign.Current.SpeedUpMultiplier` (`Campaign.cs:377`, default 4, no clamp). The cheat clamps it to 15 (`CampaignCheats.cs:2602`).
- Set `TimeControlMode = UnstoppableFastForward`. Check `TimeControlModeLock` first, because the setter is ignored while it is set (`Campaign.cs:362-374`).
- Rate: about `80 / SpeedUpMultiplier` real seconds per game day. This is derived from `Campaign.cs:810-842` and `MapTimeTracker.cs:49-53`, not measured.
- Time advances only while `MapState` ticks (`MapState.cs:131-168`).
- Never fire `DailyTickEvent` by hand. The work is spread through `CampaignPeriodicEventManager` (`Campaign.cs:913,919`).
- Observe progress with `DailyTickEvent` / `HourlyTickEvent` (`CampaignEvents.cs:827,845`).

**AI vs AI battle:**
1. Spawn with `BanditPartyComponent.CreateLooterParty(...)` (:111).
2. Start with `StartBattleAction.ApplyStartBattle(attacker, defender)` (:107). The factions must be at war, or `MapEvent.Update` ends it diplomatically (`MapEvent.cs:767-769`).
3. Wait for `MapEventEnded` (`CampaignEvents.cs:781`).

**Player battle:**
- Start with `EncounterManager.StartPartyEncounter(PartyBase, PartyBase)` (:50).
- A capture win uses `SetOverrideWinner(side)` (`MapEvent.cs:825`) + `PlayerEncounter.Update()` (:998) + `PlayerEncounter.Finish(true)` (:849).
- `PlayerEncounter.Battle` may be null right after the encounter starts **(unverified)**.
- Aftermath menus are **(unverified)**.
- "Send troops" needs the simulation UI (`MenuHelper.cs:437-461`), so it is not usable.

**Wounding without a battle:** `PartyBase.AddToMemberRosterElementAtIndex(i, 0, woundedDelta)` (`PartyBase.cs:881`) and `Hero.Heal(int, bool)` (`CS/Hero.cs:1614`), as the cheat does (`CampaignCheats.cs:972-993`).

**As built (2026-11-28): player battle in `campaign_battle_hp`, no `CampaignDriver`, not run in game.** The test runs last in the `NewCampaign` group, so it shares the campaign launch and a failure mid-mission leaves only the campaign teardown (`EndGame` ends a running mission, §3.7). Steps 1-4 below run in one test step (`prepare_and_start`), so in one map frame, after campaign time is set to `Stop` (`Campaign.TimeControlMode`; `EncounterManager.HandleEncounters` does nothing in `Stop`, `EncounterManager.cs:27`). No campaign tick runs while the looters sit on the main party without an encounter, so neither their AI nor `EncounterManager` can start a native encounter first. The resulting mode is logged (`time_control`), because the setter is ignored while `TimeControlModeLock` is set (`Campaign.cs:364-372`). Every call below was checked against the decompiled code; the sequence as a whole is **(unverified)** until the first run.
1. **Prepare.** Requires `MapState`, no `PlayerEncounter.Current`, no `MainParty.MapEvent`, the main hero not wounded, the main party not at sea, no open game menu (`Campaign.CurrentMenuContext == null`) and no current settlement; otherwise the test throws. A settlement or menu is refused rather than left, because `LeaveSettlementAction` does not close the menu, which would refresh on the return from the mission and be exited by `PlayerEncounter.Finish` (`PlayerEncounter.cs:854-858`); a new campaign starts on the open map. Adds 10 of the main hero's `Culture.BasicTroop` (`TroopRoster.AddToCounts`, `TroopRoster.cs:376`). Gives the main hero two perks with `HeroDeveloper.AddPerk` (`HeroDeveloper.cs:304-307`, which calls `Hero.SetPerkValueInternal`): Hardy Frontline (primary, `PartyLeader`, +5 HP to every troop, `DefaultPerks.cs:2003`) and Well Built (secondary, `PartyLeader`, +5 HP to foot troops, `DefaultPerks.cs:2094`). `MobileParty.GetPerkOwnerHero` returns the leader for `PartyLeader` perks (`MobileParty.cs:2886-2891`), and `SandboxAgentStatCalculateModel.GetEffectiveMaxHealth` reads them for troops at `:643` and `:648` (`!agent.HasMount`). Side effect: Well Built's primary effect is +5 HP to the hero personally (`PartyRole.Personal`, `DefaultPerks.cs:2094`), so `Hero.MainHero.MaxHitPoints` rises while `HitPoints` stays, and the main hero is below max for the rest of the run. The main hero's HP snapshot for the assertions is taken after the perks, just before the mission opens, on purpose.
2. **Looters.** `BanditPartyComponent.CreateLooterParty("ironflesh_test_looters", looters clan, nearest town or village, false, null, MainParty.Position)` (`BanditPartyComponent.cs:111-115`). With a null template the roster starts empty (`:28-37`) and `ActualClan` comes from the args (`:150-155`). Then 12 `looter` are added.
3. **Encounter.** `PlayerEncounter.RestartPlayerEncounter(looters.Party, PartyBase.MainParty, false)`: the parameter order is (defender, attacker) (`PlayerEncounter.cs:577-585`). Then `PlayerEncounter.StartBattle()`, which creates a `FieldBattleEventComponent` map event (`:759-761`) and adds nearby parties (`:763-765`), and `PlayerEncounter.Update()` (Begin → Wait). This is the order a quest uses (`MerchantArmyOfPoachersIssueBehavior.cs:716-720`). `PlayerSide` must be `Attacker` (a wrong side throws, so it gives one fail line).
4. **Mission.** `MenuHelper.EncounterAttackConsequence(new MenuCallbackArgs((MenuContext)null, TextObject.GetEmpty()))`, the Attack option of the `encounter` menu (`Helpers/MenuHelper.cs:211-316`). For a field battle it picks `SceneModel.GetBattleSceneForMapPatch`, calls `CampaignMission.OpenBattleMission(rec)`, `PlayerEncounter.StartAttackMission()` and `MapEvent.BeginWait()`, and never reads its args (they are used only on the settlement and siege branches, `:221-289`). The `encounter_meeting` path (`DoMeeting`, `PlayerEncounter.cs:1009-1056`) is skipped on purpose, because it opens the map conversation UI. No game menu is opened, so nothing reacts when the mission returns to the map.
5. **Probe and deployment.** The same pattern as `custom_battle_hp`. `SandBoxMissions.OpenBattleMission` adds a `BattleDeploymentHandler` (`SandBoxMissions.cs:821`). The probe sits after every SandBox behaviour and before `AsymHpMissionLogic` (`Mission.AddMissionBehavior` appends, `Mission.cs:4089-4091`). A second spawn wait after `FinishDeployment` catches agents that spawn late. Both battle tests wait for the mission with `Driver/MissionWait.ForMission`, which fails 5 s before its 300 s timeout with the last seen state (mission open, active game state, probe armed/attached, agents, humans) instead of a bare step timeout. The battle really fights for at least 5 s after deployment (looters throw stones); the HP values are not affected, because the probe reads each agent on the first tick after it spawns, but losses and a wounded main hero are committed by `FinalizeEvent` when the encounter closes. This is accepted because the test is the last of the campaign group. An exception inside the assertions is caught and recorded as a failed `assert_exception` case, so the end steps still close the mission and the encounter.
6. **End.** `Mission.EndMission()`, then wait for `MapState` with no mission. Then `PlayerEncounter.Finish()` (`PlayerEncounter.cs:849-901, 1350-1353`): the mission set no battle result, so there is no winner, and `FieldBattleEventComponent` calls `PlayerEncounter.LeaveBattle` (`FieldBattleEventComponent.cs:301-307`), which finalises the map event because the main party leads its side (`PlayerEncounter.cs:1392-1403`). Then `DestroyPartyAction.Apply(null, looters)` if the party is still active. The test asserts that `PlayerEncounter.Current` and `MainParty.MapEvent` are null afterwards.

**As built (PLAN step 5, not run in game): `Driver/CampaignBattleDriver.cs` and two more battles.** The steps above now live in `CampaignBattleDriver` (`RequireOpenMap`, `StopTime`, `SpawnLooters`, `StartPlayerAttack`, `OpenMission`, `WaitMission`, `WaitSpawned`, `FinishDeployment`, `EndMission`, `FinishEncounter`), shared by `campaign_battle_hp` (unchanged behaviour, no winner) and `veteran_player_battle`.
- **Player victory** (`veteran_player_battle`, `FinishEncounter(playerVictory: true)`). After deployment every active human of `Mission.PlayerEnemyTeam` (`Mission.cs:1170`, `Team.ActiveAgents` `Team.cs:101`) is struck with `Mission.KillAgentCheat` (`Mission.cs:5342`, a 2000-damage blunt blow, so killed or knocked out). Its `PartyGroupAgentOrigin` reports the troop as killed or wounded (`PartyGroupAgentOrigin.cs:98-115`), which adds to `MapEventSide.CasualtyStrength` (`MapEventSide.cs:562-580`), so the honour rule's "no fighting" check passes. After `EndMission` and the return to `MapState`, `MapEvent.SetOverrideWinner(PlayerSide)` (`MapEvent.cs:825-832`) sets the winner unless the mission already did (`CampaignMissionComponent.OnMissionResultReady` → `PlayerEncounter.SetPlayerVictorious`, SandBox `CampaignMissionComponent.cs:172-187`, `PlayerEncounter.cs:1131-1133, 1159-1163`). This is the first half of the menu's "capture the enemy" option (`MenuHelper.cs:469-473`). Its second half, `PlayerEncounter.Update`, would go through the result states and open loot and prisoner screens, so the test calls `PlayerEncounter.Finish()` instead. With `HasWinner`, `FieldBattleEventComponent.OnPlayerEncounterFinalizeBattle` calls `FinalizeBattleFromComponent` (`FieldBattleEventComponent.cs:301-305`, `PlayerEncounter.cs:1355-1359`) → `MapEvent.FinalizeEvent`, which raises `MapEventEnded` (`MapEvent.cs:1469-1476`). Loot, prisoners and experience are not committed for the player (`CalculateAndCommitMapEventResults` is skipped for player events, `MapEvent.cs:803-808`); the Veteran counter does not need them. **(unverified)**: whether the mission ends itself once every enemy is down, whether `MapState` reacts to a set battle result when no menu is open, and whether a knocked-out looter counts as wounded or killed.
- **AI vs AI** (`veteran_ai_battle`). The lord party is picked deterministically: the first of `MobileParty.AllLordParties` (`MobileParty.cs:265`) by `StringId` that is active, free (no map event, siege, settlement, army or attachment, not at sea), led by a healthy lord other than the player, with at least 10 healthy members, at war with the looter clan (`FactionManager.IsAtWarAgainstFaction`, `FactionManager.cs:128-141`) and at least 6 encounter-joining radii from the main party. Looters are spawned on it in batches of 10 until their `GetCustomStrength` reaches the lord party's (capped at 400 men), so D for the lord side is about 1. `MainParty.IgnoreForHours(72)` (`MobileParty.cs:2638-2641`, as `PlayerEncounter.ProtectPlayerSide` uses it) keeps other parties off the player. `StartBattleAction.ApplyStartBattle(looters, lordParty)` (`StartBattleAction.cs:107-110` → `ApplyInternal` :13-36), then `TimeControlMode = UnstoppableFastForward`, re-applied each frame if something stops time (unless `TimeControlModeLock`). The wait ends when the Veteran behaviour has a record of this `MapEvent` (240 s timeout, failing 5 s early with the battle state). A player encounter during the wait fails the test. Parties that join while time runs are followed by a `JoinTracker` (`VeteranAccess.cs`, a listener on `OnPartyAddedToMapEventEvent` that keeps one strength per party, as the behaviour does), so the recorded F0/E0 are compared with the start sums plus the joiners. The cleanup stops time, restores `SpeedUpMultiplier`, removes the listener, undoes `IgnoreForHours` with `IgnoreByOtherPartiesTill(CampaignTime.Now)` (`MobileParty.cs:2643-2646`; `ShouldBeIgnored` tests `IsFuture`, `:1047-1052`), finishes a player encounter that opened during the wait, calls `FinalizeEvent` on a battle that is still running and removes the looters.

### 3.7 Save and reload

**Save:**
- Call `Campaign.Current.SaveHandler.SaveAs("ironflesh_test_<run>")`. It only queues the save (`SaveHandler.cs:61-64`).
- `SaveTick` runs only from `MapState.OnTick` (`MapState.cs:131-134`, `SaveHandler.cs:84-122`), so `MapState` must stay active.
- Wait for `OnSaveOverEvent(bool ok, string name)` (`CampaignEvents.cs:1033`) and **assert `ok`**. `SaveLimitReached` writes nothing and reports `false` (`MBSaveLoad.cs:182-186`).

**Reload:**
1. Call `MBGameManager.EndGame()` (`MBGameManager.cs:166-190`). With a mission running it goes through `EndMission`, then `MissionState` calls `CleanStates` (`MissionState.cs:109-114`).
2. Wait for `_atMenu`.
3. Load by name (3.5).

**Cleanup:** call `MBSaveLoad.DeleteSaveGame(name)` (`MBSaveLoad.cs:199`, returns `bool`) in teardown, even after a failure.

**Side effect:** a successful save sets `LatestSaveGameName` and calls `BannerlordConfig.Save()` (`SandBoxSaveManager.cs:18-24`). The runner restores the config afterwards (4).

**As built (PLAN step 5, not run in game): `veteran_save_roundtrip`, last test of the campaign group.** No `LoadSave` setup was needed: the test ends and loads the game itself, and the group teardown's `EndGame` ends the loaded game.
1. Requires `MapState`, no `PlayerEncounter` and no running save; stops time; asserts `SaveHandler.AutoSaveInterval == -1` (`SaveHandler.cs:54`, set by the runner).
2. Snapshots the behaviour's `Battles` and `Fractions` dictionaries and the top lord's count and "Veteran (battles)" line.
3. Adds an `OnSaveOverEvent` listener (removed with `IMbEventBase.ClearListeners`, `MbEvent.cs:45`) and calls `SaveHandler.SaveAs("ironflesh_test_<run>")`, where `<run>` is the run folder name. `SaveTick` runs from `MapState.OnTick` while a save is queued (`MapState.cs:131-134`, `SaveHandler.cs:84-121`), and `OnSaveEnded` raises the event (:144-151). Then it asserts `ok` and that the file exists (`MBSaveLoad.IsSaveGameFileExists`, `MBSaveLoad.cs:97-100`). Timeout 120 s.
4. `MenuDriver.EndGameAndWaitForMenu`, then `MenuDriver.LoadSavedGame` (the §3.5 load path, then `CreationDriver.IsCampaignReady`, 600 s, then a 3 s settle).
5. Asserts a new behaviour instance, `MBSaveLoad.ActiveSaveSlotName` equal to the save name, `IsSeeded`, the provider set, both dictionaries identical (sentinel included), and the top lord's provider value and explanation line unchanged.
6. Cleanup unit (always): `ClearListeners`, then `MBSaveLoad.DeleteSaveGame` if the file exists (`MBSaveLoad.cs:199-212`). A failed delete is a harness error. The runner script only warns about leftover `ironflesh_test_*.sav` files and never deletes in the save folder (§4).

### 3.8 Results, done marker, quit

**Result file:**
- One JSON object per line in `result_file`, an absolute path under `D:\Reverse Engineer\Ironflesh\out\test-runs\<run>\` given in `job.txt`. Flush after every line.
- Use `Newtonsoft.Json.dll`, which ships in `bin\Win64_Shipping_Client`.
- Line shape:
  ```
  {"t":12.3,"event":"result","test":"troop_hp_fresh","case":"looter","expected":45,"actual":45,"pass":true}
  {"event":"fail","test":"...","step":"...","msg":"...","exception":"..."}
  {"event":"summary","passed":N,"failed":M}
  ```
- Also call `Debug.Print(..., logLevel)` (`Debug.cs:155`) so lines show up in `rgl_log`. When rgl is flushed is **(unverified)**, so the JSON file is the source of truth.

**Done marker.** After the summary line, write `done_file`, containing `PASS` or `FAIL`.

**Quit:**
- Call `Utilities.QuitGame()` (`Utilities.cs:421-424`), as kit-test does (KT/KitTestSubModule.cs:140).
- From inside a game, use `EndGame()` first and wait for the menu, or `Module.CurrentModule.ShutDownWithDelay(reason, s)` (`Module.cs:1475-1493`).
- Exit-code APIs exist but are untested **(unverified)**: `Utilities.ExitProcess(int)` (:426-429), `Utilities.DoDelayedexit(int)` (:781-784), and the internal `Debug.DoDelayedexit` that the engine harness uses (`Debug.cs:135`, `TestContext.cs:125`).
- Use `Environment.Exit` only as a last resort.

---

## 4. Runner script (`tools/Invoke-IronTest.ps1`)

Modelled on KT/Invoke-KitTest.ps1.

1. **Build.** Run `dotnet build` for `src/Ironflesh` and `tests/IronfleshTests`. Run `dotnet test tests/Ironflesh.Tests` first and stop if it fails.
2. **Deploy.**
   - Copy `Module/` to `Game/Modules/Ironflesh` (as `deploy.ps1` does) and the test module to `Game/Modules/IronfleshTests`. Both are our own folders (AGENTS.md).
   - Retry the DLL copy for up to 60 s while a previous process holds the DLLs, as kit-test does.
3. **Preflight.**
   - Fail if `Bannerlord` is already running.
   - Check that Steam is running.
   - For `dadg`, refuse to run unless UIExtenderEx ≥ v3.0.3 is installed.
4. **Config (with the user's approval).**
   - Back up `BannerlordConfig.txt` and `engine_config.txt`.
   - Set `AutoSaveInterval=-1`. This is **mandatory**. `SaveHandler.TryAutoSave` runs on wall-clock minutes while time runs (`SaveHandler.cs:50,66-76`) and overwrites the user's autosave slots 1-3 (`MBSaveLoad.cs:40-73,162-168`). `SandBoxSaveManager.cs:8-11` reads that setting.
   - Set `display_mode = 1`.
5. **Job.** Create `out/test-runs/<yyyyMMdd-HHmmss>/` and write `job.txt` into it.
6. **Launch.**
   ```powershell
   $bin = Join-Path $GameDir 'bin\Win64_Shipping_Client'
   $psi = [Diagnostics.ProcessStartInfo]::new((Join-Path $bin 'Bannerlord.exe'),
          "/singleplayer $moduleString")
   $psi.WorkingDirectory = $bin
   $psi.UseShellExecute  = $false
   $psi.EnvironmentVariables['IRONFLESH_TEST_JOB'] = $jobPath
   $proc = [Diagnostics.Process]::Start($psi)
   ```
   Note the newest `Logs/rgl_log_*.txt` and the crash folder listing before launch.
7. **Wait.** Poll for `done_file`, process exit, or the timeout (default 30 min, set per profile). A message box (`Module.cs:892-897,941-944,950-951`; `ModuleHelper.cs:113,448,462`) blocks the game forever, so the timeout is mandatory.
8. **Timeout or hang.** Kill `Bannerlord`, then the `Watchdog` process, filtered on `Path` under `$GameDir` so an unrelated process is never killed.
9. **Collect** into the run folder:
   - the result file;
   - the new `rgl_log_<pid>`, `rgl_log_errors_<pid>` and `watchdog_log_<pid>` (guard with `Test-Path`, since no log exists if startup failed);
   - any new dump under the watchdog's `...\crashes` folder;
   - `starter_log.txt` if present.

   Clean-exit check: `Final_cleanup...` … `Managed Interface deleted.` in rgl, and `EXIT_PROCESS_DEBUG_EVENT occurred. Detaching...` in the watchdog log (rgl_log_16588:3119/3131, watchdog_log_7964).
10. **Restore.** Restore both config files, then delete the `IronfleshTests` module folder. Leaving the module in place is harmless because it does nothing without the env var. Deleting it keeps normal play clean.
11. **Exit code.**
    - 0: summary line, `failed == 0` and a done marker.
    - 1: test failures.
    - 2: timeout, crash dump, no result file, or no done marker.
    - 3: build or unit-test failure.

    Do not use the game's own exit code. Kit-test read `-1` (KT/README:53), cause **(unverified)**.

### 4.1 As built (2026-11-28, dry runs only)

**Files:** `tools/Invoke-IronTest.ps1` and `tools/Invoke-IronTest.cmd` (passes all arguments through, returns the exit code).

**Commands:**
```powershell
# full run, default profile (build, unit tests, deploy, launch, collect, restore)
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1
# a subset of tests
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -Tests troop_hp_fresh,model_is_wrapper
# show the plan without writing, building, deploying or launching anything
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -DryRun -SkipBuild -SkipUnitTests
# after a runner that died without its finally block
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -RestorePending
```
Other parameters: `-Profile default|dadg`, `-TimeoutMinutes` (default 30 since `campaign_battle_hp` added a second mission load to the launch; it was 25 for the custom-battle group and 15 before that; re-check against the first real run **(unverified)**), `-GameDir`, `-Configuration Debug|Release`, `-SkipBuild`, `-SkipUnitTests`, `-AllowDadgMismatch`, `-KeepTestModule`.

**Differences from the plan above:**
- The preflight runs **before** the deploy, so nothing is copied while a game holds the DLLs. It also refuses a `dadg` run unless UIExtenderEx ≥ v3.0.3 (or `-AllowDadgMismatch`), and warns that NavalDLC is not checked.
- Run folder: `out/test-runs/<yyyyMMdd-HHmmss>/` with `job.txt`, `results.jsonl`, `done.txt`, `harness.log`, `summary.txt`, the config backups, the copied logs and `crashes/`.
- **In-game timeout.** `job.txt` gets `timeout_s = max(T/2, T − 240)`, where T is the script's kill timeout (30 min → 1560 s; 25 min → 1260 s; 15 min → 660 s). The in-game clock starts later than the process, and teardown needs up to about 183 s, so the in-game global timeout fires first and a hung run still writes its summary and done marker.
- **Config safety.**
  - Both configs are backed up and `out/test-runs/pending-restore.txt` is written before any edit. `AutoSaveInterval` is re-read after the edit, and the script refuses to launch unless it reads `-1`.
  - The `finally` block has three separately guarded phases: stop the game, restore the configs, remove the test module. One failure never skips the next phase.
  - The game is killed through the launched process handle first. After that, Bannerlord, Bannerlord.Native and the watchdog are stopped only if they started during this run and their path is under the game folder.
  - If a process of this run is still alive after the kill, the configs are restored anyway, the pending marker is **kept** and the exit code is 2. A missing backup also counts as a failed restore.
- **Module safety.** Only `Modules\Ironflesh` and `Modules\IronfleshTests` are ever written. The script refuses either one if it is a junction or symlink. `Modules\IronfleshTests` is removed only when this run deployed it, and never while a game is running. `Modules\Ironflesh` stays deployed.
- **Done marker.** The test module writes the done marker *before* `EndGame` and `QuitGame`. The script therefore gives the game 120 s to quit by itself before it stops it. A stop at that point is a warning, not a failure.
- Exit code 2 also covers preflight, deploy and harness errors.
- **Test saves (PLAN step 5).** `veteran_save_roundtrip` writes `ironflesh_test_<run>.sav` to `Documents\Mount and Blade II Bannerlord\Game Saves` (`FilePaths.SaveDirectoryName`, `Core/FilePaths.cs:7`) and its in-game cleanup deletes it. After the run the script lists leftover `ironflesh_test_*.sav` files as a warning. It never deletes anything in the save folder itself. `AutoSaveInterval = -1` (above) keeps autosaves out of the run. The save also rewrites `BannerlordConfig.txt` (§3.7), which the script restores from its backup as before.
- **Budget.** The step 5 tests add a third mission load (`veteran_player_battle`), up to 240 s of fast-forwarded campaign time (`veteran_ai_battle`) and a save, `EndGame` and load (`veteran_save_roundtrip`). The 30 min default should still cover a full run; check it against the first real run **(unverified)**.

**Unverified until the first real run:**
- that the logs are named after the `Bannerlord.exe` PID (new log files are copied as a fallback);
- that the game quits by itself after the done marker;
- whether `Bannerlord.Native` is a separate process at all;
- every runtime point of §3 and §6 (video skip, scripted creation, Harmony found by Id, the explanation strings).

---

## 5. First tests, mapped to PLAN.md

### 5.1 Possible now (step 2 is done)

| Test | Layer | How | Expected | PLAN item |
|---|---|---|---|---|
| Formula tables | 1 | §1.1 cases (needs the `AsymHp.Math` split) | DESIGN tables | Step 2 `AsymHp` |
| Decorator forwarding | 1 | fake `CharacterStatsModel` | `MaxCharacterTier`, `GetTier`, `WoundedHitPointLimit` = base | Step 2 decorator |
| `troop_hp_fresh` | 2 | new campaign → ready → `CharacterObject.Find("looter").MaxHitPoints()` (`CS/CharacterObject.cs:326`) plus a sample of tiered troops | looter 45 (DESIGN.md:186); others from `TroopCore(level, best melee)` recomputed in the test | Checklist "looter about 45" (campaign side) |
| `hero_hp_fresh` | 2 | for `Hero.MainHero` and every living lord: compare `Hero.MaxHitPoints` (`CS/Hero.cs:375`) with `AsymHp` pure functions fed from the hero's own level, attributes, skills, `TotalXp`, the wrapped model's perks and an independent MightyBlow probe (`GameAccess.MightyBlowShare`, the vanilla `PerkHelper` call of `DefaultCharacterStatsModel.cs:39`); the battle count is read from `IronfleshVeteranBehavior.Battles` (since PLAN step 5; asserted: battle provider set, behaviour present), the body term is read from the stored snapshot with the active `ironflesh.json` settings (since step 6; asserted: body provider set, behaviour present). Terms within 1e-5 of 0 are skipped as `ExplainedNumber.Add` does (`ExplainedNumber.cs:199`). Also `mighty_blow_adapter_matches`: Ironflesh's `AsymHp.MightyBlowShare` equals the probe for every hero | equal; no cap (some > 100 allowed, `info` line) | Checklist "no cap"; Step 2 `MaxHitpoints` |
| `explained_lines` | 2 | `CharacterStatsModel.MaxHitpoints(c, true)` for the main hero, the highest-XP lord and the looter → line names | first line "Constitution"; "Veteran (experience)" present exactly when TotalXp > 0; "Veteran (battles)" present exactly when `VeteranBattles(BattleCount)` > 0 (since PLAN step 5 lords have an age seed, the main hero 0 after creation); no "Error…" text; same result with and without descriptions. Exact strings (`TextObject` swallows errors) **(strings unverified in game)** | Checklist "Constitution / Veteran lines" (battles line live since step 5) |
| `model_is_wrapper` | 2 | `Campaign.Current.Models.CharacterStatsModel` is `AsymHpCharacterStatsModel`, and its `BaseModel` is the previous model | true | Step 2 registration |
| `wounded_limit` (was `wounded_limit_vanilla`) | 2 | `ScaledWoundedLimit` is on after session launch; `WoundedHitPointLimit(hero)` for the main hero and the highest-HP lord | flag on; `AsymHp.WoundedLimit(max)` (20% of max, ≥ 1); 20 if the flag is off | Step 4 (roster resync turns the flag on) |
| `new_hero_hp` | 2 | `Hero.MainHero.HitPoints` at the campaign ready check | equals `MaxHitPoints` (refilled at `OnCharacterCreationIsOverEvent` `i == 9`; the first run showed 36/43 before the refill existed) | Step 4, DESIGN §5.2 row 4 |
| `heroes_clamped` | 2 | every hero in `Hero.AllAliveHeroes` | `HitPoints ≤ MaxHitPoints` (fresh campaign; the old-save case needs the §5.2 fixture) | Step 4, DESIGN §5.2 row 5 |
| `wounded_cache_sync` | 2 | `WoundedCacheResync.Available`; `ResyncAll()` (time logged as `info`); then every member and prison roster with heroes of `MobileParty.All` and `Settlement.All`: `TotalWoundedHeroes` vs a manual `IsWounded` count | delegate available; 0 mismatches | Step 4, DESIGN §5.2 row 2 |
| `party_perk_scaling` | 2 | `AsymHpMissionLogic.ScaledTroopHealthLimit(base, base + bonus)` for bases 35..90 step 5 and the looter's max HP, bonuses 0/5/10/18/28; the DESIGN §4.1 example; a limit below base | equals `MathF.Round(AsymHp.ScalePartyPerkBonus)` (unchanged at bonus 0), within `[base, limit]`; 45+28 → 58; 45/40 → 40. No battle: real agents are checked by `campaign_battle_hp` | Step 3, DESIGN §5.2 row 3 |
| `hp_clamp` | 2 | first living non-main lord (by id) that is not wounded: write `Hero._health = max + 25` by reflection (`CS/Hero.cs:87`; the setter would clamp), then `AsymHpCampaignBehavior.ClampAllHeroes()` | field found; forced value read back; clamp count ≥ 1; `HitPoints == MaxHitPoints`; not wounded | Step 4, DESIGN §5.2 row 5 (old save simulated) |
| `wounded_cache_resync` | 2 | flag on; first non-main party lord (by id): `WoundedHitPointLimit == AsymHp.WoundedLimit(max)`; set HP to limit + 1, raise its best melee skill by 150 with `Hero.SetSkillValue` (`Hero.cs:1274`, no HP write; it bypasses `HeroDeveloper`, so no `HeroGainedSkill` fires and the mod's event resync does not hide the desync) so it becomes wounded with a stale cache, `ResyncParty`; restore (heal, skill, clamp); then set `TroopRoster._totalWoundedHeroes` one too high by reflection and resync | max HP rose; wounded without an HP write; roster `TotalWoundedHeroes` equals the manual `IsWounded` count after each resync and after the restore; the forced resync reports a change | Step 4, DESIGN §5.2 row 2 |
| `custom_battle_hp` | 2 | `CustomBattle` setup (§3.5 as built): commanders, recruits to legionaries and archers on two sides; `AgentProbe` reads every agent after all `OnAgentBuild` calls | every human, generals included: `BaseHealthLimit == HealthLimit == Health == round(TroopCore)`; both sides spawned; mounts unchanged | Step 3, checklist "custom battle troops show formula HP" |
| `campaign_battle_hp` | 2 | `NewCampaign` setup, last (§3.6 as built): 10 basic recruits and the Hardy Frontline + Well Built party-leader perks on the main hero; 12 looters spawned at the main party; the encounter menu's Attack consequence opens the battle; `AgentProbe` reads every agent before (`OnAgentBuild`, before `AsymHpMissionLogic`) and after Ironflesh | non-hero troops: pre `BaseHealthLimit == MaxHitPoints()`, pre `Health == HealthLimit`, post `HealthLimit == Health == round(ScalePartyPerkBonus(pre base, pre limit))`, base unchanged; main-party troops: flat bonus = 5 (+5 on foot) when the hero has no other troop HP perk, at least one troop with a bonus; looters: no bonus, post = formula; main hero agent: `HealthLimit == MaxHitPoints`, `Health == HitPoints` (snapshot before the mission), other heroes untouched; encounter closed and back on the map | Step 3, DESIGN §5.2 row 3; checklist "looter agent about 45" (vanilla) |
| `smoke_dadg` | 2 | `dadg` profile, reach the map, run `troop_hp_fresh` on `dadg_*` troops | loads; DADG knight about 75-80 | Step 0 "DADG loads"; checklist DADG knight (blocked by UIExtenderEx) |

### 5.2 Later steps

| PLAN item | Test |
|---|---|
| Step 3: agent HP (code built; offline `PartyPerkTests` pass; custom battle covered by `custom_battle_hp`, the scaling function by `party_perk_scaling` and a player campaign battle by `campaign_battle_hp` in §5.1, none run yet) | Built as `campaign_battle_hp`. Still open: battles with mounted troops, an army or a captain, and AI-vs-AI battles (need `CampaignDriver`). Campaign battle: troop `HealthLimit = round(ScalePartyPerkBonus(BaseHealthLimit, Sandbox limit))` and `Health == HealthLimit`; hero agents equal `MaxHitPoints()`. Read the agents with `AgentProbe` (§3.4 as built). The custom battle uses recruits instead of looters, which a CustomGame does not load (§3.5). |
| Checklist "custom battle troops show formula HP" | `custom_battle_hp` (§5.1). |
| Step 4: clamp / wounded cache (code built; fresh-campaign parts covered by `heroes_clamped`, `wounded_cache_sync`, `wounded_limit`, `new_hero_hp`, and simulated by `hp_clamp` and `wounded_cache_resync` in §5.1; the rest below is open; the full old-save fixture is not planned, by user decision 2026-11-28) | Load a save made without Ironflesh (fixture) → every `Hero.HitPoints ≤ MaxHitPoints` after session launch. With `ScaledWoundedLimit = true`: wound via `AddToMemberRosterElementAtIndex`, advance one day, compare the roster wounded count with a manual count. `Hero.IsWounded => HitPoints <= WoundedHealthLimit` (`CS/Hero.cs:317`). |
| Checklist "old save loads with hero HP clamped" | Same fixture. |
| Step 5: Veteran / honour rule (code built; offline `BattleRuleTests`, `VeteranSeedTests` and `RecentBufferTests` pass; in-game tests built, **not run**) | The behaviour exposes a read-only test surface: `MessagesShown` / `MessagesSince(mark)`, `BattlesEvaluated` / `BattlesSince(mark)` (one `BattleRecord` per ended MapEvent: the MapEvent, facts and outcome per side, `MainFought`, `MainCredited`, and every `HeroCredit` with before and after), `TryGetInitial(mapEvent)`, `Battles`, `Fractions`. Expected verdicts are always recomputed with `BattleRule.Evaluate` from the recorded facts, never hard-coded, so a lord who joins changes the expectation, not the verdict of the test. Player lines are rebuilt from English literals (`VeteranAccess`). **`veteran_seeding`** (early in the campaign group): seeded, provider set, main hero has an entry of 0, every other living hero (disabled ones included) has `AgeSeed(age, lord 1.0 / wanderer 0.5 / other 0)`, within `[AgeSeed(age − 0.1), AgeSeed(age)]`; a hero already credited by an ended battle is reported; the top lord's provider value and "Veteran (battles)" line equal the count and `VeteranBattles(count)`. **`veteran_player_battle`** (after `campaign_battle_hp`): 5 more recruits; looters (at least 12, batches of 10, capped at 600) sized to the main party plus every party that may join its side (the `FindNonAttachedNpcPartiesWhoWillJoinPlayerEncounter` filter, `DefaultEncounterModel.cs:375-392`, within 1.5 joining radii, at war with the looters; a lord joined in the 2026-11-28 `campaign_battle_hp` run), so D is near 1; player attacks; `counted_path_exercised` fails if the start check still says "not counted"; at the start the test's own per-side `GetCustomStrength` sums equal `TryGetInitial` and the last "Battle difficulty: …" line equals the start check (rules 1, 4, 5 on those sums); in the mission the main hero's agent is seen and every enemy agent struck down; after the victory (§3.6 as built): one record, `HasWinner`, casualty strength > 0, recorded F0/E0 = start capture plus any joiner (`JoinTracker`), verdict = `Evaluate(facts)`, main hero credited exactly when counted and his agent was built, his count +1 then, every credit +1 from the count captured at the start, and the post-battle line ("Veteran battle counted: X → Y" or "Battle not counted: <reason> (difficulty D, label)"). **`veteran_ai_battle`**: looters sized to a lord party attack it (§3.6 as built); F0/E0 captured, and at the end equal to the start sums plus every party that joined while time ran (`JoinTracker`); after the battle each side's verdict = `Evaluate(facts)`, not a player event, the lord credited exactly when his side counted and he is alive (+1), or his entry gone if he died; his "Veteran (battles)" line follows the count (max HP logged). Autoresolve of the player's battle (main hero not credited, "not in the battle") is still not covered. |
| Checklist "save round-trip keeps counts and snapshots" | Counts: **`veteran_save_roundtrip`** (§3.7 as built): save → assert `ok` → `EndGame` → load → new behaviour instance, both dictionaries identical, provider and top lord's line unchanged → the cleanup deletes the save. Snapshots (PLAN step 6): the same test copies the three body dictionaries before the save and, after the load, checks the creation flag and provider and that every saved entry is unchanged (`BodyAccess.CompareAfterLoad`); entries added by the load backfill are an Info line. |
| Checklist "dead hero's entries removed" | **`veteran_death_cleanup`**: the first lord by `StringId` with a count > 0 who is not the player, not a clan leader, not a companion, not a child and not in a map event or siege is killed with `KillCharacterAction.ApplyByMurder(hero, null, false)`; expected dead, no `Battles` or `Fractions` entry, provider 0, one entry less; since step 6 also no body entry (height, build, weight), after asserting that the lord had one. **`body_death_cleanup`** (right after it): a second lord, picked by the same rules (`BodyAccess.PickKillableLord`) among lords with all three body entries, is killed the same way; expected dead, none of the three entries, each dictionary one entry shorter, `TryGet` false. |
| Step 6: body snapshot (code built; offline `BodyTermConfigTests`, `BodyBehaviorTests` and `ConfigParseTests` pass; in-game tests built, **not run**) | **`body_snapshot`** (fresh campaign, after `hero_hp_fresh`): provider set, creation flag set, config logged (`IronfleshConfig.Describe`, file, warnings); every living hero (disabled ones included) has height, build and weight entries or is pending; every term lies within ±(sum of points)/2; the main hero's snapshot equals its live height (same reader), build and weight (no day has passed), and its HP is full. For the main hero and every lord with a snapshot: the provider term (`AsymHp.BodyTerm(hero)`) equals the test's own recomputation from the stored sliders and `AsymHp.Body` (`BodyAccess.IndependentTerm`, skipped when gender normalisation is on); the "Constitution" line of `MaxHitpoints(c, true)` equals `AsymHp.HeroCore(hero)`, which holds the body term; the explained result rounds to `Hero.MaxHitPoints`; at least one hero has a nonzero term when any points are set. Info only: how many nonzero keys have native and managed height within one 6-bit step and the largest gap (DESIGN §4.4.6 #1), plus a per-hero sample of 20 (by `StringId`) with native, managed, used value, source and the largest absolute difference. **`hero_hp_fresh`** asserts the body provider and adds `BodyAccess.Term` (stored raw sliders with `AsymHp.Body`) to the expected core, so it passes with a nonzero body term. **`body_config`** (after `body_snapshot`): `IronfleshConfig.LoadedFrom` is `...\Ironflesh\ironflesh.json` with no warnings, and re-reading that file gives the active `AsymHp.Body`; then a temp copy of the active settings with the height offset moved by 0.6 from the deployed value (+0.6, or −0.6 when the deployed offset is 0.3 or more, so it also works when the user ships +0.6) is written to `%TEMP%` (never the module folder), read with `IronfleshConfig.LoadFile` (no warnings, equal to the intended settings) and installed in memory in `AsymHp.Body` (a public static field, so no extra setter is needed); for the lord whose stored height stays unsaturated under both offsets (closest to the middle of that 0.4-wide window; the main hero otherwise) the term equals the test's own formula, the term change equals the formula's change (`term_delta`), the term moves when the sample is unsaturated, and max HP moves by the term change within 1; `finally` restores the settings and deletes the temp file, then the term and max HP are back. **`body_new_hero`** (after `body_death_cleanup`): a wanderer from the first wanderer template by `StringId` is created with `HeroCreator.CreateSpecialHero` (as `CompanionsCampaignBehavior.CreateCompanionAndAddToSettlement` does, `CompanionsCampaignBehavior.cs:336-348`) in the first town; right after creation it has no snapshot and is pending; time runs in `UnstoppableFastForward` (main party ignored for 24 h) until the snapshot appears, failing after 3 game hours or 55 real seconds; then the snapshot is present and not pending, height equals the live height, build and weight equal the values after creation (Info only if a day boundary passed), the provider term equals the test's own term, HP within max. Its cleanup always stops time, undoes the ignore and removes the hero with `KillCharacterAction.ApplyByRemove`, logging whether his body entries are gone. Still open: an edited `ironflesh.json` on disk (needs a restart between two runs). |
| Step 7: body lock (code built; in-game test built, **not run**) | **`body_lock`** (after the read-only checks): `BodyLock.Patched` and the creation flag are set, and `Harmony.GetPatchInfo` on `CharacterObject.UpdatePlayerCharacterBodyProperties(BodyProperties, int, bool)` lists a prefix owned by `BodyLock.HarmonyId` (`BodyAccess.BodyLockPrefixOwners`, NoInlining; the test module now references `0Harmony` with `Private=false`). If either the patch flag or the patch info fails (or the creation flag is unset), the test stops there, because an unpatched sink would set a race index that may not exist and the body-changed listeners (including a native key decode) would run with it. DynamicBody's `_unmodifiedBuild` / `_unmodifiedWeight` baseline, which every sink call resets, is saved and restored by reflection. The test calls the patched method directly five times. (A) Same key with other weight, build, race and gender: all four are kept and max HP is unchanged. (B) Height bits of `KeyPart8` changed: the native height afterwards equals the old height within `BodyLockTolerance`. (C) One face deform key (GroupId 1..6) changed through `ProduceNumericKeyWithParams`: the face value survives within 0.05, height is kept, max HP unchanged. This exercises the unverified round trip; if it fails, the fallback kept the old key. (D) Height, weight, build and the face key changed in one call (same race and gender): native and managed height, weight, build, race, gender and max HP unchanged; if the outcome is the merge path the face edit is kept, otherwise the whole static key equals the old one; the path is an Info line (`d/path`). (E) The D request with another race and gender: the outcome is "race or gender change rejected", the whole static key equals the old one, and race, gender, weight, build and max HP are unchanged. Each case logs `BodyLock.LastOutcome`; the body is restored in `finally`. The V key and Ctrl+V paste in the real editor stay manual checks. |
| Checklist "battle difficulty prints" and UI lines | The text is checked through the behaviour's own message buffer (`MessagesSince`, `veteran_player_battle`). That `InformationManager.DisplayMessage` shows it on screen, and the `→` glyph, stay manual checks. |
| Checklist "DADG plate absorption" | Manual only for now. |

---

## 6. Risks and open questions

**Launch:**
- **Workshop Ids by direct launch have never been run** (2.1). If Harmony is not found, the managed loader drops it silently (`ModuleHelper.cs:120-130`). Ironflesh then fails once it uses Harmony. Make `{"event":"loaded"}` plus a Harmony type check the first assertion.
- **Native parsing.** How native code handles the module list and unknown tokens, and how the native workshop scan works, are **(unverified)**.

**DADG:**
- **UIExtenderEx mismatch.** v2.13.3 is installed and v3.0.3 is required. Only the launcher checks this, so a direct launch hides the problem. Install the right version before any `dadg` run.
- **NavalDLC missing.** The loader allows it, but DADG's runtime behaviour without it is **(unverified)**.
- **Brd.ModTools** must be left out of both profiles while its `HeavyAttackDamageModel` does not chain (PLAN Step 0).

**Driving the game:**
- **Scripted character creation and the intro-video skip** are **(unverified)**. The fallback is a hand-made fixture save, stored outside git under `Documents\...\Game Saves` with the `ironflesh_test_` prefix.
- **Exceptions.** A step that escapes its try/catch reaches native code, and the crash UI is **(unverified)**. The timeout and a dump check are the backstop.
- **Determinism.** The seed's category id and whether it fixes campaign RNG are **(unverified)**. Until then, campaign tests compare against values recomputed from each object's own data, not against fixed lords.
- **`TimeControlModeLock`.** Whether it is ever set during the test flow is **(unverified)**.

**Exit and logs:**
- **Exit code.** It is not reliable (`-1` observed). The result file plus the done marker decide.
- **rgl flush timing** is **(unverified)**.
- **Safe-mode prompt** after a killed run is **(unverified)**. `safely_exited = 1` is at engine_config.txt:57, so restore `engine_config.txt` after a kill.

**User data:**
- Config edits (autosave, display mode) touch the user's own files. They need the user's approval, plus a backup and restore.
- Never run while the user is playing (preflight check).
- Saves can hit `SaveLimitReached` (`MBSaveLoad.cs:182-185`).

**Offline layer:**
- **`ProjectReference`** from the test project works (checked 2026-11-28 by `dotnet build` and `dotnet test`); the probe had used a copied DLL.
- **CampaignSystem natives** were not searched, so a pure-looking call could still hit native code **(unverified)**.

**Documentation:**
- **DESIGN.md:225** (fixed 2026-11-28): the "maxed pure fighter" row holds at every level, because `TroopMax = 90` caps the troop floor below core 91.
- **Runtime numbers.** The looter value of 45 is computed for vanilla troop data. Under `dadg` it is **(unverified)**.
