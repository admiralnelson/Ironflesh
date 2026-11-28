# Ironflesh design: asymmetric (Warband-style) HP for Bannerlord 1.5.7 with Dell'Arte Della Guerra

Status: design study. Nothing has been built or tested in game. All claims come from the decompiled code and game files. Unverified points are marked **(unverified)**. Claims that a design decision depends on are marked **[C]**.

Decisions taken (2026-11-28):

- Athletics plays no part in the HP formula.
- Troops use their best melee skill (OneHanded, TwoHanded or Polearm). Dell'Arte troops carry only the eight combat skills, so a non-combat skill would be 0 for almost all of them.
- Heroes use a composite skill term: 80% best melee skill plus 20% Leadership.
- **No hero HP cap.** `HeroCap = 130` is removed. Hero HP = `HeroCore + 0.5 × perks (without MightyBlow) + VeteranXp + VeteranBattles`, with `HeroCore = max(35 + 3×Vigor + Endurance + Skill/15 + Body [+ Presence, optional], TroopHP)` (4.2).
- **Veteran growth (4.3).** `VeteranXp = 1.48 × log2(1 + TotalXp/20000)` (at most +24.73) and `VeteranBattles = 2.15 × log2(1 + battles/12.5)` (no ceiling). All constants live in `AsymHp`.
- **Battle counter.** `Dictionary<string,int>` keyed by `Hero.StringId`; the entry is removed on `HeroKilledEvent`. Kills are not counted in v1. NPCs are seeded by age, the main hero starts at 0 after character creation, and a main hero on an existing save is seeded from the game statistics.
- **Honourable battles (4.3.2).** Per side, `D = min(10, (E0+10)/(F0+10))` from initial strengths. A side counts when the event is not an errand (only the **raid attacker** is excluded; village defenders count under the normal rule), has a winner, saw real fighting, `E0 ≥ 3.0` and `D ≥ 0.5`. A siege assault side also counts when the siege was long or gruesome. Walls are not folded into D in v1, only logged. The underdog weight (×1.5 above D 1.5) is prepared but off.
- **Display.** A chat line "Battle difficulty: N (label)" when the player's battle starts or the player joins late, a post-battle "counted / not counted" line, and a tuning log for every event.
- **Body shape (4.4).** `Body = 12×(height01−0.5) + 10×(build01−0.5)`, heroes only, read from a per-hero snapshot. Weight is off, and there is no gender normalisation by default. Body edits after creation are locked by a Harmony prefix on `CharacterObject.UpdatePlayerCharacterBodyProperties` (layer C), which keeps face and hair edits. The Body tab is not hidden. Harmony becomes a required dependency.

The decompiled sources live in the sibling repo `Bannerlord-RE` (`<RE>` = `D:\Reverse Engineer\Bannerlord-RE`). Path abbreviations used in citations:

| Prefix | Path |
|---|---|
| `CS/` | `<RE>/out/decompiled/TaleWorlds.CampaignSystem/TaleWorlds/CampaignSystem/` |
| `CSVM/` | `<RE>/out/decompiled/TaleWorlds.CampaignSystem.ViewModelCollection/TaleWorlds/CampaignSystem/ViewModelCollection/` |
| `MB/` | `<RE>/out/decompiled/TaleWorlds.MountAndBlade/TaleWorlds/MountAndBlade/` |
| `SB/` | `<RE>/out/decompiled/SandBox/Sandbox/` |
| `SBV/` | `<RE>/out/decompiled/SandBox.View/SandBox/View/` |
| `SM/` | `<RE>/out/decompiled/StoryMode/Storymode/` |
| `Core/` | `<RE>/out/decompiled/TaleWorlds.Core/TaleWorlds/Core/` |
| `Lib/` | `<RE>/out/decompiled/TaleWorlds.Library/TaleWorlds/Library/` |
| `SS/` | `<RE>/out/decompiled/TaleWorlds.SaveSystem/TaleWorlds/SaveSystem/` |
| `DADG/` | `<RE>/out/decompiled-mods/DellarteDellaGuerra/` |
| `Game/` | `D:\steam\steamapps\common\Mount & Blade II Bannerlord\` |
| `WB/` | `D:\steam\steamapps\common\MountBlade Warband\` |

A file cited without a prefix either follows a prefixed citation of the same folder or has a unique name under `<RE>/out/decompiled` (for example `FaceGenVM.cs`, `BarberCampaignBehavior.cs`, `DynamicBodyCampaignBehavior.cs`).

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
- Heroes lose `Hero.HitPoints` directly through `AddHeroDamage` (call at `:838`, body at `:427-430`) and roll for survival once `IsWounded` (`:836-850`). The roll is gated by `HeroObject.CanDie(DiedInBattle)` (`:841`). A hero who fails it is only death-marked while his party is still in the event (`CS/Actions/KillCharacterAction.cs:46-49`).
- Asymmetric troop max HP therefore affects autoresolve automatically, through `MaxHitPoints()`.

### 1.8 XP

- Combat XP per hit is `min(damage, victimMaxHP) + (fatal ? victimMaxHP : 0)`, times power terms (`CS/GameComponents/DefaultCombatXpModel.cs:28,40`).
- Skill XP uses the ratio `min(dmg, HealthLimit)/HealthLimit` (`SB/Missions/MissionLogics/BattleAgentLogic.cs:108-114`), so it adapts on its own.
- **The mission `fatal` flag over-reports.** `BattleAgentLogic.OnAgentHit` tests `Health - blow.InflictedDamage < 1` (`BattleAgentLogic.cs:58`) after `Agent.HandleBlow` has already subtracted the damage (`MB/Agent.cs:4908`, before `:4917`). The flag feeds `CombatXpModel.GetXpFromHit(..., isFatal, ...)` (`CS/MapEvents/MapEventParty.cs:342`) and the BaptisedInBlood perk (`BattleCampaignBehavior.cs:41-53`). Mission combat XP, and so TotalXp and VeteranXp (4.3), is therefore inflated against autoresolve (confirmed in code, **unverified in game**).
- **[C] TotalXp saturates near level 62.** `GainRawXp` clamps it to `GetMaxSkillPoint()` = `int.MaxValue` (`CS/CharacterDevelopment/HeroDeveloper.cs:210-218`, `CS/GameComponents/DefaultCharacterDevelopmentModel.cs:117-120`). The level table has 63 entries (`HeroDeveloper.cs:23`), `SkillsRequiredForLevel(>62)` returns the max (`:109-114`) and `CheckLevel` stops there (`:239-240`). VeteranXp therefore never exceeds +24.73.

---

## 2. What Dell'Arte Della Guerra changes

- **[C] DADG does not touch max HP.** It registers no `CharacterStatsModel`, `AgentStatCalculateModel`, `PartyHealingModel`, `CombatSimulationModel` or `AgentDecideKilledOrUnconsciousModel`, and no Harmony patch targets HP. Its `AddModel` calls are at `DADG/DellarteDellaGuerra.Integration.cs:295-311,2013,7192-7194`, `Bannerlord.PrivateWars.cs:367-371` and `Bannerlord.Cannons.cs:4042`.
- **[C] It changes damage** through three chained models installed in `InitializeGameStarter`, for every game type including custom battle. They are installed only when `EnableCombatOverhaul=true`, which is the shipped value (`Integration.cs:287-290,7185-7195`; `Game/Modules/DellarteDellaGuerra/config/dadg.config.xml:10`):
  1. `DadgAgentApplyDamageModel.ApplyGeneralDamageModifiers` calls `BaseModel` first, then multiplies by `1 - absorption[material, blow, weaponClass]` for human victims (`Integration.cs:7209-7248`). Examples: plate versus a one-handed sword cut 0.88, versus a two-handed sword 0.94; mail versus pierce 0; cloth 0 (`ModuleData/CustomXml/dadg_combat_items.xml:4-67`). **Firearms always get 0 absorption** (`blow == BlowType.Firearm`, `DADG/DellarteDellaGuerra.Domain.cs:5724-5729`; WeaponClass 15, 24, 25 with their ammo, per `docs/DAMAGE.md` §2.1), although vanilla armour still applies inside `BaseModel`. **Cannonballs are not firearms:** they are `weapon_class="Boulder"` (`Cannons/cannon_items.xml:8,20`), deal blunt damage, and **are** absorbed by DADG armour (blunt column: plate 0.16, mail 0.11). This corrects an earlier version of this section.
  2. `DadgStrikeMagnitudeModel` multiplies half-sword swings by 0.7 and applies a non-tip thrust penalty (lance 0.45, pike 0.3). Missiles pass through (`Integration.cs:7519-7557`).
  3. `DadgItemValueModel`, which only affects item value.
- Gun numbers (`ModuleData/Firearm/firearm_items.xml:13,35,54,70`): arquebus thrust 105, handgonne 90, lgarquebus 120, plus a 30-damage ball. Cannonballs are 200/300 (`Cannons/cannon_items.xml:8,20`). Whether missile damage equals launcher plus ammo is **(unverified)**.
- The only HP-relative DADG code is copied from vanilla, in the joust controller:
  - the player's `Health = HeroObject.HitPoints` (`DADG/DellarteDellaGuerra.cs:1319-1322`);
  - XP ratio `dmg/HealthLimit` (`:1511-1519`).

  Both behave correctly with asymmetric HP.
- **Is DADG tuned against ~100 HP?** No code encodes 100 in the damage pipeline (the verifier refuted the opposite claim). The tuning tool (`dadg_combat_items.xml:2`, `tools/combat/apply_combat_data.py`) is undocumented. The fair reading:
  - Guns and cannons kill a 42-HP or 100-HP agent alike, so HP barely matters against them. Cannonballs (200/300) lose only 11-16% to DADG mail or plate absorption, which does not change that.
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
TroopHP  = clamp(36 + 0.6 × Level + Melee / 8, 35, 90)     // AsymHp.TroopCore in code (5.4)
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
| dadg_swiss_mercenary | 6 | 55 | **46** | 100 |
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
HeroCore = 35 + 3×Vigor + Endurance + Skill/15 + Body  [+ Social, optional "Presence"]    // Body: 4.4
HeroCore = max(HeroCore, TroopHP(level, skills))     // lords never weaker than troops of their level
HeroHP   = HeroCore + 0.5 × (vanilla perk total, without MightyBlow) + VeteranXp + VeteranBattles   // 4.3, no cap
```

- **No cap.** The earlier `HeroCap = 130` is removed (decision 2026-11-28). The veteran terms are log-shaped instead: VeteranXp stops at +24.73 because TotalXp saturates (1.8), and VeteranBattles grows without a ceiling but slowly. Examples are in 4.3.1.
- `Body` is ±11 at the extremes and 0 for an average body (4.4).

The "vanilla perk total" is `BaseModel.MaxHitpoints(c).ResultNumber - 100` (`AsymHp.VanillaBaseHp`). It cannot be `ResultNumber - BaseNumber`: `ExplainedNumber.Add` raises `BaseNumber` itself (`CS/ExplainedNumber.cs:202`), so that difference is always 0 for the flat vanilla perks (code review 2026-11-28). The total is clamped at 0 after the MightyBlow share is removed. Athletics is kept out of HP, so the Athletics MightyBlow epic term (+1 per Athletics point above 250) is subtracted from that total. The other HP perks stay, WellBuilt (an Athletics perk, flat +5) included, because they are perk choices rather than skill scaling. Removing WellBuilt as well is an open choice. All attribute and skill values in the table below are illustrative **(unverified)** as actual game values.

Base HP before the veteran terms, with an average body (`Body = 0`). Veteran totals for the same heroes are in 4.3.1.

| Hero | Vigor | End | Melee | Lead | Perks (no MightyBlow) | Core | **Base HP** |
|---|---|---|---|---|---|---|---|
| New player (typical creation spread) | 3 | 3 | 40 | 10 | 0 | 49 | **49** |
| Mid player, about L20 | 6 | 5 | 150 | 80 | +15 | 67 | **75** |
| Typical DADG lord, L24 | 5 | 4 | 180 | 100 | 0 | 65, troop floor 73 | **73** |
| Maxed pure fighter, all 7 personal HP perks (the troop floor is capped at `TroopMax` 90, so core 91 holds at every level) | 10 | 10 | 300 | 0 | +32 | 91 | **107** |
| Maxed player, all perks | 10 | 10 | 300 | 300 | +32 | 95 | **111** |
| Maxed, all perks, Presence on (Social 10) | 10 | 10 | 300 | 300 | +32 | 105 | **121** |

- **DADG lords start at about L24, not 25.** 500 of 502 DADG lord entries use `SkillSet.spc_knight_skills` (the other two are `main_hero` and `main_hero_mother`) (`sandbox_skill_sets.xml:1909`). The only non-empty inline `<skills>` is on `main_hero`, where every skill is 0 (`dadg_lords.xml:9`). DADG strips the vanilla `Hero`/`NPCCharacter` entries (`dadg_pre_heroes.xslt:8`, `dadg_pre_npccharacters.xslt:9`); whether the XSLT applies to merged vanilla XML is **(unverified in game)**. The troop floor at L24 is 36 + 14.4 + 22.5 ≈ 73.

The wounded limit becomes **20% of max**: 8 HP for a 42-HP hero, 22 for a 111-HP hero, 27 for a 133-HP veteran.

### 4.3 Veteran growth (TotalXp and honourable battles)

Status: VeteranXp built in step 2; VeteranBattles built in step 5 (2026-11-28, see "As built" below). Compiled and
unit-tested offline; **nothing of step 5 has run in game**.

**As built (PLAN step 5).**
- `src/Ironflesh/IronfleshVeteranBehavior.cs`: id `Ironflesh_VeteranBehavior`, keys `Ironflesh_Battles_v1` and
  `Ironflesh_BattleFrac_v1`, sentinel `"__seeded"` in the battles dictionary. It sets `AsymHp.BattleCountProvider`
  in `RegisterEvents`; `AsymHp.ResetState` clears the provider and `IronfleshVeteranBehavior.Instance`. Registered
  in `IronfleshSubModule.OnGameStart` after `AsymHpCampaignBehavior`. Every handler is wrapped in try/catch.
- The rule is the pure `BattleRule.Evaluate(BattleFacts)` in `AsymHp.Math.cs`, returning a `BattleOutcome`
  (verdict, D, hard siege, weight); the constants, `DifficultyLabel`, `CreditWeight` and the seed helpers
  (`AgeSeed`, `SeedOccupation`, `StatisticsSeed`, `PlayerLooksVeteran`, `MainHeroSeed`) are there too. Rule order:
  raid attacker, errand, no winner, no fighting, too small, then D ≥ `DMin` or a hard siege assault. With
  `initialOnly` (the start-of-battle line) rules 2-3 are skipped and a siege below `DMin` stays open.
