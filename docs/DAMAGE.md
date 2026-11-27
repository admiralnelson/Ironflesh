# Damage and armour: Warband vs Bannerlord 1.5.7 vanilla vs DADG

**Sources.** This document merges four verified layer reports: bl-core, bl-sandbox, dadg and warband. Bannerlord claims cite the decompiled code. Warband claims come from two kinds of source:
- **[L]**: local Native data files, confirmed.
- **[W]**: community reconstructions (S1–S5), unverified. The Warband engine source is not available, so no Warband formula is confirmed in code.

Nothing was tested in game.

**Path prefixes:**
- `Core/` = `out/decompiled/TaleWorlds.Core/TaleWorlds/Core/`
- `MB/` = `out/decompiled/TaleWorlds.MountAndBlade/TaleWorlds/MountAndBlade/`
- `SB/` = `out/decompiled/SandBox/Sandbox/GameComponents/`
- `CS/` = `out/decompiled/TaleWorlds.CampaignSystem/TaleWorlds/CampaignSystem/`
- `CSH/` = `out/decompiled/TaleWorlds.CampaignSystem/Helpers/`
- `DI/` = `DADG/DellarteDellaGuerra.Integration.cs`
- `DD/` = `DADG/DellarteDellaGuerra.Domain.cs`
- `DInf/` = `DADG/DellarteDellaGuerra.Infrastructure.cs`
- `DMod/` = `Game/Modules/DellarteDellaGuerra/`
- `WB/` = `MountBlade Warband/Modules/Native/`

**Which models run.**

| Game type | Strike model | Damage model | Source |
|---|---|---|---|
| Campaign | `SandboxStrikeMagnitudeModel` | `SandboxAgentApplyDamageModel` | `SB/SandBoxSubModule.cs:41-42` |
| Custom battle | `DefaultStrikeMagnitudeModel` | `CustomAgentApplyDamageModel` | `CustomGame.cs:96,105` |

- DADG wraps both through `InstallModels` (`DI/:287-290` → `:7185-7195`), unless `EnableCombatOverhaul` is false.
- That flag ships as `true` (`DMod/config/dadg.config.xml:10`).
- That the runtime actually chains DADG's `BaseModel` onto Sandbox's model is (unverified).

---

## 1. The pipeline side by side

