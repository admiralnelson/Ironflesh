using Xunit;

namespace Ironflesh.Tests;

/// <summary>Vanilla troop power and battle difficulty D: DESIGN §4.3.2 (TESTING §1.1).</summary>
public class StrengthTests
{
    [Theory]
    [InlineData(1, 0.66)]   // looter or recruit
    [InlineData(3, 1.30)]
    public void TroopPower_values(int tier, double expected)
        => Assert.InRange(AsymHp.TroopPower(tier), expected - 1e-4, expected + 1e-4);

    [Theory]
    [InlineData(1, 0.99)]
    [InlineData(20, 3.84)]
    [InlineData(30, 5.40)]
    public void HeroPower_values(int level, double expected)
        => Assert.InRange(AsymHp.HeroPower(level), expected - 1e-4, expected + 1e-4);

    // Worked examples of DESIGN §4.3.2 (s = 10). F0 and E0 are written out from the powers above:
    // L1 hero 0.99, looter or recruit 0.66, tier 3 1.30.
    [Theory]
    [InlineData(3.96f, 0.99f, 1.2702)]    // L1 player alone vs 6 looters
    [InlineData(13.2f, 0.99f, 2.1110)]    // L1 player alone vs 20 looters
    [InlineData(3.96f, 7.59f, 0.7936)]    // player + 10 recruits vs 6 looters
    [InlineData(13.2f, 26.99f, 0.6272)]   // player + 20 tier-3 troops vs 20 looters
    [InlineData(0.66f, 0.99f, 0.9700)]    // L1 player alone vs 1 looter
    [InlineData(6.6f, 78f, 0.1886)]       // 60 tier-3 men vs 10 looters
    [InlineData(13.2f, 260f, 0.0859)]     // 200 tier-3 troops vs 20 looters
    [InlineData(6.6f, 650f, 0.0252)]      // 500 tier-3 men vs 10 looters
    [InlineData(130f, 780f, 0.1772)]      // 600-man tier-3 army vs 100-man tier-3 lord: army side
    [InlineData(780f, 130f, 5.6429)]      // the same battle: lord side
    public void Difficulty_worked_examples(float e0, float f0, double expected)
        => Assert.InRange(AsymHp.Difficulty(e0, f0), expected - 1e-4, expected + 1e-4);

    [Theory]
    [InlineData(1000f, 0f)]
    [InlineData(90f, 0f)]   // exactly (90 + 10) / (0 + 10) = 10
    public void Difficulty_is_capped_at_DCap(float e0, float f0)
        => Assert.Equal(AsymHp.DCap, AsymHp.Difficulty(e0, f0));
}
