using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// The wounded limit follows AsymHp.ScaledWoundedLimit (TESTING §5.1). AsymHpCampaignBehavior turns the flag on at
/// session launch when its roster resync is available (PLAN step 4); then the limit is 20% of max HP
/// (AsymHp.WoundedLimit), otherwise the decorator forwards to the wrapped model's flat 20.
/// </summary>
internal sealed class WoundedLimitTest : SingleStepTest
{
    public const int VanillaLimit = 20;

    public override string Name => "wounded_limit";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        // Expected on in a normal run: off only if the reflection delegate could not be created (logged).
        ctx.True("scaled_flag_on", AsymHp.ScaledWoundedLimit);

        if (Hero.MainHero != null)
            Check(ctx, "main_hero", Hero.MainHero);

        Hero? lord = Hero.AllAliveHeroes.Where(h => h != null && h.IsLord)
            .OrderByDescending(h => h.MaxHitPoints).FirstOrDefault();
        if (lord != null)
            Check(ctx, "highest_hp_lord", lord);
    }

    private static void Check(RunContext ctx, string caseName, Hero hero)
    {
        int max = hero.MaxHitPoints;
        int expected = AsymHp.ScaledWoundedLimit ? AsymHp.WoundedLimit(max) : VanillaLimit;
        ctx.Equal(caseName, expected, GameAccess.Model.WoundedHitPointLimit(hero),
            ("hero", hero.StringId), ("max_hit_points", max), ("scaled", AsymHp.ScaledWoundedLimit));
    }
}