| Stage | Warband (Native) | Bannerlord 1.5.7 vanilla | DADG change |
|---|---|---|---|
| **Base damage** | Weapon damage from the item record. It is encoded as `value + 256×type`, where type 0 is cut, 1 pierce, 2 blunt. Arming Sword: 29 cut, 24 pierce (`WB/item_kinds1.txt:1759`) [L]. The column order is (unverified). | Physics magnitude, recomputed at every hit. Swing: `mag = 0.067×(E0−E1+0.5)`. Thrust: `0.125×0.5×W×v²` with W+2.5 if not thrown (`Core/CombatStatCalculator.cs:21-49`). Combat never reads the displayed number for melee (`MB/MissionCombatMechanicsHelper.cs:338-341,594`). | None |
| **Speed / timing** | Hold bonus: `raw = dmg × (clamp(hold,1,2)×0.5+0.5)`, at most ×1.25 (confirmed in S1) [W]. Speed term: `pow(melee_damage_speed_power, speed_bonus)` as written in S1, which contradicts `module.ini:89-90`, where 2.0 is an exponent on speed. `speed_bonus` is undefined. Unverified. | Speed = `ModifiedSpeed / const × sqrt(progressEffect)`, with `SwingSpeedConst 4.5454545` and `ThrustSpeedConst 11.764706`. The speed graph is in `managed_core_parameters.xml:119-154`. Extra linear speed is scaled ×0.7 for swings and ×0.5 for thrusts (`:490-499`), and it can be negative (C15). The sweet spot is the best of 5 points (`:501-511`). | None |
| **Weapon factor** | None separate; it is part of the item damage. | × Swing/Thrust damage factor. Crafted weapons take it from `BladeData` (`Core/Crafting.cs:131-132`). XML weapons use fixed factors by swing type: Cut 0.4, Pierce 0.32, Blunt 0.8 (`Core/WeaponComponentData.cs:432-466`). Bows, crossbows, thrown weapons and ammo use factor 1 (`:438-441`). | DADG melee weapons are crafted. Example: `castillon_b`, swing Cut 3.21, thrust Pierce 2.27 (`DDG_CraftingPieces.xml:1477,1489-1492`). The resulting damage is (unverified). |
| **Proficiency / skill** | `×(WPF×0.01×0.15+0.85)`, not for crossbows (not re-checked) [W]. Power Strike ×(1+0.08·PS) (`WB/skills.txt:37` [L]; formula [W]). | `× (1 + k×effectiveSkill)` before armour (`SB/SandboxAgentStatCalculateModel.cs:288-312`; `CS/DefaultSkillEffects.cs:243-251`). Melee and missile both use it (`MB/...Helper.cs:611-614`). | Firearms are mapped to Crossbow (`DInf/:2046-2063`), so they get no skill term. |
| **Strength** | `raw += STR/5`. S1 gives 1/5, S3 says "1/5 or 1/6" [W]. | None | None |
| **Weapon-type penalty** | 2H or polearm with shield or mounted ×0.85; polearm ×0.85; `itp_two_handed` ×0.9. This is the S1 Python version; the S1 PHP version differs [W]. | Mounted damage penalty `min(0, −0.2+0.002·Riding)` after armour, in Reductions. Crossbows are exempt; firearms are not (`SB/...ApplyDamageModel.cs:546-549`). | None |
| **Special magnitude modifiers** | Couched lance ×0.65 (`module.ini:80`) [L]. The formula is unverified. | × momentum. Then ×0.15 for a non-tip thrust or a hit with another bone (`:583-589`; `managed_core_parameters.xml:107-115`). Couched lance or braced spear: `CalculateBaseBlowMagnitudeForPassiveUsage`, which does 0 if neither side is mounted (`:565-571`). | Half-sword swing ×0.7 (`:68`). Non-tip thrust ×(multiplier/0.15): `09_ddg_lance` net 0.45, `10_Pike` net 0.3 (`:69-70`; `DI/:7524-7576`). A possible double penalty with vanilla's 0.15 is (unverified). |
| **Clamp before armour** | `clamp(raw, 0, 500)` (not re-checked) [W] | `specialMagnitude` clamped to 0..500 (`:531`) | None |
| **Random roll** | `D = (rand×0.1+0.9)×raw`, and the soak roll is 0.45–1.0 (confirmed in S1) [W] | None; the result is deterministic. | None |
| **Armour value** | Per item: head, body, leg. Plate Armor 0/55/17 (`WB/item_kinds1.txt:1095`) [L]. | Sum of modified armour over slots Head–Cape for the hit body part (`MB/Agent.cs:2823-2848`; `Core/Equipment.cs:243-289`). Then perk penetration (`SB/SandboxStrikeMagnitudeModel.cs:280-358`). A shield on the back adds +10 (`:424-426`). | Forwarded unchanged. |
| **Armour formula** | Soak, then exponential reduction (§2) [W] | `x = M×50/(50+A)`, `raw = b·x + (1−b)·max(0, x−k·A)` (§2) | Forwarded. Material absorption is added later (see "DADG absorption" below). |
| **Location** | Head ×1.2, ranged head ×1.75 extra, calf/thigh ×0.9 (S1) [W] | Bone multiplier: head ×1.2, missile pierce on human head ×2.0, melee pierce ×1.25, legs ×0.8 (`SB/...ApplyDamageModel.cs:1093-1162`) | None |
| **Sneak / difficulty** | None known | Sneak `1+(0.5+0.002·Roguery)`, plus another +2.0 for Dagger and ThrowingKnife (C9). Difficulty: player ×0.25/0.5/1; player-party troops ×0.5/0.75/1 (`MB/BannerlordConfig.cs:542-550`; `CS/GameComponents/DefaultDifficultyModel.cs:7-15`) | None |
| **Rounding (1)** | `effective = D − round(reduced+S)` [W] | `inflicted = clamp(ceil(x), 0, 2000)` (`:440`) | None |
| **Post-armour perk phases** | None | Only if `InflictedDamage > 0`. `CalculateDamage` = IsDamageIgnored → Amplifications → Scaling → Reductions → General → `max(0,·)`, then `Round` (`MB/Mission.cs:5610-5615`; `MB/ComponentInterfaces/AgentApplyDamageModel.cs:8-19`) | All phases forwarded. |
| **DADG absorption** | n/a | n/a | In General, after `BaseModel`: `×(1 − absorption[material, blowType, weaponClass])` (`DI/:7209-7248`). It is skipped for mounts, non-humans, shield hits (blocked or on the back) and fall damage. Firearms get 0 (`DD/:5724-5739`). |
| **Shields** | Missile penetrates if `dmg > 30 + 3×shieldArmour` (`module.ini:83-87`) [L]. Shield skill reduces shield damage by 8% per level (`WB/skills.txt:28`) [L]. | Uses `BaseMagnitude` and the original damage type (C2). Type multipliers apply (§3.1 of bl-core), and the result also goes through `CalculateDamage` (C1). Missile penetrates if `shieldDmg > 30 + 3×shieldArmor` (`MB/Mission.cs:5045-5060`). The victim's HP is untouched (`:4707`). | Absorption is skipped on shield hits (`DI/:7222-7247`). |
| **HP loss** | n/a | `Health = max(0, Health − min(dmg, Health))` (`MB/Agent.cs:4866-4908`) | None |
| **Knockdown / stagger** | Knockdown `min(w×0.33,2)×min((raw−20)×0.5,10)×0.015`, capped at 30% (S2, not re-checked). Interrupt threshold 3.0 (`module.ini:57-60`) [L]. | Knockback, knockdown and dismount if `inflicted ≥ HealthLimit × max(0, res − pen)` (`:289-293`). Stagger and shrug-off are absolute: `dmg ≤ 5×perkFactor` and survives with ≥1 HP (`MB/...Helper.cs:16-24`; `SB/...:944-1004`). | Not patched; forwarded (sandbox corr. 12). Magnitude scalings lower the knockback inputs; absorption does not. |

