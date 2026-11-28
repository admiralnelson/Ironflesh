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
    // Defaults; Module/ironflesh.json may override the points and add a per-slider offset (DESIGN §4.4.7).
    public const float BodyHeightPts = 12f, BodyBuildPts = 10f, BodyWeightPts = 0f;
    /// <summary>The average slider value; also the height used for an unknown key (KeyPart8 == 0).</summary>
    public const float BodyNeutral = 0.5f;
    // Valid ranges of the ironflesh.json values; out-of-range values are clamped and logged.
    public const float BodyOffsetMin = -1f, BodyOffsetMax = 1f, BodyPointsMin = 0f, BodyPointsMax = 50f;
    // Optional gender normalisation of height, off by default (DESIGN §4.4.2). The medians are the vanilla key
    // medians (30 of 63 for 199 men and 198 women); DADG men read lower (unverified, decide from the body log).
    public const bool NormaliseHeightByGender = false;
    public const float HeightMedianMale = 30f / 63f, HeightMedianFemale = 30f / 63f;
    /// <summary>How many heroes get a "native vs managed height" log line per session (DESIGN §4.4.6 #1).</summary>
    public const int HeightLogSample = 40;
    /// <summary>Tolerance of the body-lock round-trip check, in 0..1 slider units (a 6-bit step is 1/63).</summary>
    public const float BodyLockTolerance = 0.02f;

    /// <summary>
    /// The active body settings: the defaults above, replaced once at OnSubModuleLoad by IronfleshConfig from
    /// Module/ironflesh.json. Read at evaluation time on the stored raw snapshots, so a changed file applies after a
    /// game restart without a new snapshot.
    /// </summary>
    public static BodyConfig Body = BodyConfig.Default;

    // ---- Honour rule: battle difficulty D (DESIGN §4.3.2; evaluated by BattleRule below) ----
    // D = min(DCap, (E0 + s) / (F0 + s)), the vanilla StrengthRatio shape (MapEventSide.cs:341-367).
    // DMin is the vanilla "Easy victory" line (PlayerBattleEndedLogEntry.cs:215). MinEnemyStrength 3 is about 5
    // looters. All thresholds are unverified tuning (DESIGN §4.3.8 #2).
    public const float StrengthSmoothing = 10f, DCap = 10f;
    public const float DMin = 0.5f, MinEnemyStrength = 3f, MinCasualtyStrength = 0f;
    // Hard sieges count even below DMin: long (siege clock) or gruesome (own assault casualties vs own F0).
    public const float SiegeLongDays = 7f, SiegeGruesomeFrac = 0.25f;
    // Underdog weight: prepared, off in v1 (1.0). The option is 1.5 above D 1.5, the vanilla "Great odds" line
    // (PlayerBattleEndedLogEntry.cs:214). Mutable for a later settings page.
    public static float GreatOddsWeight = 1.0f;
    public const float GreatOddsThreshold = 1.5f;
    // Difficulty labels (Warband's six "tactical advantage" strings, our cut-offs; unverified tuning).
    // Band i is the first cut with D >= LabelCuts[i]; below the last cut is "Greatly favored".
    public static readonly float[] LabelCuts = { 2.0f, 1.33f, 1.1f, 0.9f, 0.5f };
    public static readonly string[] LabelNames =
        { "Outnumbered", "Major disadvantage", "Slight disadvantage", "Balanced", "Fair advantage", "Greatly favored" };

    // ---- Battle-count seeding (DESIGN §4.3.5) ----
    // battles0 = round(occ × min(SeedMaxBattles, SeedPerYear × max(0, Age − SeedAgeStart))).
    public const float SeedPerYear = 3f, SeedAgeStart = 18f, SeedMaxBattles = 150f,
                       SeedOccLord = 1.0f, SeedOccWanderer = 0.5f, SeedDiscount = 1.0f;
    // Existing save without Ironflesh data: the main hero's statistics seed falls back to the age seed when the
    // statistics show no battle but the player is clearly not new (clan tier > 0 or level > 5; unverified).
    public const int SeedVeteranMinClanTier = 1, SeedVeteranMinLevel = 6;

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

    /// <summary>Body term of DESIGN §4.4.2 from snapshotted 0..1 values with the default settings.</summary>
    public static float BodyTerm(float height01, float build01, float weight01)
        => BodyTerm(height01, build01, weight01, BodyConfig.Default, isFemale: false);

    /// <summary>
    /// Body term of DESIGN §4.4.2 with the ironflesh.json settings (§4.4.7): each raw snapshot is optionally
    /// normalised (height only), then shifted by its offset and clamped to 0..1, then weighted around 0.5:
    /// <c>points × (clamp(slider + offset, 0, 1) − 0.5)</c>, summed over height, build and weight.
    /// </summary>
    public static float BodyTerm(float height01, float build01, float weight01, in BodyConfig c, bool isFemale)
    {
        float h = SanitiseSlider(height01);
        if (c.NormaliseHeightByGender)
            h = NormaliseHeight(h, isFemale ? HeightMedianFemale : HeightMedianMale);
        return c.HeightPoints * (ApplyOffset(h, c.HeightOffset) - BodyNeutral)
               + c.BuildPoints * (ApplyOffset(build01, c.BuildOffset) - BodyNeutral)
               + c.WeightPoints * (ApplyOffset(weight01, c.WeightOffset) - BodyNeutral);
    }

    /// <summary>The effective slider: clamp(slider + offset, 0, 1). A NaN slider counts as average.</summary>
    public static float ApplyOffset(float slider01, float offset)
        => MathF.Clamp(SanitiseSlider(slider01) + (float.IsNaN(offset) ? 0f : offset), 0f, 1f);

    /// <summary>A raw slider value clamped to 0..1; NaN or infinity reads as average (0.5).</summary>
    public static float SanitiseSlider(float v)
        => float.IsNaN(v) || float.IsInfinity(v) ? BodyNeutral : MathF.Clamp(v, 0f, 1f);

    /// <summary>Optional gender normalisation (DESIGN §4.4.2): clamp(0.5 + (h − median), 0, 1).</summary>
    public static float NormaliseHeight(float height01, float median)
        => MathF.Clamp(BodyNeutral + (height01 - median), 0f, 1f);

    /// <summary>
    /// Managed height decode (DESIGN §4.4.1): ((KeyPart8 &gt;&gt; 19) &amp; 63) / 63, the bits the private
    /// BodyProperties.ClampHeightMultiplierFaceKey reads (Core/BodyProperties.cs:175-186). A zero KeyPart8 means an
    /// unknown key and reads as 0.5. Agreement with the native HeightMultiplier is unverified; both are logged.
    /// </summary>
    public static float ManagedHeight01(ulong keyPart8)
        => keyPart8 == 0UL ? BodyNeutral : ((keyPart8 >> 19) & 63UL) / 63f;

    /// <summary>
    /// Body lock (DESIGN §4.4.4 #4): true when the height or any body deform key (<paramref name="isBody"/>) differs
    /// by more than BodyLockTolerance between two decoded keys. Keys beyond either array count as body keys that
    /// cannot be compared, so a length mismatch reads as "differs".
    /// </summary>
    public static bool BodyKeysDiffer(float heightA, float heightB, float[] keysA, float[] keysB, bool[] isBody)
    {
        if (Math.Abs(heightA - heightB) > BodyLockTolerance)
            return true;
        for (int i = 0; i < isBody.Length; i++)
        {
            if (!isBody[i])
                continue;
            if (i >= keysA.Length || i >= keysB.Length)
                return true;
            if (Math.Abs(keysA[i] - keysB[i]) > BodyLockTolerance)
                return true;
        }
        return false;
    }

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

    /// <summary>Credit weight of a counted battle (DESIGN §4.3.2): GreatOddsWeight above GreatOddsThreshold, else 1.</summary>
    public static float CreditWeight(float d) => d > GreatOddsThreshold ? GreatOddsWeight : 1f;

    /// <summary>Label band of a difficulty: 0 = Outnumbered .. 5 = Greatly favored (DESIGN §4.3.2 labels).</summary>
    public static int DifficultyBand(float d)
    {
        for (int i = 0; i < LabelCuts.Length; i++)
            if (d >= LabelCuts[i])
                return i;
        return LabelCuts.Length;
    }

    /// <summary>English label of a difficulty (LabelNames). The behaviour localises it through TextObject.</summary>
    public static string DifficultyLabel(float d) => LabelNames[DifficultyBand(d)];

    /// <summary>Occupation factor of the age seed: lords 1.0, wanderers 0.5, everyone else 0.</summary>
    public static float SeedOccupation(bool isLord, bool isWanderer)
        => isLord ? SeedOccLord : isWanderer ? SeedOccWanderer : 0f;

    /// <summary>
    /// Age seed of the battle counter (DESIGN §4.3.5). Rounded with MathF.Round (half to even, MathF.cs:154-157).
    /// </summary>
    public static int AgeSeed(float age, float occupation)
        => MathF.Round(occupation * Math.Min(SeedMaxBattles, SeedPerYear * Math.Max(0f, age - SeedAgeStart)));

    /// <summary>"The player is clearly not new": clan tier > 0 or level > 5 (thresholds unverified).</summary>
    public static bool PlayerLooksVeteran(int clanTier, int level)
        => clanTier >= SeedVeteranMinClanTier || level >= SeedVeteranMinLevel;

    /// <summary>
    /// Statistics seed (DESIGN §4.3.5): floor(SeedDiscount × max(0, won + lost − villagesRaided)). Completed raids
    /// count in both won and villagesRaided, so subtracting them removes them.
    /// </summary>
    public static int StatisticsSeed(int won, int lost, int villagesRaided)
        => (int)Math.Floor(SeedDiscount * Math.Max(0, won + lost - villagesRaided));

    /// <summary>
    /// The main hero's seed on an existing save (DESIGN §4.3.5): the statistics seed; the age seed as a lord when the
    /// statistics are unavailable, or show no battle while the player looks like a veteran.
    /// </summary>
    public static int MainHeroSeed(bool statisticsAvailable, int won, int lost, int villagesRaided,
        bool looksVeteran, float age)
    {
        if (!statisticsAvailable || (won + lost == 0 && looksVeteran))
            return AgeSeed(age, SeedOccLord);
        return StatisticsSeed(won, lost, villagesRaided);
    }

    /// <summary>Vanilla power of one healthy regular troop of the given tier.</summary>
    public static float TroopPower(int tier) => (float)((PowerTierA + tier) * (PowerTierB + tier)) * PowerScale;

    /// <summary>Vanilla power of one healthy hero of the given level.</summary>
    public static float HeroPower(int level) => TroopPower(level / HeroLevelsPerTier + 1) * HeroPowerMul;
}

