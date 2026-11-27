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

## Step 2: core HP model (DESIGN §4, §5.1-1)

- [ ] `IronfleshFormula`: TroopCore, HeroCore, MightyBlowShare. Keep the constants in one place.
- [ ] `IronfleshCharacterStatsModel : CharacterStatsModel`, which wraps `BaseModel`:
      - `MaxHitpoints`;
      - `WoundedHitPointLimit` = 20% of max;
      - forward `MaxCharacterTier` and `GetTier`.
- [ ] Register through `AddModel` in `OnGameStart` (campaign only).
- [ ] Check every API name marked `// verify` in the sketch: DefaultCharacterAttributes names,
      `PerkObject.SecondaryBonus`, the `ExplainedNumber` constructor and the `LimitMax` signature.

## Step 3: mission logic (DESIGN §5.1-2)

- [ ] `IronfleshMissionLogic.OnAgentBuild`:
      - campaign: scale the Sandbox flat party-perk bonus by `BaseHP/100`;
      - custom battle: set troop HP from TroopCore.
- [ ] Add it in `OnMissionBehaviorInitialize`.

## Step 4: campaign behaviour (DESIGN §5.2 rows 4, 5)

- [ ] After character creation, set `MainHero.HitPoints = MaxHitPoints`.
- [ ] On session launch and daily, clamp every living hero: `HitPoints = Min(HitPoints, MaxHitPoints)`.
- [ ] Optional: top up all heroes once on a new campaign (DESIGN §6.10).

## Step 5: small Harmony fixes (optional)

- [ ] `PayForCrimeAction`: death chance from `HP/MaxHP` instead of `HP×0.01` (DESIGN §5.2 row 6).
- [ ] `TownHorseRaceMissionController`: clamp rider Health to HealthLimit (DESIGN §5.2 row 7).

## Step 6: decisions to make after playtesting

- [ ] Autoresolve: add a `CombatSimulationModel` decorator, or not (DESIGN §5.2 row 9).
- [ ] XP: normalise `CombatXpModel`, or keep Warband-like lower XP from peasants (DESIGN §5.2 row 10).
- [ ] Healing: scale by MaxHP/100, or not (DESIGN §5.2 row 8).
- [ ] WellBuilt (an Athletics perk, +5): keep it or drop it from HP.
- [ ] Social "Presence" term: on or off.
- [ ] Optional MCM settings page for the constants.

## Test checklist

- [ ] The encyclopedia or party tooltip shows the "Constitution" line.
- [ ] A looter agent has HealthLimit about 45, and a DADG knight about 75-80.
- [ ] A hero wounded in battle writes back correctly, and the wounded flag follows 20%.
- [ ] An old save loads with hero HP clamped.
- [ ] Custom battle troops show formula HP.
- [ ] With DADG on, plate absorption still applies (DADG combat log, `Integration.cs:7046-7071`).
