# Ironflesh implementation plan

Section numbers refer to `DESIGN.md`.

## Step 0: preconditions

- [ ] Confirm DADG actually loads. It is missing from `LauncherData.xml`, and its declared NavalDLC dependency is
      not installed (DESIGN §2, §6.9).
- [ ] In Bannerlord-RE, fix `Brd.ModTools` `HeavyAttackDamageModel` so it derives from `AgentApplyDamageModel` and
      forwards to `BaseModel`. Otherwise disable Brd.ModTools while testing Ironflesh with DADG (DESIGN §2).

## Step 1: project skeleton

- [x] `src/Ironflesh/Ironflesh.csproj`: net472, `GameDir` property, `Private=false` references to
      TaleWorlds.Core, Library, Localization, MountAndBlade, CampaignSystem, ObjectSystem, and SandBox.
- [x] `Module/SubModule.xml`: Id `Ironflesh`, depends on Native, SandBoxCore, Sandbox v1.5.7. Add DADG as
      optional / LoadBeforeThis.
- [x] Deploy script (`deploy.ps1`) that copies `Module/` to `<Game>/Modules/Ironflesh`.
- [ ] TODO: add `Bannerlord.Harmony` as a required dependency in `SubModule.xml` and a `Private=false` reference
      to its `0Harmony.dll` in the csproj (DESIGN §5.3). The body lock (Step 7) needs Harmony.

## Step 2: core HP model (DESIGN §4, §5.1-1)

- [x] `AsymHp`: every formula constant in one place (DESIGN §4.3.7, §4.4.5):
      (HP, Veteran and body constants are in; honour-rule and seeding constants come with step 5,
      `NormaliseHeightByGender` with step 6. Also `VanillaBaseHp` and `ScaledWoundedLimit`, see below.)
      - HP: `TroopBase`, `TroopPerLevel`, `TroopMeleeDiv`, `TroopMin`, `TroopMax`, `HeroBase`, `HeroVigorMul`,
        `HeroSkillDiv`, `MeleeShare`, `LeadershipShare`, `HeroPerkScale`, `WoundedFrac`, `PresenceEnabled`
        (functions in the same class: `TroopCore`, `HeroCore`, `MightyBlowShare`);
      - Veteran: `VetXpX0`, `VetXpK`, `VetBattlesB0`, `VetBattlesK`;
      - honour rule: `StrengthSmoothing`, `DCap`, `DMin`, `MinEnemyStrength`, `MinCasualtyStrength`,
        `SiegeLongDays`, `SiegeGruesomeFrac`, `GreatOddsWeight` = 1.0 (off), label cut-offs;
      - seeding: `SeedPerYear`, `SeedAgeStart`, `SeedMaxBattles`, `SeedOccLord`, `SeedOccWanderer`, `SeedDiscount`;
      - body: `BodyHeightPts`, `BodyBuildPts`, `BodyWeightPts` = 0, `NormaliseHeightByGender` = false.
- [x] `AsymHpCharacterStatsModel : CharacterStatsModel`, which wraps `BaseModel`:
      - `MaxHitpoints`: HeroCore (with Body) + 0.5 × perks + VeteranXp + VeteranBattles, **no cap**;
      - `WoundedHitPointLimit` = `WoundedFrac` (20%) of max — **behind `ScaledWoundedLimit = false`** (vanilla 20)
        until the party wounded-hero cache is resynced (DESIGN §5.2 row 2); see step 4;
      - forward `MaxCharacterTier` and `GetTier`.
- [x] Register through `AddModel` in `OnGameStart` (campaign only).
- [x] Check every API name marked `// verify` in the sketches: DefaultCharacterAttributes names,
      `PerkObject.SecondaryBonus`, the `ExplainedNumber` constructor, `HeroDeveloper.TotalXp` visibility.
      (checked via MCP and the compiler; MightyBlow uses the vanilla `PerkHelper` call on a probe instead of
      `SecondaryBonus`).

## Step 2b: automated tests (docs/TESTING.md)

