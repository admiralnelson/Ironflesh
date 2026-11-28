using Xunit;

namespace Ironflesh.Tests;

/// <summary>ScalePartyPerkBonus: Sandbox party-leader perk bonus on troop agents scaled by base/100 (DESIGN §4.1).</summary>
public class PartyPerkTests
{
    [Theory]
    [InlineData(45f, 73f, 57.6)]    // DESIGN §4.1 example: Shire Levy, every foot perk (+28) -> 45 + 28 x 0.45
    [InlineData(100f, 128f, 128.0)] // a 100-HP troop keeps the vanilla bonus
    [InlineData(45f, 45f, 45.0)]    // no bonus
    [InlineData(45f, 40f, 40.0)]    // limit below base (lowered elsewhere): unchanged
    [InlineData(90f, 95f, 94.5)]    // TroopMax troop, +5 -> +4.5
    [InlineData(35f, 45f, 38.5)]    // TroopMin troop, +10 -> +3.5
    public void Scales_bonus_by_base_over_100(float baseHp, float limit, double expected)
        => Assert.InRange(AsymHp.ScalePartyPerkBonus(baseHp, limit), expected - 1e-4, expected + 1e-4);

    [Fact]
    public void Never_exceeds_the_vanilla_limit_for_troops()
    {
        for (int b = (int)AsymHp.TroopMin; b <= (int)AsymHp.TroopMax; b++)
            for (int bonus = 0; bonus <= 40; bonus++)
            {
                float scaled = AsymHp.ScalePartyPerkBonus(b, b + bonus);
                Assert.InRange(scaled, b, b + bonus);
            }
    }

    [Theory]
    [InlineData(45f, 73f, 58f)]     // rounded DESIGN §4.1 example
    [InlineData(45f, 45f, 45f)]     // no bonus: unchanged
    [InlineData(45f, 40f, 40f)]     // below base: unchanged, not rounded up
    [InlineData(90f, 95f, 94f)]     // 94.5 -> 94: MathF.Round is Math.Round, half to even (Library/MathF.cs:154-157)
    [InlineData(35f, 45f, 38f)]     // 38.5 -> 38, same rule
    public void Mission_logic_writes_the_rounded_scaled_limit(float baseHp, float limit, float expected)
        => Assert.Equal(expected, AsymHpMissionLogic.ScaledTroopHealthLimit(baseHp, limit));

    [Fact]
    public void Rounded_example_is_58()
        => Assert.Equal(58, TaleWorlds.Library.MathF.Round(AsymHp.ScalePartyPerkBonus(45f, 73f)));

    /// <summary>The mod matches the custom-battle game type by name; pin that name to the real type.</summary>
    [Fact]
    public void Custom_game_type_name_matches_the_game_dll()
        => Assert.Equal(AsymHpMissionLogic.CustomGameTypeName,
            typeof(TaleWorlds.MountAndBlade.CustomBattle.CustomGame).FullName);

    [Fact]
    public void Only_CustomGame_counts_as_custom_battle()
    {
        // Uninitialized instances: the constructors need a running game, the type check does not.
        var custom = (TaleWorlds.Core.GameType)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(TaleWorlds.MountAndBlade.CustomBattle.CustomGame));
        var campaign = (TaleWorlds.Core.GameType)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(TaleWorlds.CampaignSystem.Campaign));
        Assert.True(AsymHpMissionLogic.IsCustomBattle(custom));
        Assert.False(AsymHpMissionLogic.IsCustomBattle(campaign));
        Assert.False(AsymHpMissionLogic.IsCustomBattle(null));
    }
}