- `AsymHpMissionLogic.OnAgentBuild` calls `IronfleshVeteranBehavior.MarkMainHeroFought(MapEvent.PlayerMapEvent)`
  when the agent's `Character` is `CharacterObject.PlayerCharacter` (`MapEvent.cs:102`, `CS/CharacterObject.cs:205`).
- Deviations from the 4.3.7 sketch: battles already running at load (`Campaign.Current.MapEventManager.MapEvents`,
  `CS/MapEvents/MapEventManager.cs:16`) are marked in `OnGameLoaded`, so a late joiner never builds a partial F0/E0
  for them; they use the `StrengthRatio` fallback. `SeedAll` also seeds alive heroes in `Hero.DeadOrDisabledHeroes`.
  `OnSessionLaunchedEvent` re-runs `MarkRunningEvents` and `SeedAll` as a safety net (both normal paths run before
  `OnSessionStart`, `Campaign.cs:1541-1542,1560-1561`) and then repeats the wounded-cache sweep. Every seed and
  reset resyncs the hero's rosters (`AsymHpCampaignBehavior.ResyncHero`), because a higher battle count moves the
  20% wounded limit; the credit of one `MapEvent` collects the rosters of all credited heroes and recounts each once
  (`ResyncParties`). The late-join line is printed only when its text changes, because an army joins party by party
  (`PartyBase.cs:272-273`).
- Join records: per `MapEvent`, one `PartyJoin` per party (side, `GetCustomStrength(side, SimulationContext)`, the
  heroes wounded at that moment), written in `OnPartyAdded`. F0/E0 are the per-side sums. A party that joins again
  overwrites its record instead of being counted twice; a party that leaves is not subtracted, because the game
  raises no event for it (`MapEvent.RemoveInvolvedPartyInternal`, `MapEvent.cs:581-606`; vanilla `StrengthOfSide`
  has the same property, `:1602`). The wounded sets drive the hero filter (4.3.2). At load, running events keep
  their join records for the filter but use the `StrengthRatio` fallback for D.
- Display: `Battle difficulty: 1.3 (Slight disadvantage)` (+ `(not counted: <reason>)`), then
  `Veteran battle counted: X → Y` or `Battle not counted: <reason> (difficulty 0.2, Greatly favored)`; strings are
  `TextObject`s with `{=!}`. The last 32 displayed lines and tuning-log lines are kept in
  `RecentMessages` / `RecentLog` for in-game tests. Whether the game font has the `→` glyph is **(unverified)**.