- [x] Split `AsymHp` into `AsymHp.Math.cs` (constants, pure functions) and `AsymHp.Game.cs` (adapters).
- [x] Layer 1: `tests/Ironflesh.Tests` (xUnit, net472), 97 tests at step 2b (114 after steps 3-4, the step 3-4 harness tests and the review fixes), `dotnet test tests/Ironflesh.Tests`.
- [x] Layer 2 module `tests/IronfleshTests`: step runner, menu and character-creation drivers, and the tests
      `harness_loaded`, `model_is_wrapper`, `new_hero_hp`, `troop_hp_fresh`, `hero_hp_fresh`, `explained_lines`
      and `wounded_limit_vanilla` (renamed `wounded_limit` in Step 4). It builds, but has **never run in game**.
- [x] Runner `tools/Invoke-IronTest.ps1` (+ `.cmd`). It has been exercised with `-DryRun` only.
- [ ] First real run: `powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1`. Steam
      must be running and the game closed. Check that the following work (all **unverified**):
      - the intro-video skip;
      - scripted character creation;
      - Harmony found by Id;
      - the explanation strings;
      - the quit after the done marker.

      Tune the settle waits and timeouts from the logs.
- [x] Custom-battle setup (`TestSetup.CustomBattle`, `MenuDriver.StartCustomBattleGame`, `AgentProbe`): runs after
      the campaign group in the same launch. Built, **never run in game**.
- [x] Player campaign battle without `CampaignDriver`: `campaign_battle_hp` spawns a looter party next to the main
      party and opens the battle the way the encounter menu's Attack does (TESTING §3.6 as built). Built, **not run
      in game**.
- [ ] `CampaignDriver` (time skip, AI battles, save and reload) and `smoke_dadg`. The
      `smoke_dadg` test is blocked by UIExtenderEx v3.0.3. A full old-save fixture test is not planned (user
      decision 2026-11-28); `hp_clamp` simulates it.

## Step 3: mission logic (DESIGN §5.1-2)

Built 2026-11-28 in `src/Ironflesh/AsymHpMissionLogic.cs`; checked against code, **unverified in game**.