---

## 2. Armour per damage type

### 2.1 Formulas

**Warband (S1) [W]. The constants are [L] (`module.ini:62-76`); their interpretation is unverified.**
```
soak_f   = A × soak[type]       soak:      cut 0.8 | pierce 0.65 | blunt 0.5
reduct_f = A × reduction[type]  reduction: cut 1.0 | pierce 0.5  | blunt 0.75
S = (rand×0.55+0.45)×soak_f ;  D = (rand×0.1+0.9)×raw
R = exp((rand×0.55+0.45)×reduct_f×0.014)
effective ≈ max(D−S, 0) / R
```
- Soak is "directly subtracted from damage". Reduction is "the percentage reduction" (`module.ini:66-68`).
- Weapon damage (25–40) and armour (0–60) are on the same scale, so soak can cancel a weak hit entirely.
- Tuidjy (S3) confirms that "armor acts anywhere between fully and 50% of its value". The linear form is a paraphrase.
- That blunt knocks the target unconscious instead of killing is a community claim (unverified).

**Bannerlord (`SB/SandboxStrikeMagnitudeModel.cs:233-278`, identical to `MB/DefaultStrikeMagnitudeModel.cs:33-56`):**
```
x   = M × 50/(50+A)
b   = cut 0.10 | pierce 0.25 | blunt 0.60     (floor share of x)
k   = cut 0.50 | pierce 0.33 | blunt 0.20     (flat subtraction per armour point)
raw = b·x + (1−b)·max(0, x − k·A)   × absorbedDamageRatio (1.0 for all Native monsters)
```
- There is no cut-to-blunt conversion. Blunt is forced only for:
  - an empty hand
  - a hit with another bone
  - an alternative attack
  - fall damage
  - a horse charge (`:168`)

**DADG.** The vanilla formula runs first. Then `× (1 − absorption)` (`dadg_combat_items.xml:8-67`):

| Material | Cut | Pierce | Blunt |
|---|---|---|---|
| Cloth | 0 | 0.03 | 0.03 |
| Padded | 0.05 | 0.02 | 0.10 |
| Mail | 0.15 | 0 | 0.11 |
| Brigandine | 0.25 | 0.03 | 0.10 |
| Plate | Default 0.40; OneHandedSword 0.88; TwoHandedSword 0.94; TwoHandedPolearm 0.52 | 0.18 | 0.16 |

- Firearms (WeaponClass 15, 24, 25, ammo included) → 0. Cannonballs are Boulder/Blunt and **are** absorbed. This corrects DESIGN.md §2.
- The material for each hit location is the strongest across Head, Body, Leg and Gloves. The cape is ignored (`DD/:5947-5958`).

**How the types rank.**
- Warband: cut is hit hardest by armour (soak 0.8, reduction 1.0). Pierce has the lowest reduction. Blunt has the lowest soak.
- Bannerlord: cut has the largest flat subtraction (0.5·A) and the smallest floor (10%). Blunt keeps a 60% floor.
- DADG makes the cut penalty much steeper against plate: up to 0.94 for a two-handed sword.

