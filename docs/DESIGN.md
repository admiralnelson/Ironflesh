# Ironflesh design: asymmetric (Warband-style) HP for Bannerlord 1.5.7 with Dell'Arte Della Guerra

Status: design study. Nothing has been built or tested in game. All claims come from the decompiled code and game files. Unverified points are marked **(unverified)**. Claims that a design decision depends on are marked **[C]**.

Decisions taken (2026-11-28):

- Athletics plays no part in the HP formula.
- Troops use their best melee skill (OneHanded, TwoHanded or Polearm). Dell'Arte troops carry only the eight combat skills, so a non-combat skill would be 0 for almost all of them.
- Heroes use a composite skill term: 80% best melee skill plus 20% Leadership.

The decompiled sources live in the sibling repo `Bannerlord-RE` (`<RE>` = `D:\Reverse Engineer\Bannerlord-RE`). Path abbreviations used in citations:

| Prefix | Path |
|---|---|
| `CS/` | `<RE>/out/decompiled/TaleWorlds.CampaignSystem/TaleWorlds/CampaignSystem/` |
| `MB/` | `<RE>/out/decompiled/TaleWorlds.MountAndBlade/TaleWorlds/MountAndBlade/` |
| `SB/` | `<RE>/out/decompiled/SandBox/Sandbox/` |
| `Core/` | `<RE>/out/decompiled/TaleWorlds.Core/TaleWorlds/Core/` |
| `DADG/` | `<RE>/out/decompiled-mods/DellarteDellaGuerra/` |
| `Game/` | `D:\steam\steamapps\common\Mount & Blade II Bannerlord\` |
| `WB/` | `D:\steam\steamapps\common\MountBlade Warband\` |

---

## 1. How HP works today, end to end

### 1.1 Where max HP comes from (campaign)

- **[C] One source.** `CharacterStatsModel.MaxHitpoints(CharacterObject, bool)` is an abstract member of a model with four members: `MaxCharacterTier`, `MaxHitpoints`, `GetTier` and `WoundedHitPointLimit(Hero)` (`CS/ComponentInterfaces/CharacterStatsModel.cs:5-14`). Only one implementation is registered: `DefaultCharacterStatsModel` (`CS/SandBoxManager.cs:239`). Sandbox, StoryMode, DADG and Brd.ModTools do not replace it.
- **[C] The formula is a flat 100 plus perks.** It is `new ExplainedNumber(100f)` plus perk adds (`CS/GameComponents/DefaultCharacterStatsModel.cs:28-39`):
  - personal: Trainer +2, ThickHides +5, DoctorsOath +5, FortitudeTonic +5, WellBuilt +5, UnwaveringDefense +5, PreventiveMedicine +5;
  - +10 FortitudeTonic for a hero in someone else's party;
  - the Athletics MightyBlow epic perk, +1 per Athletics point above 250.

  Values are at `CS/CharacterDevelopment/DefaultPerks.cs:1956,1967,1985,2094,2113,2283,2287,2299`, and the 250 threshold at `DefaultCharacterDevelopmentModel.cs:71`. No attribute or level enters the formula. The only skill term is the MightyBlow epic perk.
- **[C] It is computed on every call.** `CharacterObject.MaxHitPoints()` is `MathF.Round(CharacterStatsModel.MaxHitpoints(this).ResultNumber)` for heroes and troops alike, with no cache (`CS/CharacterObject.cs:326-329`).
- **[C] Regular troops are exactly 100.** The personal perk adds need `character.GetPerkValue`, which returns false for non-heroes (`CS/CharacterObject.cs:668-674`, `CS/../Helpers/PerkHelper.cs:97,101,110`).
- **[C] Troop current HP is always full.** `CharacterObject.HitPoints` returns `Hero.HitPoints` for a hero and `MaxHitPoints()` otherwise, so a troop has no persistent damage (`CS/CharacterObject.cs:176-183`).
- **[C] Troops have no attributes.** The NPCCharacter XML has no HP field and no attribute element (`Game/XmlSchemas/NPCCharacters.xsd:262-360,430-468`). It only carries `level`, `skills`/`skill_template` and traits (`Core/BasicCharacterObject.cs:317-337,425-426`). Attributes live only on `Hero` (`CS/Hero.cs:73,239`). `GetAttributeValue` exists only on `Hero` and returns 0 when there are none (`CS/Hero.cs:1289-1295`).
- Troop tier is `clamp(ceil((Level-5)/5), 0, 6)` (`DefaultCharacterStatsModel.cs:18-24`).
- **[C] Outside the campaign the source is different.** Custom battle uses `BasicCharacterObject.MaxHitPoints()` = race monster `hit_points` (`Core/BasicCharacterObject.cs:135,236-239`), which is human = 100 (`Game/Modules/Native/ModuleData/monsters.xml:14-19`). `CustomBattleAgentStatCalculateModel` never writes health (`MB/CustomBattleAgentStatCalculateModel.cs:20-49`).

### 1.2 Hero storage

- **[C]** Current hero HP is stored in `Hero._health`, which is a saved field (`CS/Hero.cs:86-87`).
- The setter (`CS/Hero.cs:377-404`):
  - turns values below 0 into 1 (0 itself is kept);
  - clamps values above `CharacterObject.MaxHitPoints()` down to it;
  - fires roster updates and `OnHeroWounded` when the value crosses `WoundedHealthLimit`.

  The clamp only runs on a write. Lowering max HP does not shrink a stored `_health` until something writes it. Vanilla re-clamps explicitly after a perk reset (`PerkHelper.cs:25`, `CampaignBehaviors/PerkResetCampaignBehavior.cs:309`).
- **[C]** A hero counts as wounded when `HitPoints <= WoundedHealthLimit` (`CS/Hero.cs:246,317`). The default limit is a **flat 20** (`DefaultCharacterStatsModel.cs:13-16`).
- A new hero starts at `HitPoints = characterObject.MaxHitPoints()` (`CS/Hero.cs:2021`). The main hero is then forced to `HitPoints = 100` (`CS/CharacterCreationContent/CharacterCreationContent.cs:141`).

### 1.3 Agent spawn (missions)

- `AgentBuildData` has no health field.
- **[C]** `Mission.CreateAgent` sets `agent.Character` (`MB/Mission.cs:3592`). The `Agent.Character` setter then sets `Health = character.HitPoints`, `BaseHealthLimit = character.MaxHitPoints()` and `HealthLimit = BaseHealthLimit` (`MB/Agent.cs:1268-1283`).
- Next comes `BuildAgent`, then `Agent.Build`, then `InitializeAgentProperties`, then `AgentStatCalculateModel.InitializeAgentStats` (`MB/Agent.cs:4632-4639,3302-3306`, `MB/AgentDrivenProperties.cs:900-904`). After that `MissionBehavior.OnAgentBuild` runs (`MB/Mission.cs:3830-3843`).
- **[C] Sandbox step** (`SB/GameComponents/SandboxAgentStatCalculateModel.cs:44-84`). Heroes keep the setter values. For non-heroes (troops and mounts) it runs `HealthLimit = this.GetEffectiveMaxHealth(agent)` and `Health = HealthLimit` (lines 81-82; I re-checked this). `GetEffectiveMaxHealth` (`:600-675`) behaves as follows:
  - heroes get `Character.MaxHitPoints()`;
  - troops get `BaseHealthLimit` plus flat party-leader perks: ThickHides +5, HardyFrontline +5, PickedShots +5 (ranged), WellBuilt +5 / HardKnock +3 / UnwaveringDefense +10 (foot or infantry), and MinisterOfHealth epic;
  - mounts get Sledges and Veterinary.
- **[C]** Note that line 81 is a virtual call on the Sandbox instance itself. A decorator that only overrides `GetEffectiveMaxHealth` would not be called there.
- Mount HP comes from the item, `GetModifiedMountHitPoints()` (`MB/Mission.cs:4019-4027`), and is independent of human HP.
- The HUD bar fills by `Health/HealthLimit` (`MissionAgentStatusVM.cs:698-702`), so it displays any max HP correctly.

### 1.4 Damage, killed or unconscious

- `HandleBlow` caps damage at the current Health and kills the agent when `Health < 1` (`MB/Agent.cs:4866-4925`).
- Knockback, knockdown and dismount fire when `damage >= HealthLimit*(resistance-penetration)`, so low-HP agents fall more easily (`MB/MissionCombatMechanicsHelper.cs:26-80`).
- Stagger and shrug-off use an absolute threshold of 5 (`Game/Modules/Native/ModuleData/managed_core_parameters.xml:76-83`).
- Killed versus unconscious never reads HP. The probability is `1 - PartyHealingModel.GetSurvivalChance(...)` (`MB/Mission.cs:4389-4419`, `SB/GameComponents/SandboxAgentDecideKilledOrUnconsciousModel.cs:13-37`). Survival chance depends on surgeon skill, level, perks, and for heroes armour and age, with the denominator ×51 for heroes (`CS/GameComponents/DefaultPartyHealingModel.cs:60-103`).

### 1.5 Write-back

- **[C]** `Agent.OnRemove` calls `Origin.OnAgentRemoved(Health)`. `PartyAgentOrigin` and `PartyGroupAgentOrigin` then set `Hero.HitPoints = max(1, round(Health))`, and the Hero setter clamps it to campaign max (`CS/AgentOrigins/PartyAgentOrigin.cs:171-176`, `PartyGroupAgentOrigin.cs:125-130`).
- A wounded hero gets `MakeWounded`, which sets HP to 1 (`CS/Hero.cs:1926-1931`).
- `SimpleAgentOrigin` (tournaments, arena) and `CustomBattleAgentOrigin` write nothing.
- Conclusion: hero mission max HP and campaign max HP must come from the same source. That source is `CharacterStatsModel`.

### 1.6 Healing

- Hero healing is absolute HP per day (`DefaultPartyHealingModel.cs:189-228`):
  - 11 base;
  - +8 in a fortification;
  - 20 for prisoners, but only up to `WoundedHealthLimit` (`PartyHealCampaignBehavior.cs:210-225`);
  - −19 when starving.
- Battle-end healing: PreventiveMedicine gives 30% of the missing HP (relative), and WalkItOff a flat +10 (`:230-240`).
- Regular troops heal as a count of troops per day, not as HP.

### 1.7 Autoresolve

- **[C]** Damage per simulated hit is `(0.5..1.0) × 40 × (powerA/powerB)^0.7 × advantage`, then perks and morale (`CS/GameComponents/DefaultCombatSimulationModel.cs:19-27`). Power depends only on tier, or on level for heroes (`DefaultMilitaryPowerModel.cs:221-229`).
- **[C]** A regular troop is downed in one roll, `RandomInt(MaxHitPoints()) < damage` (`CS/MapEvents/MapEventSide.cs:851`). A hit that does not down it leaves nothing behind.
- Heroes lose `Hero.HitPoints` directly (`:427-430`) and roll for survival once `IsWounded` (`:836-850`).
- Asymmetric troop max HP therefore affects autoresolve automatically, through `MaxHitPoints()`.

### 1.8 XP

- Combat XP per hit is `min(damage, victimMaxHP) + (fatal ? victimMaxHP : 0)`, times power terms (`CS/GameComponents/DefaultCombatXpModel.cs:28,40`).
- Skill XP uses the ratio `min(dmg, HealthLimit)/HealthLimit` (`SB/Missions/MissionLogics/BattleAgentLogic.cs:108-114`), so it adapts on its own.

---

## 2. What Dell'Arte Della Guerra changes

- **[C] DADG does not touch max HP.** It registers no `CharacterStatsModel`, `AgentStatCalculateModel`, `PartyHealingModel`, `CombatSimulationModel` or `AgentDecideKilledOrUnconsciousModel`, and no Harmony patch targets HP. Its `AddModel` calls are at `DADG/DellarteDellaGuerra.Integration.cs:295-311,2013,7192-7194`, `Bannerlord.PrivateWars.cs:367-371` and `Bannerlord.Cannons.cs:4042`.
- **[C] It changes damage** through three chained models installed in `InitializeGameStarter`, for every game type including custom battle. They are installed only when `EnableCombatOverhaul=true`, which is the shipped value (`Integration.cs:287-290,7185-7195`; `Game/Modules/DellarteDellaGuerra/config/dadg.config.xml:10`):
  1. `DadgAgentApplyDamageModel.ApplyGeneralDamageModifiers` calls `BaseModel` first, then multiplies by `1 - absorption[material, blow, weaponClass]` for human victims (`Integration.cs:7209-7248`). Examples: plate versus a one-handed sword cut 0.88, versus a two-handed sword 0.94; mail versus pierce 0; cloth 0 (`ModuleData/CustomXml/dadg_combat_items.xml:4-67`). **Firearms always get 0 absorption** (`DADG/DellarteDellaGuerra.Domain.cs:5724-5729`), although vanilla armour still applies inside `BaseModel`.
  2. `DadgStrikeMagnitudeModel` multiplies half-sword swings by 0.7 and applies a non-tip thrust penalty (lance 0.45, pike 0.3). Missiles pass through (`Integration.cs:7519-7557`).
  3. `DadgItemValueModel`, which only affects item value.
- Gun numbers (`ModuleData/Firearm/firearm_items.xml:13,35,54,70`): arquebus thrust 105, handgonne 90, lgarquebus 120, plus a 30-damage ball. Cannonballs are 200/300 (`Cannons/cannon_items.xml:8,20`). Whether missile damage equals launcher plus ammo is **(unverified)**.
- The only HP-relative DADG code is copied from vanilla, in the joust controller:
  - the player's `Health = HeroObject.HitPoints` (`DADG/DellarteDellaGuerra.cs:1319-1322`);
  - XP ratio `dmg/HealthLimit` (`:1511-1519`).

  Both behave correctly with asymmetric HP.
- **Is DADG tuned against ~100 HP?** No code encodes 100 in the damage pipeline (the verifier refuted the opposite claim). The tuning tool (`dadg_combat_items.xml:2`, `tools/combat/apply_combat_data.py`) is undocumented. The fair reading:
  - Guns and cannons kill a 42-HP or 100-HP agent alike, so HP barely matters against them.
  - Plate absorption of about 88-94% of sword damage, combined with roughly doubled HP for knights, makes plated elites much tankier against peasant swords. This compounds the asymmetry.
  - Treat the balance intent as **(unverified)**.
- **[C] Brd.ModTools already breaks DADG.** `HeavyAttackDamageModel : SandboxAgentApplyDamageModel` (`<RE>/src/Brd.ModTools/AnimationLogger/HeavyAttackDamageModel.cs:18`) is registered in `OnGameStart` (`PlayerAnimationLoggerSubModule.cs:69-78`), so it becomes the last model and ignores `BaseModel`. With both mods enabled, DADG's armour absorption is silently skipped, in campaign and in custom battle. Fix it by deriving from `AgentApplyDamageModel` and forwarding to `BaseModel`.
- Open: `SubModule.xml` declares NavalDLC as LoadBeforeThis, but NavalDLC is not installed. DADG is also not in `LauncherData.xml`. Whether DADG actually loads in your setup is **(unverified)**.

---

## 3. Warband reference and mapping

- `WB/Modules/Native/skills.txt:38`: Ironflesh gives "+2 hit points" per point. It is a STR skill with max 10.
- **[C]** The formula is **HP = 35 + STR + 2×Ironflesh**. The constant 35 comes from a web guide and is not in local files **(unverified)**. It matches the data:
  - Farmer: STR 7, Ironflesh 0, so 42 (`WB/Modules/Native/troops.txt:178-182`).
  - Peasant Woman and Looter: also 42 (`:934-938`, `:794-798`).
  - Swadian Knight: level 28, STR 7, Ironflesh 5 (`:311-315`), plus random per-level points. Estimated at about 55-65 HP **(unverified)**.
  - A strong player with STR about 30 and Ironflesh 10 reaches 85-100+.
- **Charisma, honestly:** in Warband, Charisma does **not** raise HP. Its skills are Leadership and Prisoner Management (`skills.txt:3-4`). "Max charisma gives 100 HP" is not Warband behaviour. Bannerlord's nearest attribute is Social (Charm, Leadership, Trade). I offer it below as an **optional, off-by-default** "Presence" term so you can choose.
- Mapping to Bannerlord (`Core/DefaultCharacterAttributes.cs:56-61`, `Core/DefaultSkills.cs:88-105`, `DefaultCharacterDevelopmentModel.cs:59-69`; attributes run 0..10, skills 0..300):

| Warband | Bannerlord hero | Bannerlord troop (no attributes) |
|---|---|---|
| STR (about 7..30) | Vigor ×3 (0..30), plus the Endurance attribute (0..10) | Level (0.6/level) |
| Ironflesh ×2 (0..20) | (0.8 × best melee + 0.2 × Leadership) / 15 (0..20) | best melee / 8 |
| CHA | the 20% Leadership share above; optional Social "Presence" term, off by default | n/a |

Why melee: Ironflesh is a STR skill in Warband, and OneHanded, TwoHanded and Polearm are the Vigor skills in Bannerlord (`Core/DefaultSkills.cs:88-90`). Vigor + melee mirrors STR + Ironflesh. Athletics was dropped by choice. Leadership is a Social skill (`Core/DefaultSkills.cs:101`); its 20% share answers the wish that charisma count a little.

Skill coverage in Dell'Arte troop XML (`Game/Modules/DellarteDellaGuerra/ModuleData/characters/*.xml`): OneHanded 158, Athletics 157, Polearm 154, TwoHanded 149, Throwing 149, Bow 149, Riding 148, Crossbow 129 entries. Every non-combat skill appears 1 to 4 times. Troops therefore cannot use Leadership.

---

## 4. Proposed asymmetric formula

### 4.1 Troops (only Level and skills exist)

```
Melee    = max(OneHanded, TwoHanded, Polearm)
TroopHP  = clamp(36 + 0.6 × Level + Melee / 8, 35, 90)
```

The formula uses only `BasicCharacterObject.Level` and `GetSkillValue`, both virtual on `BasicCharacterObject` (`Core/BasicCharacterObject.cs:113,275`). The same function therefore works in custom battle.

Ranged troops with low melee skill get less HP. This matches Warband, where archers usually had low Ironflesh.

Party-leader troop perks in missions are scaled by `BaseHP/100`, because the flat +5..+28 was sized for 100.

Representative DADG troops (level and skills from `ModuleData/characters/dadg_spnpccharacters.xml` and others):

| Troop | Lvl | Best melee | **HP** | Vanilla |
|---|---|---|---|---|
| villager_vlandia (template skills, estimated about 20) | 1 | ~20 | **≈39** (unverified) | 100 |
| looter | 6 | 40 | **45** | 100 |
| dadg_lowland_shire_levy | 6 | 45 | **45** | 100 |
| dadg_swiss_mercenary | 6 | 55 | **47** | 100 |
| vlandian_levy_crossbowman | 11 | 40 | **48** | 100 |
| dadg_hiberno_maghery_levy | 6 | 65 | **48** | 100 |
| vlandian_recruit "English Shire Levy" | 6 | 100 | **52** | 100 |
| dadg_burg_inf_t1 | 12 | 90 | **54** | 100 |
| (hypothetical mid troop) | 16 | 120 | **61** | 100 |
| (hypothetical mid-upper troop) | 21 | 150 | **67** | 100 |
| dadg_lowland_knight | 26 | 190 | **75** | 100 |
| dadg_burg_cav_t3 | 36 | 145 | **76** | 100 |
| dadg_swiss_veteran_pikeman | 26 | 205 | **77** | 100 |
| breton_chevalier_t8 | 36 | 180 | **80** | 100 |
| dadg_hiberno_knight | 31 | 200 | **80** | 100 |
| vlandian_champion | 31 | 240 | **85** | 100 |

Example: a Shire Levy under a leader with every foot perk (vanilla +28) gets 45 + 28×0.45 ≈ **58**, instead of 73 without scaling.

### 4.2 Heroes (attributes, skills and perks)

```
Skill    = 0.8 × max(OneHanded, TwoHanded, Polearm) + 0.2 × Leadership     // 0..300
HeroCore = 35 + 3×Vigor + Endurance + Skill/15  [+ Social, optional "Presence"]
HeroCore = max(HeroCore, TroopHP(level, skills))     // lords never weaker than troops of their level
HeroHP   = min(HeroCore + 0.5 × (vanilla perk total, without MightyBlow), 130)
```

The "vanilla perk total" is `BaseModel.MaxHitpoints(c).ResultNumber - BaseNumber`. Athletics is kept out of HP, so the Athletics MightyBlow epic term (+1 per Athletics point above 250) is subtracted from that total. The other HP perks stay, WellBuilt (an Athletics perk, flat +5) included, because they are perk choices rather than skill scaling. Removing WellBuilt as well is an open choice. All attribute and skill values in the table below are illustrative **(unverified)** as actual game values.

| Hero | Vigor | End | Melee | Lead | Perks (no MightyBlow) | Core | **HP** |
|---|---|---|---|---|---|---|---|
| New player (typical creation spread) | 3 | 3 | 40 | 10 | 0 | 49 | **49** |
| Mid player, about L20 | 6 | 5 | 150 | 80 | +15 | 67 | **75** |
| Typical NPC lord, L25 | 5 | 4 | 180 | 100 | 0 | 65, troop floor 74 | **74** |
| Maxed pure fighter, all 7 personal HP perks | 10 | 10 | 300 | 0 | +32 | 91 | **107** |
| Maxed player, all perks | 10 | 10 | 300 | 300 | +32 | 95 | **111** |
| Maxed, all perks, Presence on (Social 10) | 10 | 10 | 300 | 300 | +32 | 105 | **121** |

The wounded limit becomes **20% of max**: 8 HP for a 42-HP hero, 22 for a 111-HP hero.

---

## 5. Implementation plan

### 5.1 Hooks chosen

1. **[C] `CharacterStatsModel`, the core.** Decorate it through `AddModel<CharacterStatsModel>` in `OnGameStart`. That runs after every module's `InitializeGameStarter` (`CS/Campaign.cs:1287-1296`, `MB/MBGameManager.cs:96-100,145-152`), so it wraps whatever is last. The last registered model wins (`Core/GameModelsManager.cs:15-23`, `CS/CampaignGameStarter.cs:56-76`). DADG does not use this model type, so there is no conflict. This one hook covers hero max HP and its clamp, troop `BaseHealthLimit`, hero agents, write-back, autoresolve, XP and the UI.
2. **Mission post-processing in a `MissionLogic.OnAgentBuild`**, not an `AgentStatCalculateModel` decorator, for two verified reasons:
   - Sandbox calls its own `GetEffectiveMaxHealth` (`SandboxAgentStatCalculateModel.cs:81`), so a decorator override never runs there.
   - `SetAILevelMultiplier` is non-virtual and is called on the active model by tournaments (`SB/Tournaments/MissionLogics/TournamentBehavior.cs:208,217`). A decorator would swallow it, and tournament AI scaling would break.

   `OnAgentBuild` runs after `InitializeAgentStats` (`MB/Mission.cs:3830-3843`). It does two things:
   - in campaign, scales the flat troop party-perk bonus;
   - in custom battle, sets troop HP from the formula, because `BasicCharacterObject` bypasses `CharacterStatsModel`.

   Scripted overrides such as the duel still win, because they run after spawn.
3. **A campaign behaviour** for clamping on load and for full HP after character creation.
4. **Optional Harmony** for two small fixes: `PayForCrimeAction` and `TownHorseRaceMissionController`. Harmony is already installed, since DADG depends on it.

### 5.2 Assumptions of ~100, with fixes

| # | Location | Assumption | Fix |
|---|---|---|---|
| 1 | `DefaultCharacterStatsModel.cs:28` | base 100 for all | the new model (4.1, 4.2) **[C]** |
| 2 | `DefaultCharacterStatsModel.cs:13-16`, used at `Hero.cs:246,317,392,400` and `PartyHealCampaignBehavior.cs:220-221` | wounded at a flat 20 | `WoundedHitPointLimit = max(1, round(0.2×max))`. This also fixes the prisoner heal cap and the point where autoresolve heroes go down **[C]** |
| 3 | `DefaultPerks.cs` flat +2/+5/+10, model lines 29-39 | perks sized for 100 | heroes: ×0.5 inside the model; troops: party bonus × base/100 in `OnAgentBuild` |
| 4 | `CharacterCreationContent.cs:141` | `MainHero.HitPoints = 100` | after character creation, set `HitPoints = MaxHitPoints` (campaign behaviour) |
| 5 | `Hero.cs:381-391` clamps only on write; `_health` is saved | old saves show HP above max | on session launch and daily, set `h.HitPoints = Min(h.HitPoints, h.MaxHitPoints)` for all living heroes. Also needed after attribute or perk changes |
| 6 | `PayForCrimeAction.cs:21` | death chance `(1 - HP×0.01)×0.25` | Harmony: use `HP/MaxHP`. Otherwise a full-HP 42-HP player has about 14.5% death chance |
| 7 | `TownHorseRaceMissionController.cs:182-184` (verifier correction: this is the **rider**, not the horse) | rider `Health = Monster.HitPoints` (100) | Harmony postfix, `Health = Min(Health, HealthLimit)`. Low priority, since this is a non-combat race |
| 8 | `DefaultPartyHealingModel.cs:189-228` | 11/+8/20/−19 HP per day | v1: accept. A 45-HP hero heals in about 4 days, a 120-HP hero in about 11. Optional: Harmony on `PartyHealCampaignBehavior.HealMemberHeroes` to scale by MaxHP/100. Starvation −19 is harsh on low-HP heroes |
| 9 | `DefaultCombatSimulationModel.cs:21`, `MapEventSide.cs:851` | 20-40 damage per hit | v1: keep. A peasant is downed 48-95% per equal hit instead of 20-40%, and tier power already favours elites, so it is counted twice. Optional `CombatSimulationModel` decorator, e.g. damage × sqrt(struckMaxHP/100) for regulars (signature **unverified**) |
| 10 | `DefaultCombatXpModel.cs:28,40` | XP proportional to victim max HP | Peasant kills give about 45% of the current XP, so troop upgrades and player levelling slow down. Decision: keep (Warband-like), or decorate `CombatXpModel` to normalise (signature **unverified**) |
| 11 | `MB/Mission.cs:3269,3285-3291` | drowning 10 per tick, burning −2 per tick | accept |
| 12 | StoryMode heals to 50 (`FindHideoutTutorialQuest.cs:491,538,542` etc.), `CampaignIncidentEffects.cs:252-254` | absolute heal or damage | accept (minor) |
| 13 | `ArenaDuelMissionController.cs:124-126` (225 in the spy quest), `FamilyFeudIssueBehavior.cs:1502-1508` (350), `NotableWantsDaughterFoundIssueBehavior.cs:1048,1078` | scripted absolute HP | accept, since they are quest-scripted |
| 14 | `PerkActivationHandlerCampaignBehavior.cs:19-20` | perk unlock heals +PrimaryBonus | harmless: the setter clamps to the new max |
| 15 | `Core/BasicCharacterObject.cs:236-239`, `monsters.xml:19` | custom battle = 100 | `OnAgentBuild` sets the troop formula when not in a campaign |
| 16 | UI percentages (`MapInfoVM.cs:205`, `PartyCharacterVM.cs:574` etc.) | ratio-based | no change |

### 5.3 Project prerequisites

Ironflesh is its own module (this repo), not part of Brd.ModTools.

- Reference `TaleWorlds.CampaignSystem.dll`, `TaleWorlds.Core.dll`, `TaleWorlds.MountAndBlade.dll`, `TaleWorlds.Library.dll`, `TaleWorlds.Localization.dll`, and `SandBox.dll` if needed, from `Game/bin/Win64_Shipping_Client` (and `Game/Modules/SandBox/bin/...`), with `Private=false`. Brd.ModTools lacks the CampaignSystem reference (`<RE>/src/Brd.ModTools/Brd.ModTools.csproj:20-53`), so its csproj is not a complete template.
- `SubModule.xml` depends on Native, SandBoxCore, Sandbox at v1.5.7, and loads after DellarteDellaGuerra when present.
- In Bannerlord-RE, fix `HeavyAttackDamageModel` to chain through `BaseModel` before testing alongside DADG (section 2), or disable Brd.ModTools during tests.

### 5.4 C# sketch (1.5.7 APIs as read; names marked // verify were not compile-checked)

```csharp
using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

internal static class AsymHp
{
    public const float HeroPerkScale = 0.5f, HeroCap = 130f, TroopMin = 35f, TroopMax = 90f;
    public static bool PresenceEnabled = false;            // Social term, off by default

    // BasicCharacterObject API only, so custom battle can use it as well.
    public const float MeleeShare = 0.8f, LeadershipShare = 0.2f;

    public static int BestMelee(BasicCharacterObject c)
        => Math.Max(c.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded),
                    c.GetSkillValue(DefaultSkills.Polearm)));

    // BasicCharacterObject API only, so custom battle can use it as well.
    public static float TroopCore(BasicCharacterObject c)
        => MathF.Clamp(36f + 0.6f * c.Level + BestMelee(c) / 8f, TroopMin, TroopMax);

    public static float HeroCore(Hero h)
    {
        float skill = MeleeShare * BestMelee(h.CharacterObject)
                    + LeadershipShare * h.CharacterObject.GetSkillValue(DefaultSkills.Leadership);
        float v = 35f
            + 3f * h.GetAttributeValue(DefaultCharacterAttributes.Vigor)      // verify static names
            + h.GetAttributeValue(DefaultCharacterAttributes.Endurance)
            + skill / 15f;
        if (PresenceEnabled) v += h.GetAttributeValue(DefaultCharacterAttributes.Social);
        return Math.Max(v, TroopCore(h.CharacterObject));
    }

    // Athletics stays out of HP: remove the MightyBlow epic term, which is
    // SecondaryBonus (1.0) per Athletics point above 250
    // (CS/../Helpers/PerkHelper.cs:108-120, CS/CharacterDevelopment/DefaultPerks.cs:2113).
    public static float MightyBlowShare(CharacterObject c)
    {
        int ath = c.GetSkillValue(DefaultSkills.Athletics);
        int req = Campaign.Current.Models.CharacterDevelopmentModel.MaxSkillRequiredForEpicPerkBonus;
        if (!c.GetPerkValue(DefaultPerks.Athletics.MightyBlow) || ath <= req) return 0f;
        return DefaultPerks.Athletics.MightyBlow.SecondaryBonus * (ath - req);   // verify property name
    }
}

public sealed class AsymHpCharacterStatsModel : CharacterStatsModel
{
    static readonly TextObject CoreText = new TextObject("{=!}Constitution");
    static readonly TextObject PerkText = new TextObject("{=!}Perks (scaled)");

    public override int MaxCharacterTier => BaseModel.MaxCharacterTier;
    public override int GetTier(CharacterObject c) => BaseModel.GetTier(c);

    public override int WoundedHitPointLimit(Hero hero)
        => Math.Max(1, MathF.Round(0.2f * hero.MaxHitPoints));   // no recursion: MaxHitpoints never calls this

    public override ExplainedNumber MaxHitpoints(CharacterObject c, bool includeDescriptions = false)
    {
        ExplainedNumber vanilla = BaseModel.MaxHitpoints(c, false);   // keeps perks from any earlier model
        float perks = vanilla.ResultNumber - vanilla.BaseNumber;       // 0 for regular troops
        bool hero = c.IsHero && c.HeroObject != null;
        if (hero) perks -= AsymHp.MightyBlowShare(c);
        var r = new ExplainedNumber(hero ? AsymHp.HeroCore(c.HeroObject) : AsymHp.TroopCore(c),
                                    includeDescriptions, CoreText);
        if (perks != 0f) r.Add(perks * (hero ? AsymHp.HeroPerkScale : 1f), PerkText);
        if (hero) r.LimitMax(AsymHp.HeroCap);
        r.LimitMin(1f);
        return r;
    }
}

public sealed class AsymHpMissionLogic : MissionLogic
{
    public override void OnAgentBuild(Agent agent, Banner banner)
    {
        if (!agent.IsHuman || agent.Character == null) return;
        if (Campaign.Current == null)              // custom battle: BasicCharacterObject path
        {
            float hp = MathF.Round(AsymHp.TroopCore(agent.Character));
            agent.BaseHealthLimit = hp; agent.HealthLimit = hp; agent.Health = hp;
            return;
        }
        if (agent.IsHero) return;                  // already consistent via CharacterStatsModel
        float baseHp = agent.BaseHealthLimit;      // = CharacterObject.MaxHitPoints()
        float bonus = agent.HealthLimit - baseHp;  // Sandbox flat party perks
        if (bonus > 0f)
        {
            agent.HealthLimit = baseHp + bonus * baseHp / 100f;
            agent.Health = agent.HealthLimit;
        }
    }
}

public sealed class AsymHpSubModule : MBSubModuleBase
{
    protected override void OnGameStart(Game game, IGameStarter starter)
    {
        if (game.GameType is Campaign && starter is CampaignGameStarter cs)
        {
            cs.AddModel<CharacterStatsModel>(new AsymHpCharacterStatsModel()); // wraps the last model
            cs.AddBehavior(new AsymHpCampaignBehavior());
        }
    }
    public override void OnMissionBehaviorInitialize(Mission mission)
        => mission.AddMissionBehavior(new AsymHpMissionLogic());
}

// AsymHpCampaignBehavior (sketch): on OnSessionLaunched and DailyTick, clamp every living hero:
//   h.HitPoints = Math.Min(h.HitPoints, h.MaxHitPoints);
// after OnCharacterCreationIsOver: Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;  // verify event names
```

### 5.5 Test checklist

- Encyclopedia or party tooltip shows the "Constitution" line.
- A looter agent shows HealthLimit 45 (debug info is at `SandboxAgentStatCalculateModel.cs:526`).
- A hero wounded in battle writes back correctly and its wounded flag follows 20%.
- An old save loads with HP clamped.
- Custom battle troops show formula HP.
- With DADG on: plate absorption still applies (check the DADG combat log, `Integration.cs:7046-7071`) once `HeavyAttackDamageModel` is fixed.

---

## 6. Risks and open questions

1. **Lethality.** With DADG guns (about 120-150 damage) and vanilla blows of 60-100, any 45-HP troop dies in one hit. High-HP heroes still die to guns. Plate absorption plus doubled knight HP makes elites very strong against levies. This is intended in the Warband spirit, but battle length and casualty rates will change a lot. Needs playtesting.
2. **Autoresolve** counts fragility twice (tier power plus lower HP). Decide whether to add the optional `CombatSimulationModel` decorator.
3. **XP and levelling pace** drop with low-HP victims (`DefaultCombatXpModel.cs:28,40`). Keep it, or normalise.
4. **Healing pace** is absolute. Low-HP heroes recover much faster, and starvation is brutal for them.
5. **Charisma.** Warband never tied HP to CHA. The Social "Presence" term is a deliberate deviation and off by default. Your call.
6. **Troops without explicit skills** (skill_template, e.g. villager_vlandia, the vlandian_militia_* troops) were not resolved. Their HP in the table is an estimate.
7. **Engine-side reactions.** Whether native C++ (hit reactions, AI retreat) reads Health or `DamagedPercentage` is **(unverified)**. Knockdown and dismount become easier for low-HP agents through the `HealthLimit` ratio (`MissionCombatMechanicsHelper.cs:26-80`).
8. **Performance.** `MaxHitPoints()` runs the model on every call, including the Hero setter and the UI. The formula does 3-5 skill or attribute lookups, which is probably fine **(unverified)**.
9. **Model order with other mods.** Only DADG was checked. NavalDLC is a declared DADG dependency but is not installed, and whether DADG loads at all is **(unverified)**. Registering in `OnGameStart` puts us last, after DADG.
10. **Hero creation timing.** `Hero.cs:2021` sets HP once from the model before attributes and skills may be assigned. The daily clamp does not refill. NPC heroes may start below full until healed. Optionally top up all heroes once on a new campaign.
11. **Warband constants** (35, Ironflesh ≤ STR/3, random per-level points) come from web guides only **(unverified)**.