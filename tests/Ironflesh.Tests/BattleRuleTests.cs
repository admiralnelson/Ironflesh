using Xunit;

namespace Ironflesh.Tests;

/// <summary>The honour rule (BattleRule) and the difficulty labels: DESIGN §4.3.2 (TESTING §1.1).</summary>
[Collection(StaticStateCollection.Name)]   // one test changes GreatOddsWeight
public class BattleRuleTests
{
    // Reference powers (DESIGN §4.3.2): L1 hero 0.99, looter or recruit 0.66, tier 3 1.30.
    private const float Hero1 = 0.99f, Looter = 0.66f, Tier3 = 1.30f;

    /// <summary>A finished field battle with a winner and some casualties, seen from one side.</summary>
    private static BattleFacts Field(float f0, float e0, bool attacker = true) => new()
    {
        IsAttacker = attacker,
        HasWinner = true,
        TotalCasualtyStrength = 1f,
        HasInitial = true,
        OwnInitial = f0,
        EnemyInitial = e0,
        SiegeDays = -1f,
    };

    private static BattleFacts Siege(float f0, float e0, float siegeDays, float ownCasualties, bool attacker = true)
        => Field(f0, e0, attacker) with
        {
            IsSiegeAssault = true,
            SiegeDays = siegeDays,
            OwnCasualtyStrength = ownCasualties,
            TotalCasualtyStrength = ownCasualties + 1f,
        };

    // ---- DESIGN §4.3.2 worked examples ----

    [Theory]
    [InlineData(Hero1, 6 * Looter, 1.2702, "Slight disadvantage")]               // L1 player alone vs 6 looters
    [InlineData(Hero1, 20 * Looter, 2.1110, "Outnumbered")]                      // L1 player alone vs 20 looters
    [InlineData(Hero1 + 10 * Looter, 6 * Looter, 0.7936, "Fair advantage")]      // player + 10 recruits vs 6 looters
    [InlineData(Hero1 + 20 * Tier3, 20 * Looter, 0.6272, "Fair advantage")]      // player + 20 tier-3 vs 20 looters
    public void Worked_examples_that_count(float f0, float e0, double d, string label)
    {
        BattleOutcome o = BattleRule.Evaluate(Field(f0, e0));
        Assert.Equal(BattleVerdict.Counted, o.Verdict);
        Assert.True(o.Counted);
        Assert.InRange(o.D, d - 1e-3, d + 1e-3);
        Assert.Equal(label, AsymHp.DifficultyLabel(o.D));
        Assert.Equal(1f, o.Weight);
    }

    [Fact]
    public void One_looter_is_too_small_even_though_balanced()
    {
        BattleOutcome o = BattleRule.Evaluate(Field(Hero1, Looter));
        Assert.Equal(BattleVerdict.TooSmall, o.Verdict);
        Assert.InRange(o.D, 0.969, 0.971);
        Assert.Equal("Balanced", AsymHp.DifficultyLabel(o.D));
        Assert.Equal(0f, o.Weight);
    }

    [Theory]
    [InlineData(60 * Tier3, 10 * Looter, 0.1886)]    // 60 tier-3 men vs 10 looters
    [InlineData(200 * Tier3, 20 * Looter, 0.0859)]   // 200-troop tier-3 lord vs 20 looters
    [InlineData(500 * Tier3, 10 * Looter, 0.0252)]   // 500-man army vs 10 looters
    public void Big_parties_crushing_looters_are_too_easy(float f0, float e0, double d)
    {
        BattleOutcome o = BattleRule.Evaluate(Field(f0, e0));
        Assert.Equal(BattleVerdict.TooEasy, o.Verdict);
        Assert.InRange(o.D, d - 1e-3, d + 1e-3);
        Assert.Equal("Greatly favored", AsymHp.DifficultyLabel(o.D));
    }

    [Fact]
    public void Army_vs_outnumbered_lord_counts_for_the_lord_only()
    {
        float army = 600 * Tier3, lord = 100 * Tier3;
        Assert.Equal(BattleVerdict.TooEasy, BattleRule.Evaluate(Field(army, lord, attacker: true)).Verdict);
        BattleOutcome lordSide = BattleRule.Evaluate(Field(lord, army, attacker: false));
        Assert.Equal(BattleVerdict.Counted, lordSide.Verdict);
        Assert.InRange(lordSide.D, 5.642, 5.644);
    }

    [Fact]
    public void A_lost_battle_counts()
    {
        // The rule has no winner-side test: HasWinner only says the battle was decided.
        Assert.True(BattleRule.Evaluate(Field(Hero1, 6 * Looter, attacker: false)).Counted);
    }