### 2.2 One shared worked example: a 30 cut sword

Common setup: body or chest hit, no perks, no STR term, skill multiplier ×1.0, difficulty 1.0.

**Caveat on "same damage".** In Warband, 30 is the item's weapon damage. In Bannerlord, M = 30 is the magnitude after the damage factor. For XML weapons, "M ≈ displayed damage × progressEffect" does not hold (C3). The comparison is therefore nominal.

**Warband** (S1 model, D uniform 27–30, WPF 100; analytic means from the warband layer) [W]:

| A | Soak S mean | 1/R mean | Range | Mean | P(0) |
|---|---|---|---|---|---|
| 10 | 0.725×8 = 5.8 | 0.904 | 16.5–24.8 | **20.5** | 0% |
| 30 | 17.4 | 0.739 | 2.0–15.9 | **8.2** = (28.5−17.4)×0.739 | 0% |
| 50 | 29.0 | 0.606 | 0–8.8 | **1.5** | ~52% |
| 55 (plate) | 31.9 | 0.577 | 0–7.2 | **~0.9** | ~64% |

**Bannerlord vanilla** (`raw = 0.1x + 0.9·max(0, x − 0.5A)`, then ceil; arithmetic from the bl-core layer):

| A | x = 30×50/(50+A) | x − 0.5A | raw | Inflicted |
|---|---|---|---|---|
| 10 | 25.0 | 20.0 | 2.5 + 18.0 = 20.5 | **21** |
| 30 | 18.75 | 3.75 | 1.875 + 3.375 = 5.25 | **6** |
| 50 | 15.0 | −10 → 0 | 1.5 + 0 = 1.5 | **2** |

**DADG on top** (vanilla inflicted × (1 − cut absorption), then `Round`). The material assigned to each armour value is illustrative only:

| A | Material (assumed) | Arithmetic | Damage |
|---|---|---|---|
| 10 | Cloth (0) | 21 × 1.0 | **21** |
| 30 | Padded (0.05) | 21→6 × 0.95 = 5.7 | **6** |
| 30 | Mail (0.15) | 6 × 0.85 = 5.1 | **5** |
| 50 | Mail (0.15) | 2 × 0.85 = 1.7 | **2** |
| 50 | Plate, 1H sword (0.88) | 2 × 0.12 = 0.24 | **0** (shrug-off) |

**DADG layer reference values** (M = 40, illustrative; `DI` worked examples, re-checked):

| Attack | Target | Vanilla | DADG |
|---|---|---|---|
| 1H cut | plate 66 | 2 | **0** |
| 1H cut | mail 40 | 5 | **4** |
| 1H cut | cloth 9 | 30 | **30** |
| Mace blunt | plate 66 | 12 | **10** |

**Other types in Bannerlord vanilla, M = 30** (bl-core §5):

| A | Pierce (arrow), chest | Pierce, head ×2 (assumes head armour = A, C17) | Blunt |
|---|---|---|---|
| 10 | **23** | 46 | **25** |
| 30 | **12** | 23 | **17** |
| 50 | **4** | 8 | **11** |

None of the inputs computes a Warband pierce or blunt example.

**Reading the example.**
- At low armour all three systems agree: about 21.
- At mid armour (30), Warband's mean is 8.2 and Bannerlord's is 6.
- At high armour, Warband still lets about 36–48% of hits through, with a low mean (1.5 at A = 50, 0.9 at A = 55). Bannerlord deals a fixed 2. DADG plate drops it to 0.

**Warband conclusion** [W, arithmetic supported]: armoured elites are tough mainly because of flat soak, and only secondarily because of HP.

---

## 3. Skills in damage

### Warband [L text, W formulas]
- **Power Strike:** +8% melee damage per point (`WB/skills.txt:37`).
- **Power Draw:** +14% per point, "up to four plus power-draw requirement of the bow" (`:35`). The formula `min(PD, diff+4)×14%` is an interpretation.
- **Power Throw:** +10% per point (`:36`).
- **Ironflesh:** +2 HP per point, maximum 10 (`:38`).
- **Weapon proficiency:** `×(WPF×0.01×0.15+0.85)` (not re-checked).
- **STR/5** is added flat (S1).
- The STR/3 cap on Power Strike, and whether the bonus applies before or after armour, are (unverified). In the S1 pipeline the multiplier sits before armour.
- **Example:** Power Strike 5 (×1.4, raw 42) vs A = 30 gives (39.9 − 17.4) × 0.739 ≈ **16.6**, about double the 8.2 (arithmetic confirmed).

