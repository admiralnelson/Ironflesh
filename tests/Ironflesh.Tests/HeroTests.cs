using TaleWorlds.Library;
using Xunit;

namespace Ironflesh.Tests;

/// <summary>HeroCore, HeroPerkShare and hero totals: DESIGN §4.2 and §4.3.1 tables (TESTING §1.1).</summary>
public class HeroTests
{
    // Inputs of the DESIGN §4.2 table (illustrative attribute and skill values, average body unless named).
    private static float NewPlayer() => AsymHp.HeroCore(level: 1, vigor: 3, endurance: 3, bestMelee: 40,
        leadership: 10, body: 0f, social: 0, presence: false);

    private static float MidPlayer() => AsymHp.HeroCore(level: 20, vigor: 6, endurance: 5, bestMelee: 150,
        leadership: 80, body: 0f, social: 0, presence: false);

    private static float DadgLord(int level) => AsymHp.HeroCore(level, vigor: 5, endurance: 4, bestMelee: 180,
        leadership: 100, body: 0f, social: 0, presence: false);

    private static float MaxedFighter(int level) => AsymHp.HeroCore(level, vigor: 10, endurance: 10, bestMelee: 300,
        leadership: 0, body: 0f, social: 0, presence: false);

    private static float MaxedPlayer(int level, bool presence = false, float body = 0f) => AsymHp.HeroCore(level,
        vigor: 10, endurance: 10, bestMelee: 300, leadership: 300, body: body, social: 10, presence: presence);

    private const float AllPerks = 32f;   // the 7 personal HP perks, without MightyBlow (DESIGN §4.2)

    /// <summary>Hero max HP as AsymHpCharacterStatsModel sums it, without the ExplainedNumber wrapper.</summary>
    private static float Total(float core, float perks, int totalXp, int battles)
        => core + AsymHp.HeroPerkShare(perks, 0f) + AsymHp.VeteranXp(totalXp) + AsymHp.VeteranBattles(battles);

    private static void Near(double expected, double actual, double tol)
        => Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected} +/- {tol}, got {actual}");

    [Fact]
    public void New_player()
    {
        Near(49.267, NewPlayer(), 5e-4);
        Assert.Equal(49, MathF.Round(NewPlayer()));
    }

    [Fact]
    public void Mid_player_with_15_perk_points()
    {
        Near(67.067, MidPlayer(), 5e-4);
        float hp = MidPlayer() + AsymHp.HeroPerkShare(15f, 0f);
        Near(74.567, hp, 5e-4);
        Assert.Equal(75, MathF.Round(hp));
    }

    [Fact]
    public void Dadg_lord_takes_the_troop_floor()
    {
        // Own formula 64.933 < troop floor 36 + 14.4 + 22.5 = 72.9.
        Near(72.9, DadgLord(24), 5e-4);
        Assert.Equal(73, MathF.Round(DadgLord(24)));
    }

    [Fact]
    public void Maxed_fighter_is_91_core_and_107_hp_at_every_level()
    {
        for (int level = 1; level <= 62; level++)
        {
            Near(91.0, MaxedFighter(level), 1e-4);
            Assert.Equal(107, MathF.Round(MaxedFighter(level) + AsymHp.HeroPerkShare(AllPerks, 0f)));
        }
    }

    [Fact]
    public void Maxed_player_with_and_without_presence()
    {
        Near(95.0, MaxedPlayer(30), 1e-4);
        Assert.Equal(111, MathF.Round(MaxedPlayer(30) + AsymHp.HeroPerkShare(AllPerks, 0f)));
        Near(105.0, MaxedPlayer(30, presence: true), 1e-4);
        Assert.Equal(121, MathF.Round(MaxedPlayer(30, presence: true) + AsymHp.HeroPerkShare(AllPerks, 0f)));
    }

    [Fact]
    public void Social_is_ignored_without_presence()
    {
        Assert.Equal(MaxedPlayer(30), AsymHp.HeroCore(30, 10, 10, 300, 300, 0f, social: 99, presence: false));
    }

    [Theory]
    [InlineData(10f, 15f, 0f)]    // MightyBlow share larger than the total: clamped at 0
    [InlineData(15f, 0f, 7.5f)]
    [InlineData(32f, 0f, 16f)]
    [InlineData(40f, 8f, 16f)]
    public void HeroPerkShare_removes_MightyBlow_clamps_and_halves(float total, float mightyBlow, float expected)
    {
        Near(expected, AsymHp.HeroPerkShare(total, mightyBlow), 1e-5);
    }

    // ---- Hero totals (DESIGN §4.3.1 "Hero examples"); each test names its TotalXp and battle inputs ----

    [Fact]
    public void Lord_L24_TotalXp_1842002_battles_60()
        => Near(88.03, Total(DadgLord(24), 0f, totalXp: 1_842_002, battles: 60), 5e-3);

    [Fact]
    public void Lord_L25_TotalXp_2234392_battles_60()
    {
        Near(73.5, DadgLord(25), 5e-4);   // troop floor at L25
        Near(89.04, Total(DadgLord(25), 0f, totalXp: 2_234_392, battles: 60), 5e-3);
    }

    [Fact]
    public void Maxed_L30_TotalXp_5758047_battles_300()
        => Near(133.08, Total(MaxedPlayer(30), AllPerks, totalXp: 5_758_047, battles: 300), 5e-3);

    [Fact]
    public void Veteran_L40_TotalXp_36510511_battles_1000()
        => Near(140.67, Total(MaxedPlayer(40), AllPerks, totalXp: 36_510_511, battles: 1000), 5e-3);

    [Fact]
    public void L62_presence_TotalXp_IntMax_battles_3000()
        => Near(162.75, Total(MaxedPlayer(62, presence: true), AllPerks, totalXp: int.MaxValue, battles: 3000), 5e-3);

    [Fact]
    public void L62_presence_TotalXp_L62Table_battles_3000()
        => Near(162.62, Total(MaxedPlayer(62, presence: true), AllPerks, totalXp: 2_027_685_990, battles: 3000),
            5e-3);

    [Fact]
    public void L62_presence_maximal_body_TotalXp_IntMax_battles_3000()
    {
        float body = AsymHp.BodyTerm(1f, 1f, 0.5f);   // +11
        Near(173.75, Total(MaxedPlayer(62, presence: true, body: body), AllPerks, totalXp: int.MaxValue,
            battles: 3000), 5e-3);
    }
}