/// <summary>
/// Body settings (DESIGN §4.4.7), read from Module/ironflesh.json by IronfleshConfig. The offsets shift a slider
/// before the term (effective = clamp(slider + offset, 0, 1)); the points are the HP for the full 0..1 slider range
/// (±points/2 around the average). <see cref="Default"/> comes from the AsymHp constants.
/// </summary>
internal readonly record struct BodyConfig(
    float HeightOffset, float BuildOffset, float WeightOffset,
    float HeightPoints, float BuildPoints, float WeightPoints,
    bool NormaliseHeightByGender)
{
    public static BodyConfig Default => new(0f, 0f, 0f,
        AsymHp.BodyHeightPts, AsymHp.BodyBuildPts, AsymHp.BodyWeightPts, AsymHp.NormaliseHeightByGender);
}

/// <summary>Why a side's battle did or did not count (DESIGN §4.3.2 rule; reasons as in §4.3.3).</summary>
internal enum BattleVerdict
{
    Counted,
    Raid,        // rule 1: the raid attacker side
    Errand,      // rule 1: forcing volunteers or supplies, both sides
    NoWinner,    // rule 2
    NoFighting,  // rule 3
    TooSmall,    // rule 4: E0 < MinEnemyStrength
    TooEasy,     // rule 5: D < DMin and not a hard siege
    NotInBattle, // display only: the side counted, but the main hero had no mission agent in this MapEvent
}