- Test surface (read-only, runtime only, never saved; `RecentBuffer<T>` of 32): `MessagesSince(mark)`,
  `BattlesSince(mark)` with one `BattleRecord` per ended `MapEvent` (facts and outcome per side, `MainFought`,
  `MainCredited`, each credited hero's count before and after), `TryGetInitial(mapEvent)` for the captured F0,
  and read-only `Battles` / `Fractions`. The `veteran_*` in-game tests use it (TESTING §5.2).
- Tuning log: one `Debug.Print` line per finished `MapEvent`:
  `[Ironflesh] Veteran battle: type=… settlement=… player=… winner=… initial=captured|fallback [siegeDays siegeKills]
  | Defender F0 E0 D SR cas -> verdict [heroes w] | Attacker …`, plus one seeding line.

Heroes get two extra terms on top of `HeroCore` and the scaled perks (4.2). Regular troops do not get them.

- **VeteranXp** grows with the hero's `HeroDeveloper.TotalXp`, which means with level.
- **VeteranBattles** grows with an Ironflesh counter of honourable battles the hero actually fought in.

#### 4.3.1 Formula and constants

```
VeteranXp      = k1 × log2(1 + TotalXp / X0)          X0 = 20000, k1 = 1.48
VeteranBattles = k2 × log2(1 + Battles / B0)          B0 = 12.5,  k2 = 2.15
```

- **[C] VeteranXp can never exceed +24.73,** because TotalXp saturates near level 62 (1.8). It is about +24.6 at level 62.
- **The level table formula was checked** (`CS/GameComponents/DefaultCharacterDevelopmentModel.cs:81-92`): `T[0]=0`, `T[1]=1`, `d=1000`; for i = 2..62, `T[i] = T[i-1] + d`, then `d += 1000 + d/5`.
- **The constants are fitted, not exact.**
  - The exact fit for +10 at L25 and +12 at L30 is X0 = 20397.7, k1 = 1.4731. The rounded pair is used. The alternative X0 = 25000, k1 = 1.54 gives 10.0 / 12.1 at L25 / L30 and +25.1 at L62.
  - B0 = 12.5, k2 = 2.15 gives +5 at 50 battles and +10 at 300 (exact k2 = 2.15338). The alternative B0 = 8, k2 = 1.75 was also checked.
- **VeteranBattles has no hard ceiling:** about +13.6 at 1000 battles and +17.0 at 3000.

| Level | T[L] | VeteranXp |
|---|---|---|
| 1 | 1 | 0.0 |
| 5 | 12,209 | 1.0 |
| 10 | 79,784 | 3.4 |
| 14 | 225,940 | 5.4 |
| 24 (DADG lord start) | 1,842,002 | 9.7 |
| 25 | 2,234,392 | 10.1 |
| 30 | 5,758,047 | 12.1 |
| 40 | 36,510,511 | 16.0 |
| 50 | 227,181,147 | 19.9 |
| 62 | 2,027,685,990 | 24.6 |
| int.MaxValue | 2,147,483,647 | 24.73 |

**Hero examples.** Base HP from the 4.2 table (illustrative **(unverified)** attribute and skill values), average body. The lords' battle counts come from the age seed (4.3.5). The new player's TotalXp right after character creation was not traced (`ResetTotalXpForPlayerCharacter`) **(unverified)** and is taken as about 0.

| Hero | Base HP (4.2) | TotalXp | Battles | VeteranXp | VeteranBattles | **HP** |
|---|---|---|---|---|---|---|
| New player, L1 | 49 | ~0 | 0 | 0.0 | 0.0 | **49** |
| DADG lord L24 at campaign start, age 38 | 73 | 1,842,002 | 60 (seed) | 9.7 | 5.45 | **≈88** |
| Lord L25, age 38 | 73.5 (troop floor at L25) | 2,234,392 | 60 (seed) | 10.1 | 5.45 | **≈89** |
| Maxed player L30, 300 battles | 111 | 5,758,047 | 300 | 12.1 | 10.0 | **≈133** |
| Veteran L40, 1000 battles (maxed attributes and perks) | 111 | 36,510,511 | 1000 | 16.0 | 13.6 | **≈141** |
| Theoretical: L62, 3000 battles, Presence on | 121 | int.MaxValue | 3000 | 24.7 | 17.0 | **≈163** (≈174 with a maximal body) |

#### 4.3.2 Which battles count: significant and honourable

Goal: `VeteranBattles` grows only from fights that mattered. A lone low-level player against looters of his own class counts. A 500-man army running over 10 looters does not count for the army. Raiding a village is not a battle, but defending one is.

**[C] Hook: `CampaignEvents.MapEventEnded`** (`IMbEvent<MapEvent>`, `CS/CampaignEvents.cs:781`).

- It is raised only in `MapEvent.FinalizeEventAux` (`CS/MapEvents/MapEvent.cs:1476`), whose only callers are `FinishBattle` (`:850-854`) and `FinalizeEvent` (`:1449-1452`). It fires once per `MapEvent`: guarded by `!IsFinalized` (`:1471`), with `State = WaitingRemoval` at `:1475`.
- It covers AI events (`MapEvent.Update` → `FinishBattle`, `:795-799`) and all player components (`PlayerEncounter.Finish` → `FinalizeBattle` → `OnPlayerEncounterFinalizeBattle` → `FinalizeEvent`, `CS/Encounters/PlayerEncounter.cs:894,1350-1358`). Siege assault can also finalize from `OnPlayerEncounterContinueBattle`.
- **State when it fires.** Results are committed (AI: `OnBattleWon` → `CalculateAndCommitMapEventResults`, `MapEvent.cs:254-262,803-809,1047-1070`; player: `PlayerEncounter.cs:1173`). Party lists are intact: `HandleMapEventEnd` runs at `:1479-1482` and `Clear()` at `:1485-1488`. Heroes killed in battle are only death-marked and still alive; they die later in `MapEventSide.HandleMapEventEndForPartyInternal` (`CS/MapEvents/MapEventSide.cs:406-413`).
- **[C] The siege is still attached.** `OnMapEventEnded` (`MapEvent.cs:1476`) runs before `Component.OnBeforeMapEventFinalize()` (`:1477`), where the assault component ends the siege (`CS/MapEvents/SiegeAssaultEventComponent.cs:203-222`).

##### Warband reference: "Battle Advantage"

- `qstr_Battle_Advantage_=_{reg0}` (`WB/Modules/Native/quick_strings.txt:150`) is used only by script 220, `calculate_battle_advantage` (`WB/Modules/Native/scripts.txt:443-444`).
- **[C] Formula, decoded from bytecode (confirmed), integer arithmetic:**
  ```
  F   = fit(p_collective_friends) + 1        # healthy heads only; troop quality is ignored
  E   = fit(p_collective_enemy)  + 1
  Tp  = max(tactics(p_main_party), tactics(p_collective_friends));  Te = tactics(p_collective_enemy)
  raw = (F >= E) ? 100*F/E - 100 : 100 - 100*E/F
  adv = (2*raw + 30*Tp - 30*Te) / 100        # truncates toward zero
  ```
  1:1 gives 0, 1.5:1 +1, 2:1 +2, 3:1 +4, 5:1 +8, 1:2 −2; no upper bound. A 1-point tactics difference alone changes nothing; the skill text (`skills.txt:17`) does not match the code.
- It is shown when the player clicks attack (six menus; three siege menus scale it by ×2/3, three bandit menus force 0; `menus.txt` token positions are approximate). Six labels (`WB/languages/en/ui.csv:123-128`): outnumbered, major_disadvantage, slight_disadvantage, balanced, fair_advantage, greatly_favored; format "Tactical advantage: %d (%s)" (`:129`). The engine's label thresholds are in the binary **(unverified)**.
- In Warband it sizes the battle split and reinforcement waves (`mission_templates.txt`), not rewards. Native++ and Lav's header confirm that role; the fan wikis were not rechecked **(unverified)**.
- **Takeaway:** Ironflesh borrows the idea and the six labels, not the numbers. Bannerlord already has a per-side ratio that weighs troop quality.

##### The metric: battle difficulty D

```
D_S = min(DCap, (E0 + s) / (F0 + s))      s = StrengthSmoothing = 10, DCap = 10
E0  = initial strength of the enemy side,  F0 = initial strength of side S
```

D is enemy over own; D > 1 means S was the underdog.

- **[C] Why this shape.** It is the vanilla ratio. `MapEventSide.CalculateRenownAndInfluenceValuesOnPartyInvolved` (`MapEventSide.cs:341-367`) computes `StrengthRatio = (opp*sqrt(x) + 10) / (own*num + 10)`, clamps only above 10 (`:362`) and saves it (`[SaveableField(9)]`, `:45-46`). Outside sieges our D equals an unpolluted vanilla `StrengthRatio`, which makes logs easy to cross-check.
- **Strength source (confirmed).** `PartyBase.GetCustomStrength(BattleSideEnum, PowerCalculationContext)` (`CS/Party/PartyBase.cs:779-782`) calls `DefaultMilitaryPowerModel.GetPowerOfParty` (`:94-114`): the sum over stacks of `(Number − WoundedNumber) × troopPower`, ×0.7 at low morale. `troopPower = (2+t)(10+t) × 0.02`, with `t = Tier` for troops and `⌊Level/4⌋ + 1` (integer division, `:223`) for heroes, heroes ×1.5 (`:221-229`). So strength is **head count × tier**, not equipment. DADG does not replace `MilitaryPowerModel` (grep of `DADG/`: no hits). Reference values: looter or recruit (tier 1) 0.66, tier 3 1.30, hero L1 0.99, L20 3.84, L30 5.40.
- **The +10 smoothing** compresses small fights toward D ≈ 1 (20 looters ≈ 13.2), so small low-level battles count easily. That is intended; s is a tuning constant.
- **[C] Why not read `StrengthRatio` at the end.** It is recomputed only when a party joins (`AddPartyInternal` → `AddInvolvedPartyInternal`, `MapEvent.cs:547` → `RecalculateRenownAndInfluenceValuesOnPartyInvolved`, `:1600-1607`); leavers are never subtracted (`MapEventSide.cs:288+`). `RecalculateStrengthOfSides()` (`MapEvent.cs:1009-1014`) overwrites `StrengthOfSide` with survivor strength (callers `PlayerEncounter.ContinueBattle` `:1064`, `FieldBattleEventComponent` `:153`, `DefaultTroopSacrificeModel` `:36`). A later joiner then rebuilds `StrengthRatio` from post-casualty sums.
- **Capture.** On `CampaignEvents.OnPartyAddedToMapEventEvent` (`IMbEvent<PartyBase>`, `CS/CampaignEvents.cs:1105`, raised at `MapEvent.cs:562`), add `party.GetCustomStrength(party.Side, mapEvent.SimulationContext)` (the call vanilla makes at `MapEvent.cs:1602`) to `_initial[mapEvent][side]`. `PartyBase.MapEvent` and `PartyBase.Side` exist (`PartyBase.cs:246,278`). It fires for the initial parties before `MapEventStarted` and again for every late joiner.
  - Late joiners add their strength as it is when they join; nothing is subtracted. "Initial" means "the strength each party brought". A 300-man relief army turns D down for everyone on its side.
  - `MapEventStarted` (`IMbEvent<MapEvent, PartyBase, PartyBase>`, `CampaignEvents.cs:783`, raised at `MapEvent.cs:703`) marks the initial set as complete; it is used only for display.
  - `_initial` is runtime only. If an event is missing at the end (loaded mid-battle), fall back to the saved `side.StrengthRatio`, skip the `E0` test and log the fallback.
- **[C] Per side, not per party (decision).** A 5-man party inside a 600-man army gets the army's D: you won because your army was big.

##### The rule

A hero on side S gets +1 `VeteranBattles` only if all of these hold:

1. **It is a battle, not an errand.**
   - **Raid: only the attacker side is excluded** (`IsRaid && side == Attacker`, `MapEvent.cs:182`). Village defenders count under the normal rules, so a 1:1 defence counts. The militia fight inside a raid is the same map event, which is why the attacker exclusion also drops it for the raiders (`CS/MapEvents/RaidEventComponent.cs:283`). Whether a player who rides to a village's defence joins the raid map event as defender, rather than a separate field battle, is **(unverified)**; the rule is correct either way.
   - Forcing volunteers and forcing supplies are excluded for both sides (`IsForcingVolunteers`, `IsForcingSupplies`, `MapEvent.cs:182-190`).
   - Hideouts (`IsHideoutBattle`) count.
2. **It has a winner:** `HasWinner` (`MapEvent.cs:209-216`). This drops `DefenderPullBack` (`:842`), diplomatic endings (`:504,523,766-769,787-794`), lifted sieges and `LeaveBattle` (21 no-battle `FinalizeEvent` callers, 24 call sites, MCP). **Losses count:** an honourable defeat is still a battle.
3. **Real fighting happened:** `AttackerSide.CasualtyStrength + DefenderSide.CasualtyStrength > MinCasualtyStrength` (0) (`MapEventSide.cs:102`; killed and wounded add full troop power at `:568,578`, routed ×0.1 at `:590`). This drops surrenders (`DoSurrender`, `MapEvent.cs:1609-1613`), undefended raids and events that end when the last party leaves (`MapEventSide.cs:288-305`). Whether `CasualtyStrength` is filled on every path, autoresolve included, is **(unverified)**.
4. **It was significant:** `E0 ≥ MinEnemyStrength` (3.0, about 5 looters; **unverified** tuning). The ratio alone does not filter tiny fights: 1 looter against a lone L1 hero gives D ≈ 0.97.
5. **It was honourable:** `D_S ≥ DMin` (0.5). **[C]** This is the game's own line: the battle log calls a win an "Easy victory" when the ratio is < 0.5, own casualties × 3 < enemy casualties and the player won (`CS/LogEntries/PlayerBattleEndedLogEntry.cs:209-218`, test at `:215`). Against a settlement vanilla uses < 0.25 instead (`:216-218`), on a `StrengthRatio` that includes the wall advantage. Only the casualty part of that test is left out, and the settlement variant is not used (walls are not folded into D in v1).

**Sieges: hard sieges count (decision: "if it was long, gruesome, hard, just count it").** For a siege assault (`IsSiegeAssault`, `MapEvent.cs:188`), a side that fails rule 5 still counts when the siege was hard. Rules 1-4 still apply. Reference point: vanilla's own "Easy victory" line against a settlement is the stricter ratio < 0.25 (`PlayerBattleEndedLogEntry.cs:217`), so the game itself treats an assault on walls as harder than its raw strengths suggest.

- **Long:** siege duration ≥ `SiegeLongDays` (proposal 7). Duration = `me.MapEventSettlement.SiegeEvent.SiegeStartTime.ElapsedDaysUntilNow`.
  - **[C]** `SiegeStartTime` is a saved property (`CS/Siege/SiegeEvent.cs:649`, MCP `saveables`), set to `CampaignTime.Now` in the `SiegeEvent` constructor (`:771`). `ElapsedDaysUntilNow` is at `CS/CampaignTime.cs:105`. For an assault, `MapEventSettlement` is the besieged settlement (`SiegeAssaultEventComponent.cs:146-149`), and `Settlement.SiegeEvent` is at `CS/Settlements/Settlement.cs:103`. The siege is still attached when `MapEventEnded` fires (see above). Null-check anyway; vanilla does (`SiegeAssaultEventComponent.cs:205`).
  - The defender's "long" uses the same siege clock.
- **Gruesome:** own `CasualtyStrength` ≥ `SiegeGruesomeFrac` (proposal 0.25) × own F0. This counts the assault only.
  - Cumulative siege counters exist: `BesiegerCamp.NumberOfTroopsKilledOnSide` and `Settlement.NumberOfTroopsKilledOnSide` (`CS/Siege/BesiegerCamp.cs:43,179-182`, `CS/Settlements/Settlement.cs:316,1187-1190`). `OnTroopsKilledOnSide` has no indexed call site (MCP `callers`), so what feeds them (bombardment?) is **(unverified)**. Log them, do not use them in v1.
- **Walls are not folded into D in v1.** Log vanilla `StrengthRatio` per side next to D: for sieges it contains the settlement advantage (attacker `(D*sqrt(adv)+10)/(A+10)`, defender `(A+10)/(D*adv+10)`, `MapEventSide.cs:347-354`), so the log shows the wall effect. Decide after playtest. The hard-siege rule replaces the earlier idea of a lower `DMin` against settlements.
- Sally-outs, `SiegeOutside` and `SiegeAmbush` use the normal rule. One `MapEvent` per assault (`FinishBattleAndKeepSiegeEvent` keeps the `SiegeEvent`) is likely, not fully traced.

**Labels.** Warband's thresholds are unknown, so the cut-offs are ours (unverified, tune in game). Warband-equivalent advantage with `r = 1/D`: `Adv = 2(r−1)` for r ≥ 1, else `−2(1/r−1)`.

| D | Label (Warband string) | ≈ Warband Adv | Counts? |
|---|---|---|---|
| ≥ 2.0 | Outnumbered | ≤ −2 | yes |
| 1.33 – 2.0 | Major disadvantage | −1 | yes |
| 1.1 – 1.33 | Slight disadvantage | about 0 | yes |
| 0.9 – 1.1 | Balanced | 0 | yes |
| 0.5 – 0.9 | Fair advantage | +1 | yes |
| < 0.5 | Greatly favored | ≥ +2 | **no** (unless a hard siege) |

**Worked examples** (Estimated context, s = 10; army composition assumed where marked):

| Matchup | F0 | E0 | D (side named first) | Label | Counts? |
|---|---|---|---|---|---|
| L1 player alone vs 6 looters | 0.99 | 3.96 | 13.96/10.99 ≈ 1.27 | Slight disadvantage | yes |
| L1 player alone vs 20 looters | 0.99 | 13.2 | ≈ 2.1 | Outnumbered | yes |
| Player + 10 recruits vs 6 looters | 7.59 | 3.96 | ≈ 0.79 | Fair advantage | yes |
| Player + 20 tier-3 troops vs 20 looters | ≈ 27 | 13.2 | ≈ 0.63 | Fair advantage | yes |
| L1 player alone vs 1 looter | 0.99 | 0.66 | ≈ 0.97 | Balanced | **no** (too small) |
| 60 tier-3 men vs 10 looters | ≈ 79-82 | 6.6 | ≈ 0.20 | Greatly favored | no |
| 200-troop tier-3 lord vs 20 looters | ≈ 260 | 13.2 | ≈ 0.086 | Greatly favored | no |
| 500-man army (avg tier 3, unverified) vs 10 looters | ≈ 650 | 6.6 | ≈ 0.025 | Greatly favored | no |
| 600-man army vs 100-man lord (avg tier 3, unverified) | — | — | army ≈ 0.18, lord ≈ 5.6 | — | army no, lord yes |

Big armies that crush small lords never earn credit; the outnumbered lord does.

**Underdog weight: prepared, off in v1.** `GreatOddsWeight = 1.0`; the option is ×1.5 when D > 1.5, the vanilla "Great odds" line (`PlayerBattleEndedLogEntry.cs:214`). The game rewards long odds elsewhere only through renown (`StrengthRatio^0.45`, `MapEventSide.cs:364`) and Valor above ratio 9 (`CS/CharacterDevelopment/TraitLevelingHelper.cs:44-53`). Fractional credit is kept in a second `Dictionary<string,float>` of remainders (registered container, `SS/SaveableBasicTypeDefiner.cs:165`), so the integer counter and v1 saves stay unchanged. It is empty while the weight is 1.0.

##### Which heroes on a counted side

- **Do not enumerate `Party.MemberRoster`.** Captured heroes have left it (`TakePrisonerAction`, `MapEvent.cs:1553,1589`), and so have uncaptured heroes of the defeated side, who became fugitives (`:1562-1564`).
- Walk every `MapEventParty` of the side (`MapEventSide.Parties`, `MapEventSide.cs:96`) and take the union of `mep.Troops` (`CS/MapEvents/MapEventParty.cs:105`) and `mep.WoundedInBattle` (`:65-69`):
  ```
  fought(h) = mep.WoundedInBattle.Contains(h.CharacterObject) || (h in mep.Troops && h ∉ woundedAtJoin(mep.Party))
  ```
  - `Troops` is built from `MemberRoster` only in the constructor and `MakeReadyParty` (`MapEventParty.cs:189-195,244-260`, `MapEventSide.cs:664-669`), so it still lists captured or scattered heroes.
  - `WoundedInBattle` matters because a rebuild skips heroes already wounded in an earlier round (`:244-260`).
  - `woundedAtJoin` drops heroes wounded before the battle, who never fight (`CanTroopJoinBattle`, `DefaultTroopSupplierProbabilityModel.cs:113-122`). It is the set of heroes with `IsWounded` in the party's `MemberRoster` when `OnPartyAddedToMapEventEvent` fires, the same heroes the `MapEventParty` constructor just put in `Troops` as `RosterTroopState.Wounded` (`MapEventParty.cs:251-255`, `FlattenedTroopRoster.cs:106-108`). **Not `h.IsWounded` at the end** (an earlier draft): a hero who fought, was never knocked out and left the mission at low HP keeps that HP (`Mission.EndMissionInternal` → `Agent.OnRemove` → `PartyGroupAgentOrigin.OnAgentRemoved`, `MB/Mission.cs:4064-4066`, `MB/Agent.cs:4610`, `CS/AgentOrigins/PartyGroupAgentOrigin.cs:125-129`) without entering `WoundedInBattle` (only a knockout does, `MapEventParty.cs:277-282`; routing does not, `:284-292`). Not the roster state at the end either: `Update` rebuilds it from `IsWounded` every round (`:244-260`). For a party that joined before the game was loaded (no join record) the end-of-event `RosterTroopState.Wounded` is the fallback.
  - Skip `DeathMark == DiedInBattle`: they die right after the event.
- **[C] Main hero: only if a mission agent was built for him in this `MapEvent`.** He never fights in autoresolve (`MakeReady(includeHumanPlayers: false)`, `MapEventSide.cs:690-697`; `CanTroopJoinBattle` returns `!IsPlayerCharacter`, `:116-117`) yet he is in `Troops`. `IsPlayerSimulation` is no help: only the `BattleSimulation` constructor writes it, always true (`CS/BattleSimulation.cs:57`), and it is never reset (`MapEvent.cs:218-219`). `AsymHpMissionLogic.OnAgentBuild` records the mark. Any event with the main party is a player event (`MapEvent.cs:102`).
- **Late joiners count** (they get a `MapEventParty`, `MapEventSide.cs:280-286`). Parties that left are removed from `Parties` (`:288-294`) and do not count.
- **Known over-count:** in missions, heroes who were available but never spawned pass the `Troops` term. Accepted for v1.

#### 4.3.3 Display

- **API (confirmed).** `InformationManager.DisplayMessage(InformationMessage)` (`Lib/InformationManager.cs:53`) is `DisplayMessageInternal?.Invoke(message)` (`:55`), a no-op without UI. Constructors `(string)` and `(string, Color)` at `Lib/InformationMessage.cs:15,21`; `Color.FromUint` reads ARGB (`Lib/Color.cs:107-118`).
- **Difficulty line:** `Battle difficulty: 1.3 (Slight disadvantage)`, D to one decimal, optionally with the Warband advantage. Add "(not counted: too easy / too small)" when that is already known from initial strength. Printed:
  1. in `MapEventStarted` when `mapEvent.IsPlayerMapEvent` (`MapEvent.cs:248`; `PlayerMapEvent => MobileParty.MainParty?.MapEvent`, `:102`);
  2. in `OnPartyAddedToMapEventEvent` when the event has started and is the player's: the player's late join, or a reinforcement that changes D. A per-event "started" flag ignores the initialisation calls.
- **Post-battle line** in `MapEventEnded` when `IsPlayerMapEvent`: `Veteran battle counted: X → Y`, or `Battle not counted: <reason> (difficulty 0.2, Greatly favored)`. Reasons: raid, errand, no winner, no fighting, too small, too easy, not in the battle (main hero not spawned). Not `OnPlayerBattleEndEvent` (`CampaignEvents.cs:887`), which fires before results are committed (`PlayerEncounter.cs:1171-1175`). Whether either event fires when the player leaves or the enemy flees is **(unverified)**.
- **Tuning log for every event:** battle type, F0, E0, D and vanilla `StrengthRatio` per side, casualty strengths, siege days and siege kill counters, decision and reason. It answers "how often do AI lords fight per year", which the code cannot.
- **Deferred:** a reprint at mission start (a `MissionLogic` from `OnBeforeMissionBehaviorInitialize`, `MB/MBSubModuleBase.cs:105`, printing in `OnDeploymentFinished`, `MB/MissionBehavior.cs:204`; whether all mission types reach it is **(unverified)**), and an `ENCOUNTER_TEXT` line through `AfterGameMenuInitializedEvent` (`CampaignEvents.cs:757`; never our own `[GameMenuInitializationHandler("encounter")]`, which replaces the native one, `GameMenuCallbackManager.cs:61-65`).
- **Caveats.** The encounter power bar hides strength as 1 vs 0 when info is hidden (`CSVM/GameMenu/Overlay/EncounterMenuOverlayVM.cs:697-700`), and our line would leak it (open: print "?"). The bar uses live `CalculateCurrentStrength()` (`PartyBase.cs:748`), so it can differ slightly from D.

#### 4.3.4 Kills: not counted in v1

- **Missions:** `OnHeroCombatHitEvent.isFatal` over-reports (1.8). Reliable attribution needs `MissionBehavior.OnAgentRemoved` (states 3/4, `MB/Mission.cs:2685-2695`), and it covers only `PartyGroupAgentOrigin` (`PartyAgentOrigin.OnScoreHit` is empty, `CS/AgentOrigins/PartyAgentOrigin.cs:178-180`).
- **Autoresolve:** `OnHeroCombatHitEvent` (`CampaignEvents.cs:917`) knows the striker; `isFatal` means downed (`MapEventSide.cs:882-885`). Kill vs knockout is readable only for hero victims; regular victims need a Harmony postfix on `MapEventSide.OnTroopKilled` / `OnTroopWounded` (`:572,562`).
- The event has no `isSimulatedHit` flag; separating paths by `Mission.Current != null` is **(unverified)**. `HeroKilledEvent`, `CharacterDefeated` and `Agent.KillCount` are unusable.
- **Possible v2:** a "downs" term from mission `OnAgentRemoved` plus simulation `OnHeroCombatHitEvent`.

#### 4.3.5 Storage, save compatibility, seeding, cleanup

- **[C] Storage: `Dictionary<string,int>` keyed by `Hero.StringId`,** synced in `CampaignBehaviorBase.SyncData`.
  - Already registered (`SS/SaveableBasicTypeDefiner.cs:160`), so no `SaveableTypeDefiner`; a custom definer risks a duplicate `Dictionary.Add` (`SS/Definition/DefinitionContext.cs:94-100,126-132`). `Dictionary<MBGUID,int>` is not registered. `Dictionary<Hero,int>` is registered (`CS/SaveableCampaignTypeDefiner.cs:574`) but keeps dead heroes in the save graph; not used.
  - Values go into `[SaveableField(0)] Dictionary<string, object> _records` (`CS/CampaignBehaviorDataStore.cs:12-13`). A missing key returns false and leaves the field unchanged (`:32-36`); a duplicate key in one `SyncData` throws (`:29`).
- **Naming.** Class `IronfleshVeteranBehavior`, id `"Ironflesh_VeteranBehavior"`, keys `"Ironflesh_Battles_v1"` and `"Ironflesh_BattleFrac_v1"`. The load fallback matches the **class name** (`GetType().Name`, `CampaignBehaviorDataStore.cs:88-96`), so keep it distinctive. The match is a substring test on the record key and renames the record it takes: a behaviour class of another mod whose name is contained in `"Ironflesh_VeteranBehavior"` (for example `VeteranBehavior`) and which has no record of its own would take our counts, and Ironflesh would seed again. No class in vanilla or DADG matches (checked against every `class *Behavior` in the decompiled game and DADG code); a third-party-mod risk only, accepted.
- **Adding Ironflesh to an existing save.** Order: `InitializeCampaignBehaviors` → `LoadBehaviorData` → `RegisterEvents` (`CS/Campaign.cs:1322-1324`). With no record, `SyncData` is not called and the initializer stays (`CampaignBehaviorDataStore.cs:84-97`). VeteranXp works at once; VeteranBattles is seeded.
- **Removing Ironflesh.** The record holds only vanilla types, so it deserializes; `LoadBehaviorData` clears the store (`CS/CampaignBehaviors/CampaignBehaviorManager.cs:47-53`) and `OnBeforeSave` writes only present behaviours (`:39-45`).
- **[C] Seeding NPCs.** `HeroCreated` fires only from `HeroCreator.InitializeHeroFromSettings` (`CS/HeroCreator.cs:323`, MCP `callers`), never for XML lords. So `SeedAll` runs in `OnNewGameCreatedPartialFollowUpEndEvent` (`IMbEvent<CampaignGameStarter>`, `CampaignEvents.cs:865`; after `InitializeMainParty`, `Campaign.cs:1549-1562`) and in `OnGameLoadedEvent` (`IMbEvent<CampaignGameStarter>`, `:869`) when the save has no Ironflesh data, tracked by a sentinel key `"__seeded"` in the same dictionary.
  - `battles0 = round(occ × min(150, 3 × max(0, Age − 18)))`, occ = 1.0 lords, 0.5 wanderers, 0 everyone else.

    | Hero | battles0 | VeteranBattles |
    |---|---|---|
    | Lord, age 28 | 30 | +3.80 |
    | Lord, age 38 | 60 | +5.45 |
    | Lord, age 50 | 96 | +6.70 |
    | Lord, age 68+ (cap) | 150 | +7.96 |
    | Wanderer, age 26 | 12 | +2.09 |

  - **Why age, not level:** almost all DADG lords start at L24 (4.2), so any level-based seed gives them all the same count (for example 3.5 battles per level = 84 battles, +6.34). Age gives a spread (DADG lord median 38, range 18-89; computed by the report author, **unverified**). The balance and how live age derives from XML `age` are **(unverified)**.
  - Later heroes: `HeroCreated` (`IMbEvent<Hero, bool>`, `:611`) seeds by age; `HeroComesOfAgeEvent` (`:727`) starts at 0.
- **Main hero.**
  - New game: `SeedAll` seeds him by age at PartialFollowUpEnd; reset to 0 at `OnCharacterCreationIsOverEvent` (`IMbEvent<int>`, `:609`, fired for i = 0..9 at `:1465-1470`) with `i == 0`, so the HP refill at `i == 9` (4.4) sees the final value.
  - **Existing save: seed from the game statistics.** `IStatisticsCampaignBehavior` (`CS/CampaignBehaviors/IStatisticsCampaignBehavior.cs:3`) is in CampaignSystem, implemented by `StatisticsCampaignBehavior` (`SB/CampaignBehaviors/StatisticsCampaignBehavior.cs:19`, registered for every campaign, `SB/SandBoxSubModule.cs:39,81`). Read it with `Campaign.Current?.GetCampaignBehavior<IStatisticsCampaignBehavior>()` (`CS/Campaign.cs:1005-1008`), no reflection.

    | Getter (class / interface) | Field | Incremented at |
    |---|---|---|
    | `GetNumberOfBattlesWon()` (`:527` / `:27`) | `_numberOfbattlesWon` (`:53`, synced `:125`) | `:394` |
    | `GetNumberOfBattlesLost()` (`:532` / `:29`) | `_numberOfbattlesLost` (`:55`, synced `:126`) | `:406` |
    | `GetNumberOfVillagesRaided()` (`:592` / `:53`) | `_numberOfVillagesRaided` (`:79`, synced `:138`) | `:349` |

    ```
    seed = floor(SeedDiscount × max(0, won + lost − villagesRaided))     SeedDiscount = 1.0
    ```
    - The counters cover player events with a winner (`:386-390`), army membership, autoresolve, surrenders, run-aways (as losses) and hideouts; completed raids count in both `won` and `villagesRaided` (`:348`). Subtracting raids removes them. Do not add hideouts (already in `won`). **[C] Confirmed: a successful village defence also increments `villagesRaided`.** The raid component fires `RaidCompleted` with `winnerSide = Defender` when the attackers do not win (`CS/MapEvents/RaidEventComponent.cs:237`), and `OnRaidCompleted` only checks `HasWinner && PlayerSide == winnerSide` (`StatisticsCampaignBehavior.cs:346-349`). So the seed under-counts village defences by one each, against the decision that defenders count. The game keeps no record that separates them; accepted for v1.
    - **[C] No per-battle record exists** (`_lastPlayerBattleSize`, `:109`, only feeds a stat), so the honour rule cannot be applied to past battles.
    - Read it in `OnGameLoadedEvent`, after `LoadBehaviorData` has loaded every behaviour (`CS/Campaign.cs:1321-1324,1535-1542`), never inside our own `SyncData` (list order, `CampaignBehaviorManager.cs:47-53`).
    - **Fallback to the age seed** (as a lord) when the interface is null, or `won + lost == 0` while the player is clearly not new (clan tier > 0 or level > 5; thresholds unverified).
  - Ironflesh never writes the vanilla counters.
- Seed eagerly in event handlers, never lazily inside `MaxHitpoints`.
- **[C] Cleanup on death is required.** `MaxCreatedPostfixIndex` is not saved and is recomputed on load (`CS/CampaignObjectManager.cs:33,37-46,291-298`), and `FindNextUniqueStringId` returns the template id when no registered object has it (`:134-145`). An unregistered dead hero's StringId can therefore go to a new hero after save and load. Remove the entry on `HeroKilledEvent` (`:721`), which fires before `UnregisterDeadHero` (`:448-453`); not on `OnHeroUnregisteredEvent` (`:1075`). Battle deaths: `MapEventEnded` (death-marked heroes skipped) → `HandleMapEventEnd` → `KillCharacterAction.ApplyByBattle` → `HeroKilledEvent`. Vanilla `AgingCampaignBehavior.OnHeroKilled` prunes only one of its two dictionaries (`:50-55`); do not copy it.
- **Max HP only rises** (both terms grow; entries go only on death), so no re-clamp is needed. Current HP is not refilled when max rises.

#### 4.3.6 Hooks

| Hook | Signature | Use |
|---|---|---|
| `CampaignEvents.OnPartyAddedToMapEventEvent` | `IMbEvent<PartyBase>` (`CS/CampaignEvents.cs:1105`) | per-party join record (strength, wounded heroes) for F0/E0 and the hero filter; late-join print |
| `CampaignEvents.MapEventStarted` | `IMbEvent<MapEvent, PartyBase, PartyBase>` (`:783`) | mark started; difficulty print |
| `CampaignEvents.MapEventEnded` | `IMbEvent<MapEvent>` (`:781`) | rule, credit, post-battle line, log |
| `CampaignEvents.HeroKilledEvent` | `IMbEvent<Hero, Hero, KillCharacterAction.KillCharacterActionDetail, bool>` (`:721`) | remove entry |
| `CampaignEvents.OnNewGameCreatedPartialFollowUpEndEvent` | `IMbEvent<CampaignGameStarter>` (`:865`) | `SeedAll`, new game |
| `CampaignEvents.OnGameLoadedEvent` | `IMbEvent<CampaignGameStarter>` (`:869`) | `SeedAll` incl. statistics seed, if no data |
| `CampaignEvents.OnCharacterCreationIsOverEvent` | `IMbEvent<int>` (`:609`) | main hero = 0 at `i == 0` |
| `CampaignEvents.HeroCreated` | `IMbEvent<Hero, bool>` (`:611`) | seed by age |
| `CampaignEvents.HeroComesOfAgeEvent` | `IMbEvent<Hero>` (`:727`) | start at 0 |
| `CampaignBehaviorBase.SyncData` / `IDataStore.SyncData<T>(string, ref T)` | `CS/CampaignBehaviorBase.cs:24`, `CS/IDataStore.cs:5-9` | save/load |
| `CharacterStatsModel.MaxHitpoints` | `CS/ComponentInterfaces/CharacterStatsModel.cs:9` | read both terms |
| `MissionLogic.OnAgentBuild(Agent, Banner)` | as in 5.4 | main hero spawned |
| `MBSubModuleBase.OnGameEnd(Game)` | MCP `search_symbols` | clear `Instance` |

Not used: `OnPlayerBattleEndEvent` (`:887`), `OnHeroCombatHitEvent` (`:917`), `OnHeroUnregisteredEvent` (`:1075`).

#### 4.3.7 C# sketch (not compile-checked; `// verify` = API not confirmed)

```csharp
public sealed class IronfleshVeteranBehavior : CampaignBehaviorBase
{
    internal static IronfleshVeteranBehavior Instance;              // cleared in SubModule.OnGameEnd
    private const string SeededKey = "__seeded";                     // cannot collide with a Hero.StringId
    private Dictionary<string, int> _battles = new Dictionary<string, int>();      // saved
    private Dictionary<string, float> _fraction = new Dictionary<string, float>(); // saved; empty while GreatOddsWeight == 1
    private readonly Dictionary<MapEvent, float[]> _initial = new Dictionary<MapEvent, float[]>(); // runtime
    private readonly HashSet<MapEvent> _started = new HashSet<MapEvent>();                        // runtime
    private MapEvent _mainHeroFoughtIn;                              // runtime; set by the mission logic

    public IronfleshVeteranBehavior() : base("Ironflesh_VeteranBehavior") { Instance = this; }

    public override void RegisterEvents()
    {
        Instance = this;   // on loads RegisterEvents runs right after LoadBehaviorData (Campaign.cs:1323-1324)
        CampaignEvents.OnPartyAddedToMapEventEvent.AddNonSerializedListener(this, OnPartyAdded);
        CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnStarted);
        CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnEnded);
        CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
        CampaignEvents.OnNewGameCreatedPartialFollowUpEndEvent.AddNonSerializedListener(this, _ => SeedAll(newGame: true));
        CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, _ => SeedAll(newGame: false));
        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, i => { if (i == 0) Set(Hero.MainHero, 0); });
        CampaignEvents.HeroCreated.AddNonSerializedListener(this, (h, offspring) => Set(h, AgeSeed(h)));
        CampaignEvents.HeroComesOfAgeEvent.AddNonSerializedListener(this, h => Set(h, 0));
    }

    public override void SyncData(IDataStore ds)
    {
        ds.SyncData("Ironflesh_Battles_v1", ref _battles);
        ds.SyncData("Ironflesh_BattleFrac_v1", ref _fraction);
        if (_battles == null) _battles = new Dictionary<string, int>();
        if (_fraction == null) _fraction = new Dictionary<string, float>();
    }

    internal static void MarkMainHeroFought(MapEvent me) { if (Instance != null && me != null) Instance._mainHeroFoughtIn = me; }

    internal static int GetBattles(Hero h)                          // hot path: no GetCampaignBehavior<T>()
    {
        var inst = Instance;
        if (inst == null || h == null || Campaign.Current == null) return 0;
        return inst._battles.TryGetValue(h.StringId, out int n) ? n : 0;
    }

    // ---- initial strengths and display ----
    private void OnPartyAdded(PartyBase party)
    {
        MapEvent me = party.MapEvent;
        if (me == null || party.Side == BattleSideEnum.None) return;
        if (!_initial.TryGetValue(me, out var s)) _initial[me] = s = new float[2];
        s[(int)party.Side] += party.GetCustomStrength(party.Side, me.SimulationContext);   // verify SimulationContext visibility
        if (_started.Contains(me) && me.IsPlayerMapEvent) PrintDifficulty(me);            // late join or reinforcement
    }

    private void OnStarted(MapEvent me, PartyBase attacker, PartyBase defender)
    {
        _started.Add(me);
        if (me.IsPlayerMapEvent) PrintDifficulty(me);
    }

    private float D(MapEvent me, BattleSideEnum side, float[] init)
    {
        if (init == null) return me.GetMapEventSide(side).StrengthRatio;                  // loaded mid-battle
        float own = init[(int)side], enemy = init[1 - (int)side];                         // verify enum values 0/1
        return Math.Min(AsymHp.DCap, (enemy + AsymHp.StrengthSmoothing) / (own + AsymHp.StrengthSmoothing));
    }

    // ---- the rule ----
    private static string EventReject(MapEvent me)
    {
        if (me.IsForcingVolunteers || me.IsForcingSupplies) return "errand";
        if (!me.HasWinner) return "no winner";
        if (me.AttackerSide.CasualtyStrength + me.DefenderSide.CasualtyStrength <= AsymHp.MinCasualtyStrength)
            return "no fighting";
        return null;
    }

    private string SideReject(MapEvent me, BattleSideEnum side, float[] init, float d)
    {
        if (me.IsRaid && side == BattleSideEnum.Attacker) return "raid";                  // defenders count normally
        if (init != null && init[1 - (int)side] < AsymHp.MinEnemyStrength) return "too small";
        if (d >= AsymHp.DMin) return null;
        if (me.IsSiegeAssault && HardSiege(me, side, init)) return null;
        return "too easy";
    }

    private static bool HardSiege(MapEvent me, BattleSideEnum side, float[] init)
    {
        SiegeEvent siege = me.MapEventSettlement?.SiegeEvent;                             // still attached here
        if (siege != null && siege.SiegeStartTime.ElapsedDaysUntilNow >= AsymHp.SiegeLongDays) return true;
        float own0 = init != null ? init[(int)side] : 0f;
        return own0 > 0f && me.GetMapEventSide(side).CasualtyStrength >= AsymHp.SiegeGruesomeFrac * own0;
    }

    private void OnEnded(MapEvent me)
    {
        bool mainFought = _mainHeroFoughtIn == me;
        if (mainFought) _mainHeroFoughtIn = null;
        _initial.TryGetValue(me, out float[] init);
        try
        {
            int before = GetBattles(Hero.MainHero);
            string eventReason = EventReject(me), playerReason = eventReason;
            foreach (BattleSideEnum side in new[] { BattleSideEnum.Defender, BattleSideEnum.Attacker })
            {
                float d = D(me, side, init);
                string reason = eventReason ?? SideReject(me, side, init, d);
                if (reason == null) CreditSide(me.GetMapEventSide(side), mainFought, AsymHp.CreditWeight(d));
                if (me.IsPlayerMapEvent && side == me.PlayerSide) playerReason = reason;
                Log(me, side, init, d, reason);                                             // tuning log, every event
            }
            if (me.IsPlayerMapEvent) ReportPlayer(me, before, GetBattles(Hero.MainHero), playerReason, mainFought);
        }
        finally { _initial.Remove(me); _started.Remove(me); }
    }

    private void CreditSide(MapEventSide side, bool mainFought, float weight)
    {
        var done = new HashSet<Hero>();
        foreach (MapEventParty mep in side.Parties)
        {
            foreach (var e in mep.Troops)                                     // FlattenedTroopRoster; verify element API
                Consider(e.Troop.HeroObject, mep, mainFought, done, weight);
            foreach (var t in mep.WoundedInBattle.GetTroopRoster())          // verify roster enumeration
                Consider(t.Character.HeroObject, mep, mainFought, done, weight);
        }
    }

    private void Consider(Hero h, MapEventParty mep, bool mainFought, HashSet<Hero> done, float weight)
    {
        if (h == null || !done.Add(h)) return;
        if (h.DeathMark == KillCharacterAction.KillCharacterActionDetail.DiedInBattle) return;
        if (h == Hero.MainHero) { if (!mainFought) return; }
        else if (h.IsWounded && !mep.WoundedInBattle.Contains(h.CharacterObject)) return;   // SUPERSEDED: use woundedAtJoin (4.3.2)
        AddCredit(h, weight);
    }

    private void AddCredit(Hero h, float w)                              // w == 1 in v1, so _fraction stays empty
    {
        float total = w + (_fraction.TryGetValue(h.StringId, out float f) ? f : 0f);
        int whole = (int)total;
        _battles.TryGetValue(h.StringId, out int n);
        _battles[h.StringId] = n + whole;
        float rest = total - whole;
        if (rest > 0f) _fraction[h.StringId] = rest; else _fraction.Remove(h.StringId);
    }

    // ---- seeding and cleanup ----
    private void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail d, bool notify)
    { _battles.Remove(victim.StringId); _fraction.Remove(victim.StringId); }     // required: StringIds can be reused

    private void SeedAll(bool newGame)
    {
        if (_battles.ContainsKey(SeededKey)) return;
        foreach (Hero h in Hero.AllAliveHeroes)
            if (!_battles.ContainsKey(h.StringId)) Set(h, AgeSeed(h));
        if (!newGame) Set(Hero.MainHero, StatisticsSeed());              // new game: reset to 0 at creation
        _battles[SeededKey] = 1;
    }

    private static int StatisticsSeed()
    {
        var st = Campaign.Current?.GetCampaignBehavior<IStatisticsCampaignBehavior>();
        if (st == null) return AgeSeed(Hero.MainHero, asLord: true);
        int total = st.GetNumberOfBattlesWon() + st.GetNumberOfBattlesLost();
        if (total == 0 && PlayerLooksVeteran()) return AgeSeed(Hero.MainHero, asLord: true);   // thresholds unverified
        return (int)(AsymHp.SeedDiscount * Math.Max(0, total - st.GetNumberOfVillagesRaided()));
    }

    private static int AgeSeed(Hero h, bool asLord = false)
    {
        float occ = asLord || h.IsLord ? AsymHp.SeedOccLord : h.IsWanderer ? AsymHp.SeedOccWanderer : 0f;  // verify
        float years = Math.Max(0f, h.Age - AsymHp.SeedAgeStart);
        return MathF.Round(occ * Math.Min(AsymHp.SeedMaxBattles, AsymHp.SeedPerYear * years));
    }

    private void Set(Hero h, int n) { if (h != null) _battles[h.StringId] = n; }

    // PrintDifficulty, ReportPlayer, Log and PlayerLooksVeteran: see 4.3.3; not sketched.
}
```

Constants in `AsymHp` (one place, MCM later):

```csharp
internal static partial class AsymHp
{
    public const float VetXpX0 = 20000f, VetXpK = 1.48f, VetBattlesB0 = 12.5f, VetBattlesK = 2.15f;
    public const float StrengthSmoothing = 10f, DCap = 10f, DMin = 0.5f, MinEnemyStrength = 3f, MinCasualtyStrength = 0f;
    public const float SiegeLongDays = 7f, SiegeGruesomeFrac = 0.25f;
    public static float GreatOddsWeight = 1.0f;                 // option: 1.5
    public const float GreatOddsThreshold = 1.5f;
    public static readonly float[] LabelCuts = { 2.0f, 1.33f, 1.1f, 0.9f, 0.5f };   // Outnumbered .. Fair advantage, else Greatly favored
    public const float SeedPerYear = 3f, SeedAgeStart = 18f, SeedMaxBattles = 150f,
                       SeedOccLord = 1.0f, SeedOccWanderer = 0.5f, SeedDiscount = 1.0f;
    public static float VeteranXp(int totalXp) => VetXpK * (float)Math.Log(1.0 + totalXp / (double)VetXpX0, 2);
    public static float VeteranBattles(int n)  => VetBattlesK * (float)Math.Log(1.0 + n / (double)VetBattlesB0, 2);
    public static float CreditWeight(float d)  => d > GreatOddsThreshold ? GreatOddsWeight : 1f;
}
```

The model and mission-logic changes are in 5.4.

#### 4.3.8 Open questions

1. **How often AI lords fight.** No cadence in code; 10-40 battles per lord per year is a guess **(unverified)**. Read it from the tuning log before tuning B0/k2, the seed rate or `MinEnemyStrength`.
2. **Thresholds.** `DMin` 0.5 vs 0.33, `MinEnemyStrength` 3.0, `SiegeLongDays` 7, `SiegeGruesomeFrac` 0.25 and the label cut-offs need in-game tuning.
3. **Siege walls** in D: decide from the logged `StrengthRatio` after playtest.
4. **Battle types.** Do `BattleTypes.None`, `SiegeAmbush` and naval events (`IsNavalMapEvent`, `MapEvent.cs:221`) count? v1: yes, under the normal rule.
5. **Run-aways** with sacrificed troops (`DefaultTroopSacrificeModel`) pass the casualty test. Keep?
6. **Hideouts.** The ratio counts the full party; the player fields only part of it **(unverified)**.
7. **Hidden info.** Print "?" when the enemy's info is hidden?
8. **Save/load between mission rounds** loses `_mainHeroFoughtIn` (not saved), so that battle is not counted for him **(unverified edge)**.
9. **Load-time finalization.** `MapEvent.OnAfterLoad` (saves older than v1.2.0, `MapEvent.cs:483-497`), `Settlement.AfterLoad` and quest `OnGameLoaded` can finalize events; whether listeners are live then is **(unverified)**. They should fail `HasWinner`.
10. **Settlement heroes in sieges.** Whether a governor appears in `Parties` is **(unverified)**.
11. **DADG `PrivateWarEncounterModel`** replaces `EncounterModel`; its effect on surrender and bribe paths was not checked **(unverified)**.
12. **Optional soft cap** on the veteran terms (MCM) if 140+ HP lords prove too strong against DADG guns.
13. **In-game check** that both dictionaries round-trip through a save and that adding and removing Ironflesh behaves as read **(unverified)**.
14. **Parties that leave a running event** stay in F0/E0 (no removal event; see "As built" in 4.3). The known case is `RemoveNearbyPartiesFromPlayerMapEvent` when the main party leaves an event still in `Wait` (`MapEvent.cs:595-597`). Accepted for v1, like vanilla `StrengthOfSide`.

### 4.4 Body-shape base HP

Status: designed from four verified research reports (body data, edit points, NPC distribution, creation flow). Built as PLAN steps 6-7 on 2026-11-28, see "As built" (4.4.8) and the config file (4.4.7). It compiles and passes the offline tests, but has **not been tested in game**.

#### 4.4.1 Feasibility

- **[C] Both inputs are saved per hero.** Height lives in `Hero.StaticBodyProperties` (`[SaveableProperty(100)]`, `CS/Hero.cs:171-172`). Build and weight are `Hero.Build` (`[SaveableProperty(112)]`, `:177-178`) and `Hero.Weight` (`[SaveableProperty(111)]`, `:174-175`), floats with default 0.5 (`Core/DynamicBodyProperties.cs:21`); the editor sliders run 0..1 (`FaceGenVM.cs:1585` weight, `:1595` build). The struct itself has no clamp.
- **[C] Height is not a field of its own.** It is `FaceGenerationParams.HeightMultiplier` (`MB/FaceGenerationParams.cs:60`), decoded from the static key. The editor's "Height" slider shows it, 0..1 in single player (`FaceGenVM.cs:1558-1565`, clamp `:1824-1826`). `TaleWorlds.Core.FaceGen` has no height getter (`type_info`).
- **Reading height:**
  1. **Native (recommended).** `MBBodyProperties.GetParamsFromKey(ref FaceGenerationParams, BodyProperties, bool earsAreHidden, bool mouthHidden)` (`MB/MBBodyProperties.cs:22-25`), then read `HeightMultiplier`. Canonical setup is `BodyGenerator.InitBodyGenerator` (`MB/BodyGenerator.cs:30-39`); its `SetRaceGenderAndAdjustParams` (`:37`) does not touch height (`FaceGenerationParams.cs:115-136`). Each call allocates `float[320]` (`:98`) and runs a native decode, so read once per hero and snapshot. Safety during save load is **(unverified in game)**.
  2. **Managed fallback.** `((KeyPart8 >> 19) & 63) / 63f`, based only on the private multiplayer helper `BodyProperties.ClampHeightMultiplierFaceKey` (`Core/BodyProperties.cs:175-186`), which writes into the `KeyPart7` slot by mistake (`:183`). Whether it equals the native value is **(unverified)**; log both.
- **[C] `KeyPart8 == 0` means "unknown".** It occurs for 9 vanilla lords and 56 DADG lords (all 502 DADG keys are 128 characters, so `StaticBodyProperties.cs:102-117` does not explain it). Treat as 0.5.
- **[C] Do not use `GetScaleFromKey` or `Agent.AgentScale`.** Scale depends on age and gender through skin `min_scale` (`skins.xml:12,3426,6143,9253,23122`), so HP would grow as a child ages **(formula unverified)**.
- **[C] HP must never read the live `Weight` or `Build`.** `DynamicBodyCampaignBehavior.DailyTick` (`:51-64`) drifts the main hero every day (weight ±0.025 by settlement visits, −0.1 when starving; build +0.025 near battles, else −0.015), clamped to `[0.7·u, 1.3·u]` around a baseline `u` (`:43-49`) that is reset after every editor save, at character creation, on heir takeover and at PartialFollowUpEnd (`:80-113`).

#### 4.4.2 Term

```
height01 = snapshot (native HeightMultiplier, clamped 0..1; KeyPart8 == 0 -> 0.5)
build01  = snapshot of Hero.Build (0..1)
Body     = BodyHeightPts × (height01 − 0.5) + BodyBuildPts × (build01 − 0.5)  [+ BodyWeightPts × (weight01 − 0.5)]
BodyHeightPts = 12, BodyBuildPts = 10, BodyWeightPts = 0 (off)      // ±6 height, ±5 build, ±11 total
```

- It goes inside `HeroCore`, before the troop floor and the perk share (4.2). At the extremes (±11) it equals about 3.7 Vigor points, so it flavours HP but cannot outweigh attributes. The numbers are a proposal **(unverified in play)**.
- **Weight is off:** its main-hero baseline moves with every edit and the daily drift tracks food, not constitution.

| | Slim (build 0.2) | Average (0.5) | Heavy (0.8) |
|---|---|---|---|
| **Short** (height 0.2) | −6.6 | −3.6 | −0.6 |
| **Average** (0.5) | −3.0 | 0 | +3.0 |
| **Tall** (0.8) | +0.6 | +3.6 | +6.6 |
| Extremes (0/0, 1/1) | −11 | | +11 |

- **Heroes only.** A troop's body is seeded by `StringId.GetDeterministicHashCode()` (`CS/CharacterObject.cs:620-632`), one body per troop type, and mission agents draw a separate random body (`MissionFaceCacheView.GetRandomBodyPropertyForTroop`), so a troop term would shift whole troop types at random and not match what the player sees.
- **No gender normalisation by default.** Vanilla key medians are equal (height median 30 for 199 men and 198 women). DADG men read lower (median 27, mean 23.3, n=309, vs women 30 / 28.6, n=193), largely because of the 53 male zero keys; without them it was not recomputed **(unverified)**. The only managed gender rule is the player's mother at father × 0.7..0.9 during creation (`MB/MBBodyProperties.cs:249`). Optional switch `NormaliseHeightByGender`: `height01' = clamp(0.5 + (h − median_g), 0, 1)` with a constant median per gender computed once from nonzero keys. Turn it on only if logs show a gap.

#### 4.4.3 Snapshot

- **[C] Storage: `Dictionary<string,float>` keyed by `Hero.StringId`** (`height01`, `build01`; as built also `weight01`, so the optional weight points of 4.4.7 never need a new snapshot), registered container (`SS/SaveableBasicTypeDefiner.cs:165`). No `StaticBodyProperties` or tuple container is registered, so store derived floats. Storing inputs rather than `Body` keeps the constants tunable. The main hero's id is `"main_hero"` (`CS/Campaign.cs:1227`).
- **[C] Main hero: snapshot at `OnCharacterCreationIsOverEvent`, `i == 9`.** The player can step back to earlier stages until the end (`CharacterCreationManager.cs:107-123`), and `OnNewGameCreated` / `OnSessionLaunched` / PartialFollowUpEnd run before creation (`CS/Campaign.cs:1549-1561`). Index 9 runs after DynamicBody's index-1 baseline and after advanced start (index 8). At the same point set `MainHero.HitPoints = MaxHitPoints` (5.2 #4); the veteran reset at `i == 0` has already run.
- **[C] Other heroes on a new game:** the same sweep snapshots every living hero without an entry: XML lords and notables (`Hero.Deserialize`, `CS/Hero.cs:1634`, no `HeroCreated`) and the StoryMode family, whose bodies are overwritten during creation (`SM/StoryModeObjects/StoryModeHeroes.cs:76-130`, `SM/.../StoryModeCharacterCreationCampaignBehavior.cs:232-234,329-331,658-673,744-746`).
- **[C] Heroes created later:** pending set on `HeroCreated` (`IMbEvent<Hero, bool>`, `CS/CampaignEvents.cs:611`), snapshot on the next `HourlyTickEvent` (`:845`). `DynamicBodyCampaignBehavior.OnHeroCreated` re-rolls Weight and Build for `!bornNaturally` heroes inside the same event (`:99-106`; `HeroCreator.cs:323` passes `isOffspring`), and `MbEvent` listeners run LIFO, so we could see pre-roll values. `HeroComesOfAgeEvent` does not change the body.
- **[C] Existing saves:** backfill on `OnGameLoadedEvent` (`:869`), which runs after `SyncData` (`CS/Campaign.cs:1321-1324,1535-1542`). Missing keys leave the field unchanged (`CS/CampaignBehaviorDataStore.cs:32-36`; with no record at all `SyncData` is not called, `:84-97`), so initialise inline and null-check. Height comes from the current key (one-time grandfathering). For the main hero, `build01` could come from DynamicBody's private `_unmodifiedBuild` via reflection (ignore `-1`, `:27-29`) **(unverified)**; otherwise the live `Build` (±30% drift band).
- **Cleanup on death (decision):** remove both entries on `HeroKilledEvent`, for the same StringId-reuse reason as 4.3.5. Dead heroes are not snapshotted.
- **[C] Never snapshot inside `MaxHitpoints`.** For heroes without an entry (or during creation) return `Body = 0` and enqueue. Cost: two `TryGetValue`.
- **Heir takeover:** the new main hero already has a snapshot; drift and V-key edits do not touch HP.

#### 4.4.4 Post-creation edit points and the lock

The snapshot alone makes HP immune to every edit below. The lock keeps the visible body consistent with HP. **Decision: layer C (sink prefix) only; the Body tab is not hidden.**

| # | Edit point | What it writes | Handling |
|---|---|---|---|
| 1 | **V key** (game key 44 `"FacegenWindow"`, `MB/GenericCampaignPanelsGameKeyCategory.cs:30,68`) → `MapScreen.OpenFaceGeneratorScreen()` (`SBV/Map/MapScreen.cs:1290-1300,1802-1803`), also `OpenFacegenScreenAux()` (`:2380`); guard `Campaign.Current.IsFaceGenEnabled` | Full editor (filter from `BarberCampaignBehavior.GetFaceGenFilter()`, `:224-238`) | Lock #4. Do not set `IsFaceGenEnabled = false`: `OnSessionStart` forces it back (`CS/Campaign.cs:712-723`) |
| 2 | **Barber dialogue** `GivePlayerAHaircut()` (`BarberCampaignBehavior.cs:172-181`) | Hair-only stage (`:53`); 100 gold only if the key changed (`:140-158`) | None |
| 3 | **Ctrl+V paste** in `BodyGeneratorView` (`:541-549`) | Full static key, Weight, Build; race forced to 0 (`FaceGenVM.cs:2199-2209`). Hotkey in game **(unverified)** | Lock #4 |
| 4 | **[C] Single sink** `CharacterObject.UpdatePlayerCharacterBodyProperties(BodyProperties properties, int race, bool isFemale)` (`CS/CharacterObject.cs:399-409`, override of the `BasicCharacterObject` virtual). Acts only when `IsPlayerCharacter && IsHero`, writes `StaticBodyProperties`, `Weight`, `Build`, `Race`, `IsFemale`, then fires `OnPlayerBodyPropertiesChanged`. Callers: `BodyGenerator.SaveCurrentCharacter()` (`MB/BodyGenerator.cs:49-54`) and the culture stage | Static key, Weight, Build, Race, IsFemale | **Harmony prefix (layer C), required.** After `_creationDone`: Weight and Build ← current hero values; race and gender ← current. Key: decode old and new, copy `HeightMultiplier` and every `KeyWeights[i]` whose deform key has `GroupId == 0` (body) from old to new, re-encode with `ProduceNumericKeyWithParams(FaceGenerationParams, bool, bool, ref BodyProperties)` (`MB/MBBodyProperties.cs:37`), using `GetDeformKeyData(int keyNo, int race, int gender, int age)` (`:59`) and `GetFaceGenInstancesLength` (`:66`) as `FaceGenVM.cs:1501-1532` does. Face and hair survive. Exact round trip **(unverified)**; fallback: keep the old static key if height or body keys differ. Patching the override catches the base-virtual call (standard CLR dispatch, untested) |
| 5 | `BarberState..ctor(BasicCharacterObject, IFaceGeneratorCustomFilter)` (`BarberState.cs:17-21`) | Which tabs exist | **Not used** (layer B rejected): the Body tab also holds skin colour, voice and race (`FaceGenVM.cs:1952-1958,2045-2047`), and Ctrl+V bypasses it |
| 6 | Cheat `import_main_hero` (`CampaignCheats.cs:175-195` → `CharacterData.InitializeHeroFromCharacterData`, `:186-187,218`) | Weight, Build, key; no event | None; snapshot keeps HP stable |
| 7 | Daily drift (`DynamicBodyCampaignBehavior.DailyTick`) | Weight, Build | None; HP reads the snapshot |
| 8 | `Hero.ModifyHair` (`CS/Hero.cs:1888-1893`), no indexed callers | Full key after `FaceGen.SetHair` | None |
| 9 | Heir takeover (`OnPlayerCharacterChangedEvent`, `CS/CampaignEvents.cs:931`) | Nothing directly | Snapshot exists; lock #4 applies to the new main hero |
| 10 | During creation (StoryMode setters, culture-stage sink call, navigating back) | Key, Weight, Build | Not locked: lock gated on `_creationDone` |
| 11 | Not live: `FaceGeneratorMissionView`, `FaceGen.SetBody` (`MBBodyProperties.cs:197-204`, no callers) | n/a | None |

Not recommended: restoring the old body after `OnPlayerBodyPropertiesChangedEvent`. Face and body share one key, and the restore would fight DynamicBody's baseline reset.

#### 4.4.5 Hooks and C# sketch

Hooks: `OnCharacterCreationIsOverEvent` (`i == 9`: sweep, `_creationDone`, main-hero refill), `HeroCreated` (pending), `HourlyTickEvent` (flush), `OnGameLoadedEvent` (backfill), `HeroKilledEvent` (remove), `SyncData`, `AsymHpCharacterStatsModel.MaxHitpoints` (via `HeroCore`), the Harmony prefix on `UpdatePlayerCharacterBodyProperties`, and an optional log on `OnPlayerBodyPropertiesChangedEvent` (native vs managed height).

```csharp
internal static partial class AsymHp
{
    public const float BodyHeightPts = 12f, BodyBuildPts = 10f, BodyWeightPts = 0f;
    public static bool NormaliseHeightByGender = false;

    public static float BodyTerm(Hero h)
    {
        var b = IronfleshBodyBehavior.Instance;
        if (b == null || !b.TryGet(h, out float h01, out float b01)) { b?.Enqueue(h); return 0f; }
        return BodyHeightPts * (h01 - 0.5f) + BodyBuildPts * (b01 - 0.5f);
    }

    public static float ReadHeight01(Hero hero)                  // snapshot code only, never from the model
    {
        ulong kp8 = hero.StaticBodyProperties.KeyPart8;
        if (kp8 == 0UL) return 0.5f;
        float managed = ((kp8 >> 19) & 63UL) / 63f;              // unverified
        try
        {
            var p = FaceGenerationParams.Create();
            p.CurrentRace = hero.CharacterObject.Race; p.CurrentGender = hero.IsFemale ? 1 : 0; p.CurrentAge = hero.Age;
            MBBodyProperties.GetParamsFromKey(ref p, hero.BodyProperties, false, false);
            return MathF.Clamp(p.HeightMultiplier, 0f, 1f);       // log against 'managed' while testing
        }
        catch { return managed; }
    }
}

public sealed class IronfleshBodyBehavior : CampaignBehaviorBase
{
    internal static IronfleshBodyBehavior Instance;              // cleared in SubModule.OnGameEnd
    Dictionary<string, float> _height = new Dictionary<string, float>();
    Dictionary<string, float> _build  = new Dictionary<string, float>();
    bool _creationDone;
    readonly HashSet<string> _pending = new HashSet<string>();   // not saved
    readonly List<Hero> _pendingHeroes = new List<Hero>();
    internal static bool CreationDone => Instance != null && Instance._creationDone;

    public IronfleshBodyBehavior() { Instance = this; }

    public override void RegisterEvents()
    {
        Instance = this;
        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, i => { if (i == 9) OnCreationOver(); });
        CampaignEvents.HeroCreated.AddNonSerializedListener(this, (h, isOffspring) => Enqueue(h));
        CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, FlushPending);
        CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, s => { _creationDone = true; SnapshotAllMissing(); });
        CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, (victim, killer, detail, notify) =>
            { _height.Remove(victim.StringId); _build.Remove(victim.StringId); });
    }

    public override void SyncData(IDataStore ds)
    {
        ds.SyncData("Ironflesh_BodyHeight_v1", ref _height); if (_height == null) _height = new Dictionary<string, float>();
        ds.SyncData("Ironflesh_BodyBuild_v1",  ref _build);  if (_build  == null) _build  = new Dictionary<string, float>();
        ds.SyncData("Ironflesh_CreationDone_v1", ref _creationDone);
    }

    public bool TryGet(Hero h, out float h01, out float b01)
    {
        b01 = 0.5f;
        return _height.TryGetValue(h.StringId, out h01) && _build.TryGetValue(h.StringId, out b01);
    }

    public void Enqueue(Hero h)
    {
        if (h != null && !_height.ContainsKey(h.StringId) && _pending.Add(h.StringId)) _pendingHeroes.Add(h);
    }

    void OnCreationOver()
    {
        SnapshotAllMissing();
        _creationDone = true;
        Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;    // 5.2 #4; veteran reset ran at i == 0
    }

    void FlushPending()
    {
        if (!_creationDone) return;
        foreach (var h in _pendingHeroes) if (!h.IsDead) Snapshot(h);
        _pendingHeroes.Clear(); _pending.Clear();
    }

    void SnapshotAllMissing()
    {
        foreach (var h in Hero.AllAliveHeroes) Snapshot(h);
        foreach (var h in Hero.DeadOrDisabledHeroes) if (!h.IsDead) Snapshot(h);      // disabled, not dead; verify IsDead
    }

    void Snapshot(Hero h)
    {
        if (h == null || _height.ContainsKey(h.StringId)) return;
        _height[h.StringId] = AsymHp.ReadHeight01(h);
        _build[h.StringId]  = MathF.Clamp(h.Build, 0f, 1f);     // old-save main hero: optionally _unmodifiedBuild (unverified)
    }
}