### Bannerlord vanilla

**1. Linear skill term on magnitude, before armour** (`SB/SandboxAgentStatCalculateModel.cs:288-312`; `CS/SkillEffect.cs:43-46`). It applies to every `CharacterObject`, troops included.

| Skill | k | ×100 / ×200 / ×300 |
|---|---|---|
| OneHanded | 0.0015 | 1.15 / 1.30 / 1.45 |
| TwoHanded | 0.0016 | 1.16 / 1.32 / 1.48 |
| Polearm | 0.0007 | 1.07 / 1.14 / 1.21 |
| Bow | 0.0011 | 1.11 / 1.22 / 1.33 |
| Throwing | 0.0006 | 1.06 / 1.12 / 1.18 |
| Crossbow | no branch | 1.0 |
| Musket / Cartridge | `RelevantSkill = null` (`Core/WeaponComponentData.cs:139,202-247`) | 1.0 |

- **Effective skill** adds captain bonuses: WrappedHandles, StrongGrip and CleanThrust +30, on foot only. Phalanx is a party-leader perk, +30 on foot in shield wall (sandbox corr. 4).
- **Because the term sits before armour, it amplifies more against armour.**
  - OneHanded 100 → M = 34.5 vs A = 30: raw 8.06 → **9**, up from 6.
  - M = 30, A = 40, cut: raw 1.67 → 6.17 at ×1.45.

**2. Additive perks after armour** (Amplifications, `SB/...ApplyDamageModel.cs:40-461`), summed as `Base + Base×ΣFactors` (`CS/ExplainedNumber.cs:133`). Examples:
- DeadlyPurpose +5%
- Duelist +20%
- BladeMaster +10%
- Berserker +20%
- StrongBows +8%
- DeadAim +30% headshot

`GetPerkValue` returns false for non-heroes (`CS/CharacterObject.cs:668-674`). Troops get only captain and party perks.

**3. Epic perks:** +0.5% per raw skill point above 250 (melee) or 200 (ranged) (`DefaultCharacterDevelopmentModel.cs:71,73`). Whether these really grow "without a cap" depends on how far skills can rise (unverified).

**4. Swing speed skill** affects attack rate only, as far as managed code shows. Whether a faster animation changes progress or speed at impact is (unverified).

**5. Penetration perks** cut armour: Vandal 25%, ChinkInTheArmor 10%, Bodkin 10%, Puncture 10%, WeakSpot 30%, Crossbow.Piercer (`SB/SandboxStrikeMagnitudeModel.cs:280-358`).

### DADG
- **Melee:** unchanged; the full vanilla skill layer is kept.
- **Firearms:** no skill multiplier (Crossbow mapping, `DInf/:2046-2063`).
- They still get, as a consumable (sandbox corr. 1):
  - Riding.HorseArcher +10% when mounted, plus the captain's HorseArcher bonus
  - captain perks: HeadBasher, RecklessCharge and Pikeman +2% each on foot, Coaching +1%
  - the mounted penalty, scaled by Riding
- So gun damage is the same for a recruit and a hero only on foot and with no captain.

---

## 4. What this means for Ironflesh asymmetric HP

**Method.** Hits to kill = `ceil(HP / damage per hit)`, using the damage figures above. Chest or torso hits, no perks, difficulty 1.0. Representative HP values are 35 (recruit), 50, 90 (knight) and 130 (hero cap).

For Warband the "damage" is the mean, so its rows are mean-based estimates, not exact distributions [W].