    // ---- rule 1: raid attacker only, errands ----

    [Fact]
    public void Raid_attacker_is_excluded_and_defender_counts_at_one_to_one()
    {
        BattleFacts attacker = Field(5f, 5f, attacker: true) with { IsRaid = true };
        BattleFacts defender = Field(5f, 5f, attacker: false) with { IsRaid = true };
        Assert.Equal(BattleVerdict.Raid, BattleRule.Evaluate(attacker).Verdict);
        BattleOutcome d = BattleRule.Evaluate(defender);
        Assert.Equal(BattleVerdict.Counted, d.Verdict);
        Assert.Equal(1f, d.D);
    }

    [Fact]
    public void Raid_attacker_is_excluded_even_when_outnumbered()
        => Assert.Equal(BattleVerdict.Raid,
            BattleRule.Evaluate(Field(Hero1, 20 * Looter, attacker: true) with { IsRaid = true }).Verdict);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Errands_are_excluded_for_both_sides(bool attacker)
        => Assert.Equal(BattleVerdict.Errand,
            BattleRule.Evaluate(Field(5f, 5f, attacker) with { IsErrand = true }).Verdict);

    // ---- rules 2 and 3 ----

    [Fact]
    public void No_winner_is_not_counted()
        => Assert.Equal(BattleVerdict.NoWinner,
            BattleRule.Evaluate(Field(Hero1, 6 * Looter) with { HasWinner = false }).Verdict);

    [Fact]
    public void No_fighting_is_not_counted()
        => Assert.Equal(BattleVerdict.NoFighting,
            BattleRule.Evaluate(Field(Hero1, 6 * Looter) with { TotalCasualtyStrength = 0f }).Verdict);

    // ---- hard sieges ----

    [Fact]
    public void Long_siege_counts_despite_low_difficulty()
    {
        BattleOutcome o = BattleRule.Evaluate(Siege(400f, 100f, siegeDays: 7f, ownCasualties: 1f));
        Assert.True(o.D < AsymHp.DMin);
        Assert.Equal(BattleVerdict.Counted, o.Verdict);
        Assert.True(o.HardSiege);
    }

    [Fact]
    public void Gruesome_siege_counts_despite_low_difficulty()
    {
        BattleOutcome o = BattleRule.Evaluate(Siege(400f, 100f, siegeDays: 3f, ownCasualties: 100f));   // 25% of F0
        Assert.True(o.D < AsymHp.DMin);
        Assert.Equal(BattleVerdict.Counted, o.Verdict);
        Assert.True(o.HardSiege);
    }

    [Theory]
    [InlineData(3f, 99f)]    // short, under 25%
    [InlineData(-1f, 0f)]    // no siege attached, no losses
    public void Easy_siege_is_too_easy(float days, float casualties)
    {
        BattleOutcome o = BattleRule.Evaluate(Siege(400f, 100f, days, casualties));
        Assert.Equal(BattleVerdict.TooEasy, o.Verdict);
        Assert.False(o.HardSiege);
    }

    [Fact]
    public void Siege_above_DMin_counts_without_being_hard()
    {
        BattleOutcome o = BattleRule.Evaluate(Siege(100f, 100f, siegeDays: 1f, ownCasualties: 1f));
        Assert.True(o.Counted);
        Assert.False(o.HardSiege);
    }

    [Fact]
    public void Hard_siege_still_needs_rules_one_to_four()
    {
        Assert.Equal(BattleVerdict.NoWinner,
            BattleRule.Evaluate(Siege(400f, 100f, 30f, 200f) with { HasWinner = false }).Verdict);
        Assert.Equal(BattleVerdict.NoFighting,
            BattleRule.Evaluate(Siege(400f, 100f, 30f, 0f) with { TotalCasualtyStrength = 0f }).Verdict);
        Assert.Equal(BattleVerdict.TooSmall, BattleRule.Evaluate(Siege(400f, 2f, 30f, 200f)).Verdict);
        Assert.Equal(BattleVerdict.Errand,
            BattleRule.Evaluate(Siege(400f, 100f, 30f, 200f) with { IsErrand = true }).Verdict);
    }

    [Fact]
    public void Hard_siege_rule_applies_to_siege_assaults_only()
        => Assert.Equal(BattleVerdict.TooEasy,
            BattleRule.Evaluate(Field(400f, 100f) with { SiegeDays = 30f, OwnCasualtyStrength = 200f }).Verdict);

    // ---- start-of-battle check and fallback ----

