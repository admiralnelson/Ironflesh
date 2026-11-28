using TaleWorlds.Library;

namespace Ironflesh;

/// <summary>
/// Every HP formula and tuning constant in one place (AGENTS.md rule; DESIGN §4, §5.4).
/// This half holds the constants and the pure formulas: primitive inputs only, no game state, so they run offline
/// in <c>tests/Ironflesh.Tests</c> (TESTING §1.1). The adapters that read game objects are in AsymHp.Game.cs.
/// Values not yet checked in game are marked unverified in DESIGN.md.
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
    // TroopRoster caches _totalWoundedHeroes and only updates it on HP writes (TroopRoster.cs:632-636), but a
    // scaled limit also moves when max HP changes (DESIGN §5.2 row 2). So this stays false (the wounded limit is
    // forwarded to BaseModel, vanilla 20) until AsymHpCampaignBehavior has a working roster resync: it turns the
    // flag on at session launch, and ResetState turns it off at game start and end. Never set it true without
    // that resync.
    public static bool ScaledWoundedLimit = false;

    // ---- Veteran growth (DESIGN §4.3.1) ----
    public const double VetXpX0 = 20000.0, VetXpK = 1.48, VetBattlesB0 = 12.5, VetBattlesK = 2.15;

    // ---- Body shape (DESIGN §4.4.2): 12·(height01−0.5) + 10·(build01−0.5) [+ 0·(weight01−0.5)] ----
    public const float BodyHeightPts = 12f, BodyBuildPts = 10f, BodyWeightPts = 0f;

    // ---- Honour rule: battle difficulty D (DESIGN §4.3.2) ----
    // D = min(DCap, (E0 + s) / (F0 + s)), the vanilla StrengthRatio shape (MapEventSide.cs:341-367).
    // DMin, MinEnemyStrength and MinCasualtyStrength come with BattleRule (PLAN step 5).
    public const float StrengthSmoothing = 10f, DCap = 10f;

    // ---- Vanilla troop power, mirrored for logs and tests (DefaultMilitaryPowerModel.GetDefaultTroopPower) ----
    // (2+t)(10+t)·0.02 with t = Tier for troops, t = Level/4 + 1 (integer division) for heroes, heroes ×1.5.
    public const int PowerTierA = 2, PowerTierB = 10, HeroLevelsPerTier = 4;
    public const float PowerScale = 0.02f, HeroPowerMul = 1.5f;

    /// <summary>"TroopHP" of DESIGN §4.1, before the game rounds it (CharacterObject.MaxHitPoints → MathF.Round).</summary>
    public static float TroopCore(int level, int bestMelee)
        => MathF.Clamp(TroopBase + TroopPerLevel * level + bestMelee / TroopMeleeDiv, TroopMin, TroopMax);

    /// <summary>
    /// Hero constitution before perks and veteran terms (DESIGN §4.2). Never below the troop formula for the
    /// same level and skills, so lords are never weaker than their troops. <paramref name="social"/> is added only
    /// when <paramref name="presence"/> is true.
    /// </summary>
    public static float HeroCore(int level, int vigor, int endurance, int bestMelee, int leadership, float body,
        int social, bool presence)
    {
        float skill = MeleeShare * bestMelee + LeadershipShare * leadership;
        float v = HeroBase
                  + HeroVigorMul * vigor
                  + endurance
                  + skill / HeroSkillDiv
                  + body;
        if (presence)
            v += social;
        return Math.Max(v, TroopCore(level, bestMelee));
    }

    /// <summary>
    /// The hero's share of the vanilla perk total (DESIGN §4.2): the MightyBlow share is removed, the rest is
    /// clamped at 0 (a non-vanilla base model may never have added MightyBlow) and scaled by HeroPerkScale.
    /// </summary>
    public static float HeroPerkShare(float vanillaPerkTotal, float mightyBlowShare)
        => Math.Max(0f, vanillaPerkTotal - mightyBlowShare) * HeroPerkScale;

    public static float VeteranXp(int totalXp)
        => (float)(VetXpK * Math.Log(1.0 + Math.Max(0, totalXp) / VetXpX0, 2.0));

    public static float VeteranBattles(int battles)
        => (float)(VetBattlesK * Math.Log(1.0 + Math.Max(0, battles) / VetBattlesB0, 2.0));

    /// <summary>Body term of DESIGN §4.4.2 from snapshotted 0..1 values; 0 for an average body.</summary>
    public static float BodyTerm(float height01, float build01, float weight01)
        => BodyHeightPts * (height01 - 0.5f) + BodyBuildPts * (build01 - 0.5f) + BodyWeightPts * (weight01 - 0.5f);

    /// <summary>
    /// Campaign troop agent max HP with the Sandbox party-leader perk bonus scaled by base/100 (DESIGN §4.1, §5.2
    /// row 3). <paramref name="healthLimit"/> is the agent's HealthLimit after
    /// SandboxAgentStatCalculateModel.InitializeAgentStats: <paramref name="baseHp"/> plus a flat bonus that was
    /// sized for a 100-HP troop (SandboxAgentStatCalculateModel.cs:600-675). A limit at or below the base (no
    /// bonus) is returned unchanged.
    /// </summary>
    public static float ScalePartyPerkBonus(float baseHp, float healthLimit)
        => healthLimit <= baseHp ? healthLimit : baseHp + (healthLimit - baseHp) * baseHp / VanillaBaseHp;

    /// <summary>Scaled wounded limit (DESIGN §5.2 row 2): WoundedFrac of max HP, at least 1.</summary>
    public static int WoundedLimit(int maxHp) => Math.Max(1, MathF.Round(WoundedFrac * maxHp));

    /// <summary>Battle difficulty D for a side with initial strength f0 against enemy strength e0 (DESIGN §4.3.2).</summary>
    public static float Difficulty(float e0, float f0)
        => Math.Min(DCap, (e0 + StrengthSmoothing) / (f0 + StrengthSmoothing));

    /// <summary>Vanilla power of one healthy regular troop of the given tier.</summary>
    public static float TroopPower(int tier) => (float)((PowerTierA + tier) * (PowerTierB + tier)) * PowerScale;

    /// <summary>Vanilla power of one healthy hero of the given level.</summary>
    public static float HeroPower(int level) => TroopPower(level / HeroLevelsPerTier + 1) * HeroPowerMul;
}