- [x] `AsymHpMissionLogic.OnAgentBuild` (humans with a `Character` only; mounts get their own `OnAgentBuild`
      call and are filtered by `IsHuman`):
      - [x] campaign: scale the Sandbox flat party-perk bonus by `BaseHP/100`
            (`AsymHp.ScalePartyPerkBonus`, rounded; Health kept full; heroes untouched);
      - [ ] campaign: mark that the main hero got an agent in the current `MapEvent` (before the `IsHero` return).
            Only a marked hook comment; implemented with Step 5;
      - [x] custom battle (`CustomGame` or a subclass, matched by type name; not multiplayer, not `EditorGame` or
            other mods' game types): `BaseHealthLimit`, `HealthLimit` and `Health`
            = `round(TroopCore(agent.Character))` for every human, generals included.
      - [x] try/catch around the body: on failure the agent keeps its vanilla HP and the error is logged.
- [x] Add it in `OnMissionBehaviorInitialize` (enough: `Mission.AfterStart` calls it before any agent exists,
      `Mission.cs:3369-3383`).
- [x] Unit tests: `PartyPerkTests` (45 + 28 -> 57.6, rounded 58; 100 unchanged; no bonus unchanged; bounds).
- [x] In-game tests written, not run: `custom_battle_hp` (every human agent at `round(TroopCore)`, mounts
      unchanged) and `party_perk_scaling` (`AsymHpMissionLogic.ScaledTroopHealthLimit` equals the pure formula).
- [x] In-game test written, not run: `campaign_battle_hp` (main party with 10 recruits and the Hardy Frontline and
      Well Built party-leader perks attacks 12 spawned looters; per agent, before and after Ironflesh: troop base =
      `MaxHitPoints()`, Sandbox limit = base + flat bonus, Ironflesh limit = Health =
      `round(ScalePartyPerkBonus)`; looters unchanged; main hero at `MaxHitPoints` / `HitPoints`).

## Step 4: campaign behaviour (DESIGN §5.2 rows 2, 4, 5)

Built 2026-11-28 in `src/Ironflesh/AsymHpCampaignBehavior.cs`; checked against code, **unverified in game**.

- [x] On session launch and daily, clamp every living hero: `HitPoints = Min(HitPoints, MaxHitPoints)`. Writes only
      when above max, because the setter returns early on an equal value (`Hero.cs:381-383`).
- [x] Full HP after character creation: `AsymHpCampaignBehavior` at `OnCharacterCreationIsOverEvent` `i == 9`
      (moved here from Step 6 because the first run showed 36/43). Step 6 must refill again after its snapshot.
- [ ] Optional: top up all heroes once on a new campaign, after the body sweep (DESIGN §6.10).
- [x] Clear static state in `OnGameEnd` (and `OnGameStart`): `AsymHp.ResetState()` resets the providers and
      `ScaledWoundedLimit`. There is no static `Instance` yet.
- [x] Resync the party wounded-hero cache (`TroopRoster._totalWoundedHeroes`) through a cached reflection delegate to
      the private `TroopRoster.InitializeCachedData` (`TroopRoster.cs:146`), for the member and prison rosters of
      `MobileParty.All` and `Settlement.All`: on session launch and hourly; for the involved parties at
      `MapEventStarted` and `MapEventEnded`; for the hero's party and prison rosters at `HeroGainedSkill`,
      `HeroLevelledUp` and `PerkOpenedEvent`. A version bump follows a change in any of the four cached totals.
      `ScaledWoundedLimit` is turned on at session launch only when the delegate binds (DESIGN §5.2 row 2). The
      resync time is logged at session launch; the hourly cost is **unmeasured**. Attribute points raise no event,
      so drift from them is fixed only by the hourly sweep.
- [x] Every campaign handler is wrapped in try/catch; a failed resync turns `ScaledWoundedLimit` off for the session
      and recounts once under the vanilla limit.
- [x] In-game tests `heroes_clamped`, `wounded_cache_sync`, `wounded_limit` (was `wounded_limit_vanilla`) and
      `new_hero_hp` (now asserts full HP), plus `hp_clamp` (old-save clamp simulated by writing `Hero._health`) and
      `wounded_cache_resync` (a stale cache made by raising max HP without an HP write, then fixed); not run yet. A
      real old-save fixture test is still open (TESTING §5.2).

## Step 5: Veteran behaviour (DESIGN §4.3)

- [ ] `IronfleshVeteranBehavior`: battle counter `Dictionary<string,int>` keyed by `Hero.StringId`
      (`Ironflesh_Battles_v1`) plus the fractional-remainder dictionary (empty in v1). Remove both entries on
      `HeroKilledEvent`.
- [ ] Initial strengths: add `GetCustomStrength` per side on `OnPartyAddedToMapEventEvent`; drop the cache at
      `MapEventEnded`; fall back to `StrengthRatio` when loaded mid-battle.
- [ ] Honourable rule at `MapEventEnded`, per side:
      - not an errand: only the raid **attacker** is excluded; forcing volunteers or supplies are excluded;
      - `HasWinner` (losses count), casualty strength > 0, `E0 ≥ 3.0`, `D ≥ 0.5`;
      - a siege assault side also counts when long (`SiegeStartTime.ElapsedDaysUntilNow` ≥ `SiegeLongDays` = 7) or gruesome (own casualties ≥ 25%
        of own F0).
- [ ] Hero filter: `Troops ∪ WoundedInBattle`; skip heroes wounded before the battle and `DiedInBattle`; main hero
      only with the mission mark.
- [ ] Display: "Battle difficulty: N (label)" at `MapEventStarted` and on the player's late join; post-battle
      "Veteran battle counted: X -> Y" or "Battle not counted: <reason>".
- [ ] Tuning log for every event: type, F0, E0, D, `StrengthRatio`, casualties, siege days and kill counters,
      decision.
- [ ] Seeding:
      - `SeedAll` by age at `OnNewGameCreatedPartialFollowUpEndEvent`, and at `OnGameLoadedEvent` when the
        `__seeded` sentinel is missing;
      - main hero = 0 at `OnCharacterCreationIsOverEvent` `i == 0`;
      - main hero on an existing save from `IStatisticsCampaignBehavior` (won + lost − villagesRaided), fallback to
        the age seed;
      - `HeroCreated` by age, `HeroComesOfAgeEvent` = 0.

## Step 6: body snapshot behaviour (DESIGN §4.4)

- [ ] `IronfleshBodyBehavior`: two `Dictionary<string,float>` (height01, build01) plus `_creationDone`.
- [ ] Snapshot the main hero and every living hero at `OnCharacterCreationIsOverEvent` `i == 9`, then refill
      main-hero HP. `HeroCreated` → pending → next `HourlyTickEvent`. Backfill on `OnGameLoadedEvent`. Remove on
      `HeroKilledEvent`.
- [ ] Height: native `GetParamsFromKey` → `HeightMultiplier`; managed decode as fallback, logged side by side;
      `KeyPart8 == 0` → 0.5.

## Step 7: Harmony body lock (DESIGN §4.4.4 #4)

- [ ] Prefix on `CharacterObject.UpdatePlayerCharacterBodyProperties(BodyProperties, int, bool)` after creation:
      keep Weight, Build, race and gender; copy height and body (`GroupId == 0`) key weights from the old key;
      allow face and hair. Do not hide the Body tab.
- [ ] Fallback if the key round trip is not exact: keep the old static key when height or body keys differ.

## Step 8: small Harmony fixes (optional)

- [ ] `PayForCrimeAction`: death chance from `HP/MaxHP` instead of `HP×0.01` (DESIGN §5.2 row 6).
- [ ] `TownHorseRaceMissionController`: clamp rider Health to HealthLimit (DESIGN §5.2 row 7).

## Step 9: decisions to make after playtesting

- [ ] Autoresolve: add a `CombatSimulationModel` decorator, or not (DESIGN §5.2 row 9).
- [ ] XP: normalise `CombatXpModel`, or keep Warband-like lower XP from peasants (DESIGN §5.2 row 10).
- [ ] Healing: scale by MaxHP/100, or not (DESIGN §5.2 row 8).
- [ ] WellBuilt (an Athletics perk, +5): keep it or drop it from HP.
- [ ] Social "Presence" term: on or off.
- [ ] Siege walls in D, judged from the logged `StrengthRatio` (DESIGN §4.3.2).
- [ ] Underdog weight (`GreatOddsWeight` 1.5 above D 1.5): on or off.
- [ ] Thresholds from the tuning log: `DMin`, `MinEnemyStrength`, `SiegeLongDays`, `SiegeGruesomeFrac`, label
      cut-offs, B0/k2 and the seed rate (how often AI lords fight).
- [ ] Gender normalisation of height, from the body log.
- [ ] Optional soft cap on the veteran terms.
- [ ] Optional MCM settings page for the constants.
- [ ] v2: "downs" term (DESIGN §4.3.4).

## Test checklist

- [ ] The encyclopedia or party tooltip shows the "Constitution" and both "Veteran" lines; hero HP has no cap.
- [ ] A looter agent has HealthLimit about 45, and a DADG knight about 75-80.
- [ ] A hero wounded in battle writes back correctly, and the wounded flag follows 20%.
- [ ] An old save loads with hero HP clamped.
- [ ] Custom battle troops show formula HP.
- [ ] With DADG on, plate absorption still applies (DADG combat log, `Integration.cs:7046-7071`).
- [ ] "Battle difficulty: N (label)" prints at the start of the player's battle and on a late join.
- [ ] Counted: lone player vs 6 looters; a lost battle; **defending a village at about 1:1**; a hard siege assault
      (≥ 7 days or ≥ 25% own losses) even at D < 0.5.
- [ ] Not counted, with the right reason: raiding a village (raid); big party vs 1-2 looters (too small or too
      easy); surrender without fighting (no fighting); a main hero who stayed out of the mission.
- [ ] The tuning log has a line for every AI event.
- [ ] Save round-trip keeps battle counts and body snapshots. Adding Ironflesh to an existing save seeds the main
      hero from the statistics. Removing Ironflesh leaves a loadable save.
- [ ] A dead hero's entries are removed.
- [ ] Body lock: after creation, V-key face and hair edits are kept, while height, build, weight, race and gender
      are not changed. Ctrl+V paste is locked too.
- [ ] Native and managed height agree for a sample of heroes; a new hero gets a snapshot within one in-game hour.