[HarmonyPatch(typeof(CharacterObject), nameof(CharacterObject.UpdatePlayerCharacterBodyProperties))]
static class BodyLockPatch                                       // layer C
{
    static void Prefix(CharacterObject __instance, ref BodyProperties properties, ref int race, ref bool isFemale)
    {
        if (!IronfleshBodyBehavior.CreationDone || !__instance.IsPlayerCharacter || !__instance.IsHero) return;
        Hero h = __instance.HeroObject;
        StaticBodyProperties key = BodyLock.KeepBodyKeys(h, h.StaticBodyProperties, properties.StaticProperties); // decode/copy/re-encode, 4.4.4 #4
        properties = new BodyProperties(new DynamicBodyProperties(properties.Age, h.Weight, h.Build), key);         // verify ctor
        race = __instance.Race; isFemale = h.IsFemale;
    }
}
```

`BodyLock.KeepBodyKeys` is not sketched; see 4.4.4 #4.

#### 4.4.6 Open questions and risks

1. **Height decode:** does the managed decode equal native `HeightMultiplier`? Log both for a few dozen heroes **(unverified)**.
2. **Native call during load** (`OnGameLoadedEvent`, hourly tick): safe? **(unverified in game)** If not, use the managed decode.
3. **Zero keys:** do the 65 lords with `KeyPart8 == 0` render at height 0? The 0.5 fallback hides it for HP, not for visuals **(unverified)**.
4. **DADG male distribution** without zero keys was not recomputed; decide on gender normalisation after logs **(unverified)**.
5. **Layer C round trip:** does decode, copy and re-encode keep face keys bit-exact? **(unverified)**
6. **Old-save main hero:** live `Build` may be up to ±30% off baseline; `_unmodifiedBuild` reflection is **(unverified)** and reflects the last editor save.
7. **Barber default stage array** (7 elements, likely Body..Taint) **(unverified)**.
8. **Encyclopedia, clan and companion screens** cannot edit a body **(unverified)**; the editor always targets `Hero.MainHero`.
9. **Generated hero ids** are assumed unique while the hero lives; reuse after death is handled by the cleanup.
10. **Balance:** ±11 is a flavour term; constants are a proposal **(unverified in play)**.

#### 4.4.7 Config file `ironflesh.json` (user requirement, step 6)

- **Location:** `Module/ironflesh.json`, next to `SubModule.xml`. It is a source file of the module folder, so `deploy.ps1` copies it with `Module/`. The folder is found from the Ironflesh assembly (`bin/Win64_Shipping_Client/../..`, accepted when it holds `SubModule.xml`); otherwise from `ModuleHelper.GetModuleFullPath("Ironflesh")` (`TaleWorlds.ModuleManager/ModuleHelper.cs:71-74`, which throws for an unknown id, so the call is guarded).
- **When it is read:** once, in `IronfleshSubModule.OnSubModuleLoad`, into `AsymHp.Body` (a `BodyConfig`). It is parsed with the game's `Newtonsoft.Json` 13 (`bin/Win64_Shipping_Client`, reference `Private=false`), with JSON comments allowed.
- **Shape and meaning:** for each of `body.height`, `body.build` (muscle) and `body.weight` (fat), an `offset` and `points`:
  ```
  effective = clamp(slider + offset, 0, 1)        // offset −1..1, default 0
  Body     += points × (effective − 0.5)          // points 0..50; defaults 12 / 10 / 0 from AsymHp
  ```
  An optional `body.normaliseHeightByGender` (default false) is applied to the raw height before the offset, using the medians `HeightMedianMale` / `HeightMedianFemale` = 30/63 (the vanilla key medians of 4.4.2). For example, offset +0.6 on an average 0.5 slider gives 1.0, the maximum (+6 HP for height).
- **Applied at evaluation time** on the stored raw snapshots (`AsymHp.BodyTerm(h, b, w, AsymHp.Body, isFemale)`). Editing the file and restarting changes HP without a new snapshot. This is also why weight is snapshotted even though its default points are 0.
- **Never crashes:** a missing or unreadable file, empty or invalid JSON, a non-object root, a wrong type or a non-finite number all fall back to the default. An out-of-range value is clamped. An unknown key is ignored (keys starting with `_`, such as the shipped `_comment`, are comments). Each case writes a `[Ironflesh] Config: …` line (`Debug.Print`), plus one summary line with the active values. All defaults and ranges are constants in `AsymHp.Math.cs` (`BodyHeightPts`, `BodyBuildPts`, `BodyWeightPts`, `BodyOffsetMin/Max`, `BodyPointsMin/Max`, `NormaliseHeightByGender`).
- The shipped file holds the defaults, and a unit test checks that it parses without warnings to `BodyConfig.Default`.

#### 4.4.8 As built (PLAN steps 6-7; checked against code, unverified in game)

- **`IronfleshBodyBehavior`** (`src/Ironflesh/IronfleshBodyBehavior.cs`):
  - Saved data: **three** `Dictionary<string,float>` (`Ironflesh_BodyHeight_v1`, `_BodyBuild_v1`, `_BodyWeight_v1`; registered container, `SS/SaveableBasicTypeDefiner.cs:165`) and `Ironflesh_BodyCreationDone_v1` (bool). A null record is replaced by an empty dictionary.
  - Provider: `AsymHp.BodyTermProvider`, which does only dictionary lookups (height and build, plus weight when present). A hero without a height or build entry gets 0 and is queued; nothing is snapshotted inside `MaxHitpoints`.
  - `i == 9` (`IMbEvent<int>`, `CS/CampaignEvents.cs:609`): snapshot every living hero (`Hero.AllAliveHeroes` and the living ones in `Hero.DeadOrDisabledHeroes`, `CS/Hero.cs:797-799`), set the creation flag, drop the pending queue, refill the main hero, then `ClampAllHeroes` and `ResyncAllRosters`. These are needed because session launch, which normally clamps and resyncs, ran before creation. MbEvent runs newest listeners first (`CS/MbEvent.cs:24-43`) and this behaviour registers after `AsymHpCampaignBehavior`, so it runs before that behaviour's own `i == 9` refill (which is then a no-op).
  - Full HP after a snapshot: vanilla fills HP while the body term is still 0 (`Hero.SetCharacterObject`, `CS/Hero.cs:2021`) and the clamps only lower HP, so every snapshot path (`i == 9`, hourly, load backfill) refills a hero who was at full HP before the write to the new max. A positive body term would otherwise leave him up to +11 below max until he heals.
  - `HeroCreated` (`:611`): queue only, because DynamicBody re-rolls the body after our listener (MbEvent order, 5.1). `HourlyTickEvent` (`:845`): snapshot the queue (taken by swap, since the clamp can queue again), then `ClampHero` and `ResyncHero` for each hero.
  - `OnGameLoadedEvent` (`:869`): set the creation flag and backfill. The main hero's build and weight come from DynamicBody's `_unmodifiedBuild` / `_unmodifiedWeight` (`DynamicBodyCampaignBehavior.cs:27-29`, saved `:131-132`, -1 = unset) through reflection, else the live values.
  - `HeroKilledEvent` (`:721`): remove all three entries and the queue entry. `OnPlayerBodyPropertiesChangedEvent` (`:599`): log the live native and managed height next to the snapshot.
  - Every handler is guarded.
- **Height reader** (`BodyReader`):
  - `KeyPart8 == 0` → 0.5.
  - Native: `FaceGenerationParams.Create()` (`MB/FaceGenerationParams.cs:78-112`, which allocates `KeyWeights = new float[320]`), then `CurrentRace`, `CurrentGender` and `CurrentAge` as `BodyGenerator.InitBodyGenerator` sets them (`MB/BodyGenerator.cs:30-39`), then `MBBodyProperties.GetParamsFromKey(ref p, hero.BodyProperties, false, false)` (`MB/MBBodyProperties.cs:22-25`) and `HeightMultiplier` (`FaceGenerationParams.cs:60`).
  - The first native exception switches to the managed decode `AsymHp.ManagedHeight01` for the rest of the session. A native crash (access violation) cannot be caught **(risk, unverified)**.
  - The first 40 snapshots log native, managed and the chosen value.
- **Body lock** (`src/Ironflesh/BodyLockPatch.cs`):
  - Patch target: `[HarmonyPatch(typeof(CharacterObject), "UpdatePlayerCharacterBodyProperties", BodyProperties, int, bool)]`, the override at `CS/CharacterObject.cs:399-409`; the parameter names `properties`, `race` and `isFemale` match.
  - Installed in `OnSubModuleLoad` by `new Harmony("Ironflesh").PatchAll(assembly)` inside try/catch. The code then checks through `Harmony.GetPatchInfo` that the prefix is attached, and logs the result.
  - The prefix acts only when `CreationDone`, `IsPlayerCharacter` and `IsHero` hold. It keeps race, gender, `Weight` and `Build`. A request that changes race or gender (a Ctrl+V paste carries the gender, `FaceGenVM.SetBodyProperties`; a debug editor or a multi-race mod can change both) keeps the whole old static key, because the new key's face and hair indices belong to another race or gender and decoding them with the kept ones would make the comparison meaningless. Otherwise it merges the static key in `BodyLock.KeepBodyKeys`:
    - unchanged key → pass;
    - decode old and new; if height and every body key (`GroupId == 0`, plus the hidden `height` / `weight` / `build` keys of `FaceGenVM.cs:1508-1522`) are within `BodyLockTolerance` = 0.02 → take the new key unmerged (face and hair edit);
    - otherwise copy those keys from old to new, re-encode with `ProduceNumericKeyWithParams(p, false, false, ref bp)` (`MB/MBBodyProperties.cs:37-40`) and decode the result: if a body key moved → **keep the old key** (face edit dropped), else use the merged key;
    - any exception → keep the old key, unless the body was already known to be unchanged.

    The prefix catches everything. Whenever the old key is kept although the request carried another key (face or hair edit dropped), the player also gets an on-screen message (`InformationManager.DisplayMessage`), not only a log line.
  - `earsAreHidden` and `mouthHidden` are always false in the lock, while the editor passes `isDressed && Equipment.EarsAreHidden` (`BodyGenerator.cs:37,44`). Whether this changes any face key is **unverified**.
- **Dependency:** `Module/SubModule.xml` lists `Bannerlord.Harmony` `DependentVersion="v2.4.2"`. The launcher ignores the change set (`ApplicationVersion.IsSame(…, checkChangeSet: false)`, `Launcher.Library/LauncherVM.cs:434`, `Library/ApplicationVersion.cs:69-77`), so it matches the installed `v2.4.2.248`. The csproj references `0Harmony.dll` from the workshop `bin/Win64_Shipping_Client` with `Private=false`.
- **Tests:** offline `BodyTermConfigTests`, `BodyBehaviorTests` and `ConfigParseTests`; in game `body_snapshot`, `body_config`, `body_lock`, `body_death_cleanup` and `body_new_hero`, plus body checks in `hero_hp_fresh`, `veteran_death_cleanup` and `veteran_save_roundtrip` (TESTING §5.2). None of the in-game tests has run yet.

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

   Scripted overrides such as the duel still win, because they run after spawn. It also records that the main hero got an agent in the current `MapEvent` (4.3.2), before the `agent.IsHero` early return.

   **As built (PLAN step 3, `src/Ironflesh/AsymHpMissionLogic.cs`; checked against code, unverified in game):**
   - Added in `OnMissionBehaviorInitialize`. `Mission.AfterStart` calls it after `OnBeforeMissionBehaviorInitialize` and before any agent exists (it clears the agent lists first, `MB/Mission.cs:3369-3383`), so `OnBeforeMissionBehaviorInitialize` is not needed. A behaviour added there misses only `OnBehaviorInitialize`, which it does not use.
   - `OnAgentBuild` runs after `BuildAgent` for the mount first, then the rider (`MB/Mission.cs:3828-3843`); `agent.IsHuman` (`MB/Agent.cs:630`) filters mounts out.
   - Campaign (`Game.Current.GameType is Campaign`), non-hero: `HealthLimit = round(ScalePartyPerkBonus(BaseHealthLimit, HealthLimit))`, `Health` kept full (it is lowered only if an earlier behaviour left it below full). Rounded because the `Health` setter ceils (`MB/Agent.cs:1333-1340`). Heroes are left alone.
   - Custom battle only (game type `TaleWorlds.MountAndBlade.CustomBattle.CustomGame` or a subclass, matched by type name so the mod needs no reference to that DLL; not multiplayer): `BaseHealthLimit = HealthLimit = Health = round(TroopCore(agent.Character))` for every human, generals included. `EditorGame`, multiplayer and game types added by other mods are left alone (the four vanilla `GameType` subclasses are `Campaign`, `CustomGame`, `EditorGame`, `MultiplayerGame`). The mode is detected once per mission.
   - The body is wrapped in try/catch: a throw would escape into `Mission.SpawnAgent`; on failure the agent keeps its vanilla HP and the error is logged.
   - The step-5 main-hero mark is a marked comment only.
3. **Campaign behaviours**, all registered in `OnGameStart`, with their static `Instance` cleared in `OnGameEnd`:
   - `AsymHpCampaignBehavior` (as built, PLAN step 4): clamp on session launch and daily; main hero to full HP at `i == 9`; wounded-hero roster resync (5.2 row 2) on session launch (which also turns `AsymHp.ScaledWoundedLimit` on), hourly, for the involved parties at `MapEventStarted` and `MapEventEnded`, and for a hero's party and prison rosters at `HeroGainedSkill`, `HeroLevelledUp` and `PerkOpenedEvent`. Every handler is wrapped in try/catch; a failed resync turns the scaled limit off for the session and recounts once under the vanilla limit;
   - `IronfleshVeteranBehavior` (4.3): initial strengths, honourable-battle rule, battle counter, display, seeding, death cleanup;
   - `IronfleshBodyBehavior` (4.4): body snapshot and death cleanup. **Correction (step 6):** `MbEvent` listeners run newest first (`AddNonSerializedListener` prepends, `Invoke` walks the list, `CS/MbEvent.cs:24-43`), so a later-registered `i == 9` listener runs *before* `AsymHpCampaignBehavior`'s, not after. The body behaviour therefore refills the main hero itself, right after its snapshot, which is correct in either order.
4. **Harmony, now required** (`Bannerlord.Harmony` is a declared dependency since step 7):
   - required: the body lock, a prefix on `CharacterObject.UpdatePlayerCharacterBodyProperties` (4.4.4 #4);
   - optional: `PayForCrimeAction` and `TownHorseRaceMissionController`.
   DADG already depends on Harmony, so it is installed in the target setup.

### 5.2 Assumptions of ~100, with fixes

| # | Location | Assumption | Fix |
|---|---|---|---|
| 1 | `DefaultCharacterStatsModel.cs:28` | base 100 for all | the new model (4.1-4.4) **[C]** |
| 2 | `DefaultCharacterStatsModel.cs:13-16`, used at `Hero.cs:246,317,392,400` and `PartyHealCampaignBehavior.cs:220-221` | wounded at a flat 20 | `WoundedHitPointLimit = max(1, round(0.2×max))`. This also fixes the prisoner heal cap and the point where autoresolve heroes go down **[C]**. **Blocked (review 2026-11-28):** `TroopRoster` caches `_totalWoundedHeroes` (`CS/Roster/TroopRoster.cs:29`) and updates it only when an HP write crosses the limit (`:632-636`, `Hero.cs:392-399`); a scaled limit also moves when max HP changes (skills, XP, battles, body), so the cache drifts until the next load (`:138-141`). **Resolved (PLAN step 4, unverified in game):** `AsymHpCampaignBehavior` recounts rosters through the private `InitializeCachedData` (`:146-173`; it only recomputes the four cached totals and sets the write-only `_isInitialized`), called through an open-instance delegate made once by reflection. It covers the member and prison rosters of `MobileParty.All` (garrisons are mobile parties too) and `Settlement.All` (settlement prisoners), skips rosters with no heroes (`TotalHeroes` is kept on every add, `:299-300`), and calls the public `UpdateVersion` when any of the four totals changed (not only the wounded-hero count), as `OnHeroHealthStatusChanged` does (`:632-642`). It runs on session launch and hourly over everything; for the involved parties at `MapEventStarted` (fired after all parties joined, `MapEvent.cs:690-703`, so the battle's healthy-hero count `MapEventSide.cs:248` and the post-battle destruction check `:414` read a correct cache) and at `MapEventEnded`; and for the hero's `PartyBelongedTo` member roster and `PartyBelongedToAsPrisoner` prison roster at `HeroGainedSkill` (after `SetSkillValue`, `HeroDeveloper.cs:228-230`), `HeroLevelledUp` (`:315`, after `Level++` at `:241`) and `PerkOpenedEvent` (`Hero.cs:1328-1332`). `ScaledWoundedLimit` is turned on at session launch only if the delegate binds (otherwise logged, vanilla 20), and reset to false at game start and end; a resync that throws turns it off for the session and recounts once under the vanilla limit. Remaining drift sources are attribute points (no campaign event) and other mods' models: there the incremental count (`:299-302`, `:632-636`) may drift, including an undercount down to -1 (healthy count too high), until the next hourly resync (unverified in game) |
| 3 | `DefaultPerks.cs` flat +2/+5/+10, model lines 29-39 | perks sized for 100 | heroes: ×0.5 inside the model; troops: party bonus × base/100 in `OnAgentBuild` (`AsymHp.ScalePartyPerkBonus`, PLAN step 3 done) |
| 4 | `CharacterCreationContent.cs:141` | `MainHero.HitPoints = 100` | at `OnCharacterCreationIsOverEvent` `i == 9` set `HitPoints = MaxHitPoints`. **Done in `AsymHpCampaignBehavior` (PLAN step 4)**, moved forward from step 6 because the first run showed 36/43. The event fires for `i = 0..9` at the end of `FinalizeCharacterCreationState` (`CharacterCreationState.cs:48-57`, `CampaignEvents.cs:1465-1470`); vanilla listeners act only at `i == 1` and `i == 8` (advanced start, `CampaignAdvancedStartingPlayerOptionsCampaignBehavior.cs:218-221`), so nothing lowers HP afterwards. The body behaviour (4.4.3) must refill again after its snapshot, and the veteran reset (`i == 0`) already precedes it |
| 5 | `Hero.cs:381-391` clamps only on write; `_health` is saved | old saves show HP above max | on session launch and daily, set `h.HitPoints = Min(h.HitPoints, h.MaxHitPoints)` for all living heroes. **Done (PLAN step 4):** the setter returns early on an equal value (`Hero.cs:381-383`), so the behaviour writes `MaxHitPoints` only when `HitPoints` is above it; it sweeps `Hero.AllAliveHeroes` and the living ones in `Hero.DeadOrDisabledHeroes` (`Hero.cs:797,799`). Lowering to max never crosses below the wounded limit, so `OnHeroWounded` does not fire. Also needed after attribute or perk changes. The veteran terms only raise max and the body term is a fixed snapshot, so they add no new clamp cases; a hero first snapshotted with a small body can drop by up to 11 one hour after creation, which the daily clamp covers |
| 6 | `PayForCrimeAction.cs:21` | death chance `(1 - HP×0.01)×0.25` | Harmony: use `HP/MaxHP`. Otherwise a full-HP 42-HP player has about 14.5% death chance |
| 7 | `TownHorseRaceMissionController.cs:182-184` (verifier correction: this is the **rider**, not the horse) | rider `Health = Monster.HitPoints` (100) | Harmony postfix, `Health = Min(Health, HealthLimit)`. Low priority, since this is a non-combat race |
| 8 | `DefaultPartyHealingModel.cs:189-228` | 11/+8/20/−19 HP per day | v1: accept. A 45-HP hero heals in about 4 days, a 120-HP hero in about 11. Optional: Harmony on `PartyHealCampaignBehavior.HealMemberHeroes` to scale by MaxHP/100. Starvation −19 is harsh on low-HP heroes |
| 9 | `DefaultCombatSimulationModel.cs:21`, `MapEventSide.cs:851` | 20-40 damage per hit | v1: keep. A peasant is downed 48-95% per equal hit instead of 20-40%, and tier power already favours elites, so it is counted twice. Optional `CombatSimulationModel` decorator, e.g. damage × sqrt(struckMaxHP/100) for regulars (signature **unverified**) |
| 10 | `DefaultCombatXpModel.cs:28,40` | XP proportional to victim max HP | Peasant kills give about 45% of the current XP, so troop upgrades and player levelling slow down, and slower TotalXp also slows VeteranXp (4.3). The mission `fatal` flag inflates XP against autoresolve (1.8). Decision: keep (Warband-like), or decorate `CombatXpModel` to normalise (signature **unverified**) |
| 11 | `MB/Mission.cs:3269,3285-3291` | drowning 10 per tick, burning −2 per tick | accept |
| 12 | StoryMode heals to 50 (`FindHideoutTutorialQuest.cs:491,538,542` etc.), `CampaignIncidentEffects.cs:252-254` | absolute heal or damage | accept (minor) |
| 13 | `ArenaDuelMissionController.cs:124-126` (225 in the spy quest), `FamilyFeudIssueBehavior.cs:1502-1508` (350), `NotableWantsDaughterFoundIssueBehavior.cs:1048,1078` | scripted absolute HP | accept, since they are quest-scripted |
| 14 | `PerkActivationHandlerCampaignBehavior.cs:19-20` | perk unlock heals +PrimaryBonus | harmless: the setter clamps to the new max |
| 15 | `Core/BasicCharacterObject.cs:236-239`, `monsters.xml:19` | custom battle = 100 | `OnAgentBuild` sets the troop formula when not in a campaign |
| 16 | UI percentages (`MapInfoVM.cs:205`, `PartyCharacterVM.cs:574` etc.) | ratio-based | no change |

### 5.3 Project prerequisites

Ironflesh is its own module (this repo), not part of Brd.ModTools.

- Reference `TaleWorlds.CampaignSystem.dll`, `TaleWorlds.Core.dll`, `TaleWorlds.MountAndBlade.dll`, `TaleWorlds.Library.dll`, `TaleWorlds.Localization.dll`, and `SandBox.dll` if needed, from `Game/bin/Win64_Shipping_Client` (and `Game/Modules/SandBox/bin/...`), with `Private=false`. Brd.ModTools lacks the CampaignSystem reference (`<RE>/src/Brd.ModTools/Brd.ModTools.csproj:20-53`), so its csproj is not a complete template.
- `SubModule.xml` depends on Native, SandBoxCore, Sandbox at v1.5.7, and loads after DellarteDellaGuerra when present. The body lock (4.4.4) adds a required dependency on `Bannerlord.Harmony` and a `Private=false` reference to its `0Harmony.dll`; done in step 7 (workshop `2859188632/bin/Win64_Shipping_Client/0Harmony.dll`, assembly 2.4.2.0, overridable with `-p:HarmonyDir=`).
- In Bannerlord-RE, fix `HeavyAttackDamageModel` to chain through `BaseModel` before testing alongside DADG (section 2), or disable Brd.ModTools during tests.

### 5.4 C# sketch (1.5.7 APIs as read; names marked // verify were not compile-checked)

```csharp
using System;
using System.Collections.Generic;
using HarmonyLib;                                    // Bannerlord.Harmony (0Harmony.dll)
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;             // KillCharacterAction (4.3.7)
using TaleWorlds.CampaignSystem.CampaignBehaviors;   // IStatisticsCampaignBehavior (4.3.5)
using TaleWorlds.CampaignSystem.CharacterDevelopment; // DefaultPerks
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.MapEvents;           // MapEvent, MapEventSide, MapEventParty (4.3.7)
using TaleWorlds.CampaignSystem.Party;               // MobileParty; verify namespace
using TaleWorlds.CampaignSystem.Roster;              // TroopRoster (4.3.7)
using TaleWorlds.CampaignSystem.Siege;               // SiegeEvent (4.3.2)
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

