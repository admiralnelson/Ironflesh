using TaleWorlds.CampaignSystem;
using Xunit;

namespace Ironflesh.Tests;

/// <summary>Battle-count seeding (DESIGN §4.3.5) and the Veteran behaviour's offline surface (TESTING §1.1).</summary>
[Collection(StaticStateCollection.Name)]
public class VeteranSeedTests
{
    // DESIGN §4.3.5 table: lord 28 → 30, 38 → 60, 50 → 96, 68+ → 150 (cap); wanderer 26 → 12.
    [Theory]
    [InlineData(28f, true, false, 30)]
    [InlineData(38f, true, false, 60)]
    [InlineData(50f, true, false, 96)]
    [InlineData(68f, true, false, 150)]
    [InlineData(89f, true, false, 150)]
    [InlineData(26f, false, true, 12)]
    [InlineData(17f, true, false, 0)]       // below SeedAgeStart
    [InlineData(40f, false, false, 0)]      // neither lord nor wanderer
    [InlineData(38.4f, true, false, 61)]    // fractional age: 61.2
    [InlineData(19.5f, true, false, 4)]     // 4.5 rounds half to even (MathF.Round, MathF.cs:154-157)
    public void AgeSeed_values(float age, bool lord, bool wanderer, int expected)
        => Assert.Equal(expected, AsymHp.AgeSeed(age, AsymHp.SeedOccupation(lord, wanderer)));

    [Fact]
    public void AgeSeed_VeteranBattles_match_the_design_table()
    {
        Assert.InRange(AsymHp.VeteranBattles(AsymHp.AgeSeed(28f, AsymHp.SeedOccLord)), 3.795, 3.805);
        Assert.InRange(AsymHp.VeteranBattles(AsymHp.AgeSeed(38f, AsymHp.SeedOccLord)), 5.448, 5.458);
        Assert.InRange(AsymHp.VeteranBattles(AsymHp.AgeSeed(68f, AsymHp.SeedOccLord)), 7.955, 7.965);
        Assert.InRange(AsymHp.VeteranBattles(AsymHp.AgeSeed(26f, AsymHp.SeedOccWanderer)), 2.085, 2.095);
    }

    [Theory]
    [InlineData(10, 3, 2, 11)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(2, 0, 5, 0)]     // never negative
    [InlineData(40, 12, 0, 52)]
    public void StatisticsSeed_values(int won, int lost, int raided, int expected)
        => Assert.Equal(expected, AsymHp.StatisticsSeed(won, lost, raided));

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(0, 5, false)]
    [InlineData(1, 1, true)]
    [InlineData(0, 6, true)]
    public void PlayerLooksVeteran_thresholds(int clanTier, int level, bool expected)
        => Assert.Equal(expected, AsymHp.PlayerLooksVeteran(clanTier, level));

    [Fact]
    public void MainHeroSeed_uses_statistics_with_age_fallback()
    {
        Assert.Equal(11, AsymHp.MainHeroSeed(true, 10, 3, 2, looksVeteran: true, age: 38f));
        Assert.Equal(0, AsymHp.MainHeroSeed(true, 0, 0, 0, looksVeteran: false, age: 38f));    // a new player
        Assert.Equal(60, AsymHp.MainHeroSeed(true, 0, 0, 0, looksVeteran: true, age: 38f));    // empty stats, not new
        Assert.Equal(60, AsymHp.MainHeroSeed(false, 99, 0, 0, looksVeteran: false, age: 38f)); // no statistics
    }

    // ---- behaviour surface that needs no campaign ----

    [Fact]
    public void Behaviour_instance_is_set_by_the_constructor_and_cleared_by_ResetState()
    {
        var b = new IronfleshVeteranBehavior();
        Assert.Same(b, IronfleshVeteranBehavior.Instance);
        Assert.Equal("Ironflesh_VeteranBehavior", b.StringId);
        AsymHp.ResetState();
        Assert.Null(IronfleshVeteranBehavior.Instance);
    }

    [Fact]
    public void MarkMainHeroFought_without_a_behaviour_is_a_no_op()
    {
        AsymHp.ResetState();
        IronfleshVeteranBehavior.MarkMainHeroFought(null);   // must not throw
        Assert.Null(IronfleshVeteranBehavior.Instance);
    }

    /// <summary>In-memory IDataStore with the vanilla semantics (CampaignBehaviorDataStore.cs:26-37).</summary>
    private sealed class FakeStore(bool saving) : IDataStore
    {
        public readonly Dictionary<string, object?> Records = new();
        public bool IsSaving => saving;
        public bool IsLoading => !saving;

        public bool SyncData<T>(string key, ref T data)
        {
            if (saving)
            {
                Records.Add(key, data);   // a duplicate key throws, as in vanilla
                return true;
            }
            if (!Records.TryGetValue(key, out object? v))
                return false;
            data = (T)v!;
            return true;
        }
    }

    [Fact]
    public void SyncData_uses_the_versioned_keys_and_round_trips()
    {
        var save = new FakeStore(saving: true);
        new IronfleshVeteranBehavior().SyncData(save);
        Assert.Equal(new[] { "Ironflesh_BattleFrac_v1", "Ironflesh_Battles_v1" }, save.Records.Keys.OrderBy(k => k));
        Assert.IsType<Dictionary<string, int>>(save.Records["Ironflesh_Battles_v1"]);
        Assert.IsType<Dictionary<string, float>>(save.Records["Ironflesh_BattleFrac_v1"]);

        var load = new FakeStore(saving: false);
        load.Records["Ironflesh_Battles_v1"] = new Dictionary<string, int> { ["lord_1_1"] = 42, ["__seeded"] = 1 };
        var b = new IronfleshVeteranBehavior();
        b.SyncData(load);
        Assert.Equal(42, b.Battles["lord_1_1"]);
        Assert.True(b.IsSeeded);
        AsymHp.ResetState();
    }

    [Fact]
    public void SyncData_replaces_a_null_record()
    {
        var load = new FakeStore(saving: false);
        load.Records["Ironflesh_Battles_v1"] = null;
        var b = new IronfleshVeteranBehavior();
        b.SyncData(load);
        Assert.Empty(b.Battles);
        Assert.False(b.IsSeeded);
        AsymHp.ResetState();
    }
}