| Weapon / target | Dmg/hit | 35 HP | 50 HP | 90 HP | 130 HP |
|---|---|---|---|---|---|
| BL 1H cut M30, A10 | 21 | 2 | 3 | 5 | 7 |
| BL 1H cut M30, A30 | 6 | 6 | 9 | 15 | 22 |
| BL 1H cut M30, A50 | 2 | 18 | 25 | 45 | 65 |
| WB 30-cut, A10 (mean) [W] | 20.5 | 2 | 3 | 5 | 7 |
| WB 30-cut, A30 (mean) [W] | 8.2 | 5 | 7 | 11 | 16 |
| WB 30-cut, A55 plate (mean) [W] | ~0.9 | ~39 | ~56 | ~100 | ~145 |
| BL arrow pierce M30, A10 | 23 | 2 | 3 | 4 | 6 |
| BL arrow pierce M30, A30 | 12 | 3 | 5 | 8 | 11 |
| BL arrow pierce M30, A50 | 4 | 9 | 13 | 23 | 33 |
| BL blunt M30, A10 | 25 | 2 | 2 | 4 | 6 |
| BL blunt M30, A30 | 17 | 3 | 3 | 6 | 8 |
| BL blunt M30, A50 | 11 | 4 | 5 | 9 | 12 |
| DADG 1H cut M40, mail 40 | 4 | 9 | 13 | 23 | 33 |
| DADG 1H cut M40, plate 66 | 0 | never (shrug-off) | never | never | never |
| DADG mace M40, plate 66 | 10 | 4 | 5 | 9 | 13 |
| DADG arquebus 135†, cloth 9 | 113 | 1 | 1 | 1 | 2 |
| DADG arquebus 135†, plate torso 66 | 42 | 1 | 2 | 3 | 4 |
| DADG arquebus 135†, head (sallet 44, ×2.0) | 122 | 1 | 1 | 1 | 2 |
| DADG falconet 200 blunt, plate 66 | 68 | 1 | 1 | 2 | 2 |
| DADG falconet 200 blunt, cloth 9 | 164 | 1 | 1 | 1 | 1 |

† Launcher plus ammo damage is (unverified). The falconet assumes a speed ratio of 1 (unverified).

The DADG layer says "two to three hits kill a 90-HP knight" with the arquebus against plate. The arithmetic gives 90/42 = 2.14, so 3 hits.

### Observations from the numbers

**1. Bannerlord matches Warband at low armour.** At A = 10, the 30-damage cut needs the same number of hits in both systems at every HP value. At mid armour Bannerlord does less per hit (6 vs 8.2 mean), so higher HP stretches fights further than in Warband.

**2. Against plate, HP hardly matters for swords.**
- Warband (mean ~0.9), vanilla A = 50 (2 per hit) and DADG plate (0) all make the sword ineffective.
- In DADG, a plated hero is immune to sword cuts on plated locations whatever the HP. Blunt weapons, polearms and guns are the counters.

**3. Guns are the main HP-relevant weapon under DADG.**
- At the muzzle a cloth target dies in one hit up to 113 HP. A 130-HP hero needs 2 body hits, or 2 headshots (122).
- Gun damage scales with neither skill nor DADG absorption. Raising hero HP from about 111 to about 130 therefore changes muzzle hits-to-kill from 1 to 2 against cloth, and from 3 to 4 against plate.

**4. Thresholds that scale with max HP** (`MB/MissionCombatMechanicsHelper.cs:289-293`).
- Knockback, knockdown and dismount fire when `inflicted ≥ HealthLimit × max(0, res − pen)`.
- Example for a blow that can knock back, with penetration 0:
  - 35-HP recruit, Athletics 20: 0.17 × 35 = 5.95, so 6 damage knocks back.
  - 90-HP knight, Athletics 100: needs 22.5.
- Higher Ironflesh HP therefore makes knockback and knockdown rarer for that agent. Knockback eligibility is also restricted: body parts 0–6 only, thrusts from weapons with flag 64 or blow flag 0x80 for melee, and consumables by default (`SB/...ApplyDamageModel.cs:780-890`).
- The axe-stuck reaction also scales with HP: `dmg < HealthLimit × 0.5` (`:127`).
- The critical-blow sound uses `Monster.HitPoints × 4` and is cosmetic (`MB/Agent.cs:4872`).
- That Warband needs no extra code for the same effect is (unverified).

**5. Thresholds that do not scale with HP.**
- Stagger and shrug-off: `dmg ≤ 5 × perkFactor` and `Health − dmg ≥ 1`.
- Warband's interrupt threshold is 3.0 (`module.ini:57-60`) [L].
- With DADG plate, sword cuts land at 0–1, so plated targets shrug them off at any HP.

**6. Difficulty acts as an HP multiplier for the player's side.**
- Player: ×4 / ×2 / ×1. Player-party troops: ×2 / ×1.33 / ×1 (sandbox corr. 6).
- The reduced damage is also what the 5-damage stagger check sees.
- It applies on top of whatever HP Ironflesh assigns.
- The first-run player option may default to 0.25 damage (`:245`). Whether saved settings override that is (unverified).