/// <summary>
/// Everything the honour rule needs about one side of one MapEvent, as primitives, so the rule runs offline.
/// IronfleshVeteranBehavior builds it from the MapEvent at its end (or at its start for the difficulty line).
/// </summary>
internal readonly record struct BattleFacts
{
    public bool IsRaid { get; init; }
    public bool IsAttacker { get; init; }
    /// <summary>Forcing volunteers or forcing supplies.</summary>
    public bool IsErrand { get; init; }
    public bool HasWinner { get; init; }
    public bool IsSiegeAssault { get; init; }
    /// <summary>AttackerSide.CasualtyStrength + DefenderSide.CasualtyStrength.</summary>
    public float TotalCasualtyStrength { get; init; }
    public float OwnCasualtyStrength { get; init; }
    /// <summary>False when the initial strengths were not captured (the event was loaded mid-battle).</summary>
    public bool HasInitial { get; init; }
    /// <summary>F0: the summed strength every party of this side brought when it joined.</summary>
    public float OwnInitial { get; init; }
    /// <summary>E0: the same for the enemy side.</summary>
    public float EnemyInitial { get; init; }
    /// <summary>The side's saved vanilla StrengthRatio; D falls back to it only when HasInitial is false.</summary>
    public float FallbackRatio { get; init; }
    /// <summary>Days since the siege started, or negative when no siege is attached.</summary>
    public float SiegeDays { get; init; }
}

