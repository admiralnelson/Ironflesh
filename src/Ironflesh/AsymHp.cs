using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace Ironflesh;

/// <summary>
/// Every HP formula and tuning constant in one place (AGENTS.md rule; DESIGN §4, §5.4).
/// Pure functions of game state: no caching, no side effects. Values not yet checked in game are marked
/// unverified in DESIGN.md.
/// </summary>
internal static partial class AsymHp
{
    // ---- Troops (DESIGN §4.1): clamp(36 + 0.6·Level + bestMelee/8, 35, 90) ----
    public const float TroopBase = 36f, TroopPerLevel = 0.6f, TroopMeleeDiv = 8f, TroopMin = 35f, TroopMax = 90f;

    // ---- Heroes (DESIGN §4.2): 35 + 3·Vigor + Endurance + Skill/15 + Body, floored at TroopCore; no cap ----
    public const float HeroBase = 35f, HeroVigorMul = 3f, HeroSkillDiv = 15f, HeroPerkScale = 0.5f;
    public const float MeleeShare = 0.8f, LeadershipShare = 0.2f;
    public static bool PresenceEnabled = false;   // optional Social "Presence" term, off by default (DESIGN §3)

    // ---- Vanilla perk total (DESIGN §4.2) ----
    // Vanilla max HP is ExplainedNumber(100) plus perks (CS/GameComponents/DefaultCharacterStatsModel.cs:28).
    // ExplainedNumber.Add raises BaseNumber itself (ExplainedNumber.cs:202), so the perk total must be read as
    // ResultNumber - 100, not ResultNumber - BaseNumber (which is always 0 for flat perks).
    public const float VanillaBaseHp = 100f;

    // ---- Wounded threshold (DESIGN §5.2 row 2): 20% of max instead of a flat 20 ----
    public const float WoundedFrac = 0.2f;
    // Off until the party wounded-hero cache is kept in sync (DESIGN §5.2 row 2, review 2026-11-28): TroopRoster
    // caches _totalWoundedHeroes and only updates it on HP writes (TroopRoster.cs:632-636), but a scaled limit
    // also moves when max HP changes. While false, the wounded limit is forwarded to BaseModel (vanilla 20).
    public static bool ScaledWoundedLimit = false;

    // ---- Veteran growth (DESIGN §4.3.1) ----
    public const double VetXpX0 = 20000.0, VetXpK = 1.48, VetBattlesB0 = 12.5, VetBattlesK = 2.15;

    // ---- Body shape (DESIGN §4.4.2): 12·(height01−0.5) + 10·(build01−0.5) ----
    public const float BodyHeightPts = 12f, BodyBuildPts = 10f, BodyWeightPts = 0f;

    // Providers run inside MaxHitpoints, which runs inside the Hero.HitPoints setter (Hero.cs:389-392). They must
    // be a pure dictionary lookup: never read HitPoints, MaxHitPoints, IsWounded or WoundedHealthLimit, and never
    // write HitPoints, or they recurse. They are reset in IronfleshSubModule.OnGameStart/OnGameEnd so a provider
    // from a previous campaign never answers for a newly loaded one.

    /// <summary>Battle counter for a hero (DESIGN §4.3). Set by the Veteran behaviour (PLAN step 5).</summary>
    internal static Func<Hero, int>? BattleCountProvider = null;

    /// <summary>Snapshotted body term for a hero (DESIGN §4.4). Set by the body behaviour (PLAN step 6).</summary>
    internal static Func<Hero, float>? BodyTermProvider = null;

    internal static void ResetProviders()
    {
        BattleCountProvider = null;
        BodyTermProvider = null;
    }

    public static int BestMelee(BasicCharacterObject c)
        => Math.Max(c.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded),
                    c.GetSkillValue(DefaultSkills.Polearm)));

    /// <summary>
    /// "TroopHP" of DESIGN §4.1. Uses only the BasicCharacterObject API, so custom battle can call it too.
    /// </summary>
    public static float TroopCore(BasicCharacterObject c)
        => MathF.Clamp(TroopBase + TroopPerLevel * c.Level + BestMelee(c) / TroopMeleeDiv, TroopMin, TroopMax);

    /// <summary>
    /// Hero constitution before perks and veteran terms (DESIGN §4.2). Never below the troop formula for the
    /// same level and skills, so lords are never weaker than their troops.
    /// </summary>
    public static float HeroCore(Hero h)
    {
        CharacterObject c = h.CharacterObject;
        float skill = MeleeShare * BestMelee(c) + LeadershipShare * c.GetSkillValue(DefaultSkills.Leadership);
        float v = HeroBase
                  + HeroVigorMul * h.GetAttributeValue(DefaultCharacterAttributes.Vigor)
                  + h.GetAttributeValue(DefaultCharacterAttributes.Endurance)
                  + skill / HeroSkillDiv
                  + BodyTerm(h);
        if (PresenceEnabled)
            v += h.GetAttributeValue(DefaultCharacterAttributes.Social);
        return Math.Max(v, TroopCore(c));
    }

    public static float BodyTerm(Hero h) => BodyTermProvider?.Invoke(h) ?? 0f;

    public static float VeteranXp(int totalXp)
        => (float)(VetXpK * Math.Log(1.0 + Math.Max(0, totalXp) / VetXpX0, 2.0));

    public static float VeteranBattles(int battles)
        => (float)(VetBattlesK * Math.Log(1.0 + Math.Max(0, battles) / VetBattlesB0, 2.0));

    public static int BattleCount(Hero h) => BattleCountProvider?.Invoke(h) ?? 0;

    /// <summary>
    /// The Athletics MightyBlow epic-perk share of vanilla max HP, which Ironflesh removes because Athletics
    /// plays no part in HP (DESIGN §4.2). Computed with the same vanilla helper and arguments as
    /// DefaultCharacterStatsModel.MaxHitpoints (CS/GameComponents/DefaultCharacterStatsModel.cs:39), on a probe
    /// value. Exact because MightyBlow's secondary effect is a flat Add (DefaultPerks.cs:2113); a factor-type
    /// effect would scale with the real base instead of the probe.
    /// </summary>
    public static float MightyBlowShare(CharacterObject c)
    {
        var probe = new ExplainedNumber(VanillaBaseHp);
        PerkHelper.AddEpicPerkBonusForCharacter(DefaultPerks.Athletics.MightyBlow, c, DefaultSkills.Athletics,
            isPrimaryBonus: false, ref probe,
            Campaign.Current.Models.CharacterDevelopmentModel.MaxSkillRequiredForEpicPerkBonus);
        return probe.ResultNumber - VanillaBaseHp;
    }
}