**7. Skill vs HP growth.**
- Bannerlord's melee skill term (up to ×1.45–1.48 at 300) and the epic perks raise a hero's damage output.
- Warband's Power Strike (+8% per point) and STR/5 grew with level as well.
- Firearms grow with neither.

### Points that might need retuning or a guard in Ironflesh (factual hooks only)

- **Shield guard.** Any Ironflesh hook in the `CalculateDamage` chain also sees shield damage (C1). It needs the same guard DADG uses: `AttackBlockedWithShield` / `CollidedWithShieldOnBack` (`DI/:7222-7247`).
- **Thresholds scaled by max HP.** Knockback, knockdown, dismount and axe-stuck all scale with `HealthLimit`. Higher HP for elites and heroes reduces these effects relative to vanilla.
- **Gun hits-to-kill vs `HeroCap`.** For heroes, gun hits-to-kill is decided mostly by where the HP value falls relative to 113, 122 and 42 multiples. These are the cloth muzzle, head and plate figures.
- **Plate and sword cuts.** DADG plate makes sword cuts 0 whatever the HP, so HP tuning cannot rebalance that matchup.

---

## 5. Open and unverified points

### Warband
- Every formula comes from community reconstructions (S1, S3 re-fetched; S2, S4, S5 not re-fetched), not engine code.
- `speed_bonus` is undefined, and the S1 base form contradicts the exponent comment in `module.ini:89-90`.
- STR bonus: 1/5 in S1, "1/5 or 1/6" in S3. The Power Strike STR/3 cap, and whether it applies before or after armour, are unverified.
- The 2H/polearm penalty nesting differs between S1 Python and PHP.
- The couched-lance and horse-charge formulas, and `lance_pike_effect_speed` (3.0), are unknown.
- The back-shield +10 and the extra-penetration terms were not re-checked.
- Blunt knocking the target unconscious instead of killing is a community claim.
- The knockdown formula (S2) was not re-checked.
- The "Bonus against shields = +100%" claim (S2) is unverified.
- The item record column order is unverified.
- The farmer's 42 HP fitting "35 + STR" relies on `docs/DESIGN.md` §3, which was not re-checked.

### Bannerlord vanilla
- Whether `MissileTotalDamage` = ammo + launcher damage, and how air drag is applied (native code).
- Whether native code uses the modified swing and thrust damage in `WeaponStatsData` (C4).
- Where `MeleeWeaponDamageMultiplierBonus`, `ThrowingWeaponDamageMultiplierBonus` and `ArmorPenetrationMultiplierBow/Crossbow` are set. Nothing in managed code writes them, so they are probably 0 (unverified). `DamageMultiplierBonus` is set to 0 (`:864`).
- Where shield HP is decremented (`Agent.OnShieldDamaged`, `MB/Agent.cs:1555`, not traced).
- Whether passive hits (couched lance, braced spear) take the non-tip ×0.15.
- Whether `SkillHelper.AddToStat` maps `AddFactor` to `ExplainedNumber.AddFactor`. This affects the C9 sneak value.
- Whether a faster swing animation changes progress or speed at impact.
- The values of the missile reduction perks (SkirmishPhaseMaster, Skirmisher, CounterFire, banners) were not extracted.
- Whether saved settings override the first-run player difficulty default.
- Whether epic perks grow without a cap past the learning limit.

### DADG
- That `BaseModel` actually chains onto Sandbox's model at runtime.
- A possible double non-tip penalty: DADG scaling plus vanilla ×0.15 (sandbox corr. 16). This conflicts with the dadg layer's reading that the net factor equals the multiplier. Not checked in game.
- The resulting damage of crafted DADG weapons such as `castillon_b`.
- Whether a cape adds to torso armour.
- The cannonball speed ratio, any damage bonus, and how `AffectsArea` damage is handled.
- How `dadg_combat_parameters.xml` gets loaded, if at all.
- The firearm launcher-plus-ammo totals (135, 120, 150).
- Per DESIGN §2, firearms have absorption 0. This was confirmed in the dadg layer (`DD/:5724-5739`) but not re-checked by bl-core.

### Section 4 tables
- All hits-to-kill counts are arithmetic on the layer figures, with illustrative magnitudes (M = 30, M = 40).
- The material assignments in §2.2's DADG rows are assumptions.
- The Warband rows use mean damage [W].
- Nothing was measured in game.