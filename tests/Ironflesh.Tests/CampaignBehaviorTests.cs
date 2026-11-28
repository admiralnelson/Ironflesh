using Xunit;

namespace Ironflesh.Tests;

/// <summary>Offline checks for PLAN step 4 (AsymHpCampaignBehavior, WoundedCacheResync).</summary>
[Collection(StaticStateCollection.Name)]
public class CampaignBehaviorTests
{
    /// <summary>
    /// The private TroopRoster.InitializeCachedData (TroopRoster.cs:146) is found and binds to an open-instance
    /// delegate in the referenced game DLL, so the scaled wounded limit can be turned on in game.
    /// </summary>
    [Fact]
    public void Roster_resync_delegate_binds()
        => Assert.True(WoundedCacheResync.Available);

    [Fact]
    public void ResetState_turns_the_scaled_wounded_limit_off()
    {
        bool saved = AsymHp.ScaledWoundedLimit;
        try
        {
            AsymHp.ScaledWoundedLimit = true;
            AsymHp.ResetState();
            Assert.False(AsymHp.ScaledWoundedLimit);
            Assert.Null(AsymHp.BattleCountProvider);
            Assert.Null(AsymHp.BodyTermProvider);
        }
        finally
        {
            AsymHp.ScaledWoundedLimit = saved;
        }
    }
}

/// <summary>Tests that read or write AsymHp's static flags run in this collection, never in parallel.</summary>
[CollectionDefinition(Name)]
public sealed class StaticStateCollection
{
    public const string Name = "AsymHp static state";
}