    [Fact]
    public void Initial_only_skips_winner_and_casualty_rules()
    {
        BattleFacts atStart = Field(Hero1, 6 * Looter) with { HasWinner = false, TotalCasualtyStrength = 0f };
        Assert.True(BattleRule.Evaluate(atStart, initialOnly: true).Counted);
        Assert.Equal(BattleVerdict.TooEasy, BattleRule.Evaluate(Field(60 * Tier3, 10 * Looter), true).Verdict);
        Assert.Equal(BattleVerdict.TooSmall, BattleRule.Evaluate(Field(Hero1, Looter), true).Verdict);
    }

    [Fact]
    public void Initial_only_leaves_an_easy_looking_siege_open()
    {
        BattleOutcome o = BattleRule.Evaluate(Siege(400f, 100f, 0f, 0f), initialOnly: true);
        Assert.Equal(BattleVerdict.Counted, o.Verdict);
        Assert.False(o.HardSiege);
    }

    [Fact]
    public void Fallback_uses_the_capped_strength_ratio_and_skips_the_size_test()
    {
        var noInitial = new BattleFacts { HasWinner = true, TotalCasualtyStrength = 1f, FallbackRatio = 12f, SiegeDays = -1f };
        BattleOutcome o = BattleRule.Evaluate(noInitial);
        Assert.Equal(BattleVerdict.Counted, o.Verdict);
        Assert.Equal(AsymHp.DCap, o.D);
        Assert.Equal(BattleVerdict.TooEasy, BattleRule.Evaluate(noInitial with { FallbackRatio = 0.3f }).Verdict);
    }

    // ---- underdog weight ----

    [Fact]
    public void Underdog_weight_is_off_by_default()
    {
        Assert.Equal(1.0f, AsymHp.GreatOddsWeight);
        BattleOutcome o = BattleRule.Evaluate(Field(Hero1, 20 * Looter));   // D 2.1
        Assert.True(o.D > AsymHp.GreatOddsThreshold);
        Assert.Equal(1f, o.Weight);
    }

    [Fact]
    public void Underdog_weight_applies_only_above_the_threshold_when_on()
    {
        float saved = AsymHp.GreatOddsWeight;
        try
        {
            AsymHp.GreatOddsWeight = 1.5f;
            Assert.Equal(1.5f, BattleRule.Evaluate(Field(Hero1, 20 * Looter)).Weight);   // D 2.1
            Assert.Equal(1f, BattleRule.Evaluate(Field(Hero1, 6 * Looter)).Weight);      // D 1.27
            Assert.Equal(1f, AsymHp.CreditWeight(AsymHp.GreatOddsThreshold));             // strictly above
        }
        finally
        {
            AsymHp.GreatOddsWeight = saved;
        }
    }

    // ---- labels and reasons ----

    [Theory]
    [InlineData(10f, "Outnumbered")]
    [InlineData(2.0f, "Outnumbered")]
    [InlineData(1.99f, "Major disadvantage")]
    [InlineData(1.33f, "Major disadvantage")]
    [InlineData(1.32f, "Slight disadvantage")]
    [InlineData(1.1f, "Slight disadvantage")]
    [InlineData(1.09f, "Balanced")]
    [InlineData(0.9f, "Balanced")]
    [InlineData(0.89f, "Fair advantage")]
    [InlineData(0.5f, "Fair advantage")]
    [InlineData(0.49f, "Greatly favored")]
    [InlineData(0f, "Greatly favored")]
    public void DifficultyLabel_cut_offs(float d, string label)
        => Assert.Equal(label, AsymHp.DifficultyLabel(d));

    [Fact]
    public void Greatly_favored_is_exactly_the_too_easy_band()
    {
        // The label boundary and DMin agree, so every non-siege battle labelled "Greatly favored" is not counted.
        Assert.Equal(AsymHp.DMin, AsymHp.LabelCuts[AsymHp.LabelCuts.Length - 1]);
        Assert.Equal(AsymHp.LabelCuts.Length + 1, AsymHp.LabelNames.Length);
    }

    [Theory]
    [InlineData(BattleVerdict.Raid, "raid")]
    [InlineData(BattleVerdict.Errand, "errand")]
    [InlineData(BattleVerdict.NoWinner, "no winner")]
    [InlineData(BattleVerdict.NoFighting, "no fighting")]
    [InlineData(BattleVerdict.TooSmall, "too small")]
    [InlineData(BattleVerdict.TooEasy, "too easy")]
    [InlineData(BattleVerdict.NotInBattle, "not in the battle")]
    public void Reasons(object verdict, string text) => Assert.Equal(text, BattleRule.Reason((BattleVerdict)verdict));
}
