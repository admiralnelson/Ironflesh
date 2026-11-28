using Xunit;

namespace Ironflesh.Tests;

/// <summary>Level XP table, VeteranXp and VeteranBattles: DESIGN §4.3.1 (TESTING §1.1).</summary>
public class VeteranTests
{
    /// <summary>
    /// Replicates DefaultCharacterDevelopmentModel.InitializeSkillsRequiredForLevel
    /// (CS/GameComponents/DefaultCharacterDevelopmentModel.cs:81-92), whose constructor cannot run offline.
    /// </summary>
    private static int[] LevelTable()
    {
        var t = new int[63];   // _skillsRequiredForLevel = new int[63] (:23)
        int d = 1000, total = 1;
        t[0] = 0;
        t[1] = 1;
        for (int i = 2; i < t.Length; i++)
        {
            total += d;
            t[i] = total;
            d += 1000 + d / 5;
        }
        return t;
    }

    [Theory]
    [InlineData(1, 1, 0.0001, 5e-5)]
    [InlineData(5, 12_209, 1.017, 5e-4)]
    [InlineData(10, 79_784, 3.432, 5e-4)]
    [InlineData(14, 225_940, 5.358, 5e-4)]
    [InlineData(24, 1_842_002, 9.680, 5e-4)]
    [InlineData(25, 2_234_392, 10.089, 5e-4)]
    [InlineData(30, 5_758_047, 12.098, 5e-4)]
    [InlineData(40, 36_510_511, 16.036, 5e-4)]
    [InlineData(50, 227_181_147, 19.938, 5e-4)]
    [InlineData(62, 2_027_685_990, 24.612, 5e-4)]
    public void Level_table_and_VeteranXp(int level, int totalXp, double vetXp, double tol)
    {
        Assert.Equal(totalXp, LevelTable()[level]);
        Assert.InRange(AsymHp.VeteranXp(totalXp), vetXp - tol, vetXp + tol);
    }

    [Fact]
    public void VeteranXp_saturates_and_ignores_negatives()
    {
        Assert.InRange(AsymHp.VeteranXp(int.MaxValue), 24.734 - 5e-4, 24.734 + 5e-4);
        Assert.Equal(0f, AsymHp.VeteranXp(0));
        Assert.Equal(0f, AsymHp.VeteranXp(-5000));
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(50, 4.992)]
    [InlineData(60, 5.453)]
    [InlineData(300, 9.984)]
    [InlineData(1000, 13.631)]
    [InlineData(3000, 17.013)]
    public void VeteranBattles_values(int battles, double expected)
    {
        Assert.InRange(AsymHp.VeteranBattles(battles), expected - 5e-4, expected + 5e-4);
    }

    [Fact]
    public void VeteranBattles_ignores_negatives()
        => Assert.Equal(0f, AsymHp.VeteranBattles(-1));
}