// One using list for all sketches in 4.3.7, 4.4.5 and 5.4.
internal static partial class AsymHp
{
    // Troop formula (4.1, "TroopHP" in the prose).
    public const float TroopBase = 36f, TroopPerLevel = 0.6f, TroopMeleeDiv = 8f, TroopMin = 35f, TroopMax = 90f;
    // Hero formula (4.2). No HeroCap.
    public const float HeroBase = 35f, HeroVigorMul = 3f, HeroSkillDiv = 15f, HeroPerkScale = 0.5f;
    public const float MeleeShare = 0.8f, LeadershipShare = 0.2f;
    public const float WoundedFrac = 0.2f;                 // wounded at 20% of max HP
    public static bool PresenceEnabled = false;            // Social term, off by default
    // Veteran constants and functions: 4.3.7. Body constants and BodyTerm: 4.4.5.

    public static int BestMelee(BasicCharacterObject c)
        => Math.Max(c.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded),
                    c.GetSkillValue(DefaultSkills.Polearm)));

    // TroopHP of 4.1. BasicCharacterObject API only, so custom battle can use it as well.
    public static float TroopCore(BasicCharacterObject c)
        => MathF.Clamp(TroopBase + TroopPerLevel * c.Level + BestMelee(c) / TroopMeleeDiv, TroopMin, TroopMax);

    public static float HeroCore(Hero h)
    {
        float skill = MeleeShare * BestMelee(h.CharacterObject)
                    + LeadershipShare * h.CharacterObject.GetSkillValue(DefaultSkills.Leadership);
        float v = HeroBase
            + HeroVigorMul * h.GetAttributeValue(DefaultCharacterAttributes.Vigor)   // verify static names
            + h.GetAttributeValue(DefaultCharacterAttributes.Endurance)
            + skill / HeroSkillDiv
            + BodyTerm(h);                                                  // 4.4, 0 until snapshotted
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
    static readonly TextObject VetXpText = new TextObject("{=!}Veteran (experience)");
    static readonly TextObject VetBattlesText = new TextObject("{=!}Veteran (battles)");

    public override int MaxCharacterTier => BaseModel.MaxCharacterTier;
    public override int GetTier(CharacterObject c) => BaseModel.GetTier(c);

    public override int WoundedHitPointLimit(Hero hero)
        => Math.Max(1, MathF.Round(AsymHp.WoundedFrac * hero.MaxHitPoints));   // no recursion: MaxHitpoints never calls this

    public override ExplainedNumber MaxHitpoints(CharacterObject c, bool includeDescriptions = false)
    {
        ExplainedNumber vanilla = BaseModel.MaxHitpoints(c, false);   // keeps perks from any earlier model
        float perks = vanilla.ResultNumber - AsymHp.VanillaBaseHp;  // not - BaseNumber: Add raises BaseNumber (4.2); 0 for troops
        bool hero = c.IsHero && c.HeroObject != null;
        if (hero) perks -= AsymHp.MightyBlowShare(c);
        var r = new ExplainedNumber(hero ? AsymHp.HeroCore(c.HeroObject) : AsymHp.TroopCore(c),
                                    includeDescriptions, CoreText);
        if (perks != 0f) r.Add(perks * (hero ? AsymHp.HeroPerkScale : 1f), PerkText);
        if (hero)                                                      // 4.3; no cap
        {
            Hero h = c.HeroObject;
            int xp = h.HeroDeveloper?.TotalXp ?? 0;                     // verify getter visibility / null for children
            r.Add(AsymHp.VeteranXp(xp), VetXpText);
            r.Add(AsymHp.VeteranBattles(IronfleshVeteranBehavior.GetBattles(h)), VetBattlesText);
        }
        r.LimitMin(1f);
        return r;
    }
}

