using TaleWorlds.Library;
using Xunit;

namespace Ironflesh.Tests;

/// <summary>TroopCore(level, bestMelee): DESIGN §4.1 troop table and edge cases (TESTING §1.1).</summary>
public class TroopCoreTests
{
    [Theory]
    // The 16 values of the DESIGN §4.1 table.
    [InlineData(1, 20, 39)]
    [InlineData(6, 40, 45)]
    [InlineData(6, 45, 45)]
    [InlineData(6, 55, 46)]
    [InlineData(11, 40, 48)]
    [InlineData(6, 65, 48)]
    [InlineData(6, 100, 52)]
    [InlineData(12, 90, 54)]
    [InlineData(16, 120, 61)]
    [InlineData(21, 150, 67)]
    [InlineData(26, 190, 75)]
    [InlineData(36, 145, 76)]
    [InlineData(26, 205, 77)]
    [InlineData(36, 180, 80)]
    [InlineData(31, 200, 80)]
    [InlineData(31, 240, 85)]
    // Edge cases.
    [InlineData(0, 0, 36)]
    [InlineData(30, 300, 90)]   // 91.5 raw, capped by TroopMax
    [InlineData(25, 180, 74)]   // 73.5
    [InlineData(24, 180, 73)]   // 72.9
    public void Table_rounds_like_the_game(int level, int melee, int expectedHp)
    {
        // The game rounds max HP with MathF.Round (CS/CharacterObject.cs:326-329).
        Assert.Equal(expectedHp, MathF.Round(AsymHp.TroopCore(level, melee)));
    }

    [Theory]
    [InlineData(0, 0, 36f)]
    [InlineData(30, 300, 90f)]
    [InlineData(25, 180, 73.5f)]
    [InlineData(24, 180, 72.9f)]
    public void Raw_values(int level, int melee, float expected)
    {
        Assert.InRange(AsymHp.TroopCore(level, melee), expected - 1e-4f, expected + 1e-4f);
    }

    [Fact]
    public void MathF_Round_is_half_to_even()
    {
        // 73.5 -> 74 cannot tell half-to-even from away-from-zero; only 72.5 can (MathF.cs:154-157).
        Assert.Equal(72, MathF.Round(72.5f));
        Assert.Equal(74, MathF.Round(73.5f));
    }
}