/// <summary>Result of <see cref="BattleRule.Evaluate"/>. Weight is the credit (0 when not counted).</summary>
internal readonly record struct BattleOutcome(BattleVerdict Verdict, float D, bool HardSiege, float Weight)
{
    public bool Counted => Verdict == BattleVerdict.Counted;
}

/// <summary>The honour rule of DESIGN §4.3.2 as a pure function of <see cref="BattleFacts"/>.</summary>
internal static class BattleRule
{
    /// <summary>Battle difficulty: D from F0/E0, or the capped StrengthRatio as the loaded-mid-battle fallback.</summary>
    public static float D(in BattleFacts f)
        => f.HasInitial ? AsymHp.Difficulty(f.EnemyInitial, f.OwnInitial) : Math.Min(AsymHp.DCap, f.FallbackRatio);

    /// <summary>
    /// A hard siege assault (DESIGN §4.3.2 "Sieges"): long (SiegeDays ≥ SiegeLongDays), or gruesome (own casualty
    /// strength ≥ SiegeGruesomeFrac × own F0, which needs F0).
    /// </summary>
    public static bool IsHardSiege(in BattleFacts f)
    {
        if (!f.IsSiegeAssault)
            return false;
        if (f.SiegeDays >= AsymHp.SiegeLongDays)
            return true;
        return f.HasInitial && f.OwnInitial > 0f && f.OwnCasualtyStrength >= AsymHp.SiegeGruesomeFrac * f.OwnInitial;
    }

    /// <summary>
    /// Evaluates rules 1-5 in order; a siege assault side that fails only rule 5 still counts when the siege was
    /// hard. With <paramref name="initialOnly"/> only what the initial strengths already decide is checked (raid,
    /// errand, too small, too easy): rules 2-3 are skipped, and a siege assault below DMin is reported as Counted
    /// because it may still turn out hard.
    /// </summary>
    public static BattleOutcome Evaluate(in BattleFacts f, bool initialOnly = false)
    {
        float d = D(f);
        if (f.IsRaid && f.IsAttacker)
            return new BattleOutcome(BattleVerdict.Raid, d, false, 0f);
        if (f.IsErrand)
            return new BattleOutcome(BattleVerdict.Errand, d, false, 0f);
        if (!initialOnly)
        {
            if (!f.HasWinner)
                return new BattleOutcome(BattleVerdict.NoWinner, d, false, 0f);
            if (f.TotalCasualtyStrength <= AsymHp.MinCasualtyStrength)
                return new BattleOutcome(BattleVerdict.NoFighting, d, false, 0f);
        }
        if (f.HasInitial && f.EnemyInitial < AsymHp.MinEnemyStrength)
            return new BattleOutcome(BattleVerdict.TooSmall, d, false, 0f);
        if (d >= AsymHp.DMin)
            return new BattleOutcome(BattleVerdict.Counted, d, false, AsymHp.CreditWeight(d));
        if (f.IsSiegeAssault && (initialOnly || IsHardSiege(f)))
            return new BattleOutcome(BattleVerdict.Counted, d, !initialOnly, AsymHp.CreditWeight(d));
        return new BattleOutcome(BattleVerdict.TooEasy, d, false, 0f);
    }

    /// <summary>English reason of a verdict, as listed in DESIGN §4.3.3 (the behaviour localises it).</summary>
    public static string Reason(BattleVerdict v) => v switch
    {
        BattleVerdict.Counted => "counted",
        BattleVerdict.Raid => "raid",
        BattleVerdict.Errand => "errand",
        BattleVerdict.NoWinner => "no winner",
        BattleVerdict.NoFighting => "no fighting",
        BattleVerdict.TooSmall => "too small",
        BattleVerdict.TooEasy => "too easy",
        BattleVerdict.NotInBattle => "not in the battle",
        _ => v.ToString(),
    };
}