public sealed class AsymHpMissionLogic : MissionLogic
{
    public override void OnAgentBuild(Agent agent, Banner banner)
    {
        if (!agent.IsHuman || agent.Character == null) return;
        if (Campaign.Current == null)              // custom battle: BasicCharacterObject path (as built: CustomGame only, 5.1)
        {
            float hp = MathF.Round(AsymHp.TroopCore(agent.Character));
            agent.BaseHealthLimit = hp; agent.HealthLimit = hp; agent.Health = hp;
            return;
        }
        if (agent.Character == Hero.MainHero?.CharacterObject)          // 4.3.2: main hero fought in this MapEvent
            IronfleshVeteranBehavior.MarkMainHeroFought(MobileParty.MainParty?.MapEvent);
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
            cs.AddBehavior(new IronfleshVeteranBehavior());              // 4.3.7
            cs.AddBehavior(new IronfleshBodyBehavior());                 // 4.4.5
        }
    }
    protected override void OnSubModuleLoad()
        => new Harmony("Ironflesh").PatchAll();                          // body lock, 4.4.5; verify Harmony API version
    public override void OnGameEnd(Game game)
    {
        IronfleshVeteranBehavior.Instance = null;
        IronfleshBodyBehavior.Instance = null;
    }
    public override void OnMissionBehaviorInitialize(Mission mission)
        => mission.AddMissionBehavior(new AsymHpMissionLogic());
}

