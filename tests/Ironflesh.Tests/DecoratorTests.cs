using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using Xunit;

namespace Ironflesh.Tests;

/// <summary>AsymHpCharacterStatsModel forwarding to its BaseModel (TESTING §1.1).</summary>
[Collection(StaticStateCollection.Name)]
public class DecoratorTests
{
    /// <summary>CharacterStatsModel has exactly 4 abstract members.</summary>
    private sealed class FakeStats : CharacterStatsModel
    {
        public override int MaxCharacterTier => 7;
        public override int GetTier(CharacterObject character) => 3;
        public override int WoundedHitPointLimit(Hero hero) => 20;
        public override ExplainedNumber MaxHitpoints(CharacterObject character, bool includeDescriptions = false)
            => new(105f);
    }

    private static AsymHpCharacterStatsModel Make()
    {
        var m = new AsymHpCharacterStatsModel();
        m.Initialize(new FakeStats());   // MBGameModel<T>.Initialize sets BaseModel
        return m;
    }

    [Fact]
    public void Forwards_tier_members()
    {
        var m = Make();
        Assert.Equal(7, m.MaxCharacterTier);
        Assert.Equal(3, m.GetTier(new CharacterObject()));
    }

    [Fact]
    public void Forwards_wounded_limit_while_scaling_is_off()
    {
        Assert.False(AsymHp.ScaledWoundedLimit);
        Assert.Equal(20, Make().WoundedHitPointLimit(new Hero()));
    }

    [Fact]
    public void MaxHitpoints_needs_the_engine()
    {
        // Boundary, not behaviour: the troop path reaches DefaultSkills, which reads Game.Current (null offline;
        // DefaultSkills.cs:43-45). The real value is tested in game (layer 2).
        Assert.Throws<NullReferenceException>(() => Make().MaxHitpoints(new CharacterObject()));
    }
}