// AsymHpCampaignBehavior (sketch): on OnSessionLaunched and DailyTick, clamp every living hero:
//   h.HitPoints = Math.Min(h.HitPoints, h.MaxHitPoints);
// As built (PLAN step 4): it also refills the main hero at i == 9 and resyncs the roster wounded caches
// (5.2 rows 2, 4); IronfleshBodyBehavior must refill again after its i == 9 snapshot (4.4.5).
```

### 5.5 Test checklist

- Encyclopedia or party tooltip shows the "Constitution" line.
- A looter agent shows HealthLimit 45 (debug info is at `SandboxAgentStatCalculateModel.cs:526`).
- A hero wounded in battle writes back correctly and its wounded flag follows 20%.
- An old save loads with HP clamped.
- Custom battle troops show formula HP.
- With DADG on: plate absorption still applies (check the DADG combat log, `Integration.cs:7046-7071`) once `HeavyAttackDamageModel` is fixed.
- The tooltip shows "Veteran (experience)" and "Veteran (battles)" lines for heroes, and no line caps hero HP.
- "Battle difficulty: N (label)" prints when the player's battle starts and when the player joins a running battle.
- Counted and not-counted cases, each with the right post-battle line: lone player vs 6 looters (counted); big party vs 1-2 looters (too small or too easy); raiding a village (not counted: raid); **defending a village at about 1:1 (counted)**; surrender without fighting (no fighting); a lost battle (counted); a siege assault at D < 0.5 that lasted ≥ 7 days or cost ≥ 25% of own strength (counted); a main hero who stayed out of the mission (not counted for him).
- The tuning log has a line for every AI event, with D, `StrengthRatio`, casualties and the decision.
- Save round-trip: battle counts and body snapshots survive save and load; adding Ironflesh to an existing save seeds the main hero from the statistics; removing it leaves a loadable save.
- A hero who dies loses his entries (no StringId reuse carry-over).
- Body lock: after creation, the V-key editor keeps face and hair edits but height, build, weight, race and gender stay unchanged; Ctrl+V paste is also locked.
- Body term: log native vs managed height for a few dozen heroes; a newly created hero gets a snapshot within one in-game hour.

---

## 6. Risks and open questions

1. **Lethality.** With DADG guns (about 120-150 damage) and vanilla blows of 60-100, any 45-HP troop dies in one hit. High-HP heroes still die to guns. Plate absorption plus doubled knight HP makes elites very strong against levies. This is intended in the Warband spirit, but battle length and casualty rates will change a lot. Needs playtesting.
2. **Autoresolve** counts fragility twice (tier power plus lower HP). Decide whether to add the optional `CombatSimulationModel` decorator.
3. **XP and levelling pace** drop with low-HP victims (`DefaultCombatXpModel.cs:28,40`). Keep it, or normalise.
4. **Healing pace** is absolute. Low-HP heroes recover much faster, and starvation is brutal for them.
5. **Charisma.** Warband never tied HP to CHA. The Social "Presence" term is a deliberate deviation and off by default. Your call.
6. **Troops without explicit skills** (skill_template, e.g. villager_vlandia, the vlandian_militia_* troops) were not resolved. Their HP in the table is an estimate.
7. **Engine-side reactions.** Whether native C++ (hit reactions, AI retreat) reads Health or `DamagedPercentage` is **(unverified)**. Knockdown and dismount become easier for low-HP agents through the `HealthLimit` ratio (`MissionCombatMechanicsHelper.cs:26-80`).
8. **Performance.** `MaxHitPoints()` runs the model on every call, including the Hero setter and the UI. The formula does 3-5 skill or attribute lookups, plus a `TotalXp` read, a `log2` pair and three string-keyed dictionary lookups (battles, height, build) for heroes. `GetCampaignBehavior<T>()` walks a list (`CS/Campaign.cs:1005-1008`), so the hot path uses static `Instance` fields instead. Probably fine, unmeasured **(unverified)**.
9. **Model order with other mods.** Only DADG was checked. NavalDLC is a declared DADG dependency but is not installed, and whether DADG loads at all is **(unverified)**. Registering in `OnGameStart` puts us last, after DADG.
10. **Hero creation timing.** `Hero.cs:2021` sets HP once from the model before attributes and skills may be assigned. The daily clamp does not refill. NPC heroes may start below full until healed. Seeding (4.3.5) raises NPC max HP after that point, and a new hero's body snapshot lands on the next hourly tick (4.4.3), moving max by up to ±11. Optionally top up all heroes once on a new campaign, at `i == 9` after the body sweep (the veteran `SeedAll` has already run at PartialFollowUpEnd).
11. **Warband constants** (35, Ironflesh ≤ STR/3, random per-level points) come from web guides only **(unverified)**.
12. **No hero cap.** Veterans reach about 133-141 HP and the theoretical ceiling is about 163 (174 with a maximal body). Against DADG guns that hardly matters; against swords plus plate it may make old lords very hard to kill. An optional soft cap is open (4.3.8).
13. **Harmony is now required** for the body lock. If Bannerlord.Harmony is missing or the patch target changes, the lock fails; HP stays correct because it reads the snapshot (4.4.4).