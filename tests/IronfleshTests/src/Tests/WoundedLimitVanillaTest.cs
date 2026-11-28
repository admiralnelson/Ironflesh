using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// With AsymHp.ScaledWoundedLimit off (Step 2 default), the decorator forwards WoundedHitPointLimit to the wrapped
/// model, which returns the vanilla flat 20 (TESTING §5.1).
/// </summary>
internal sealed class WoundedLimitVanillaTest : SingleStepTest
{
    public const int VanillaLimit = 20;

    public override string Name => "wounded_limit_vanilla";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        ctx.Result("scaled_flag_off", false, AsymHp.ScaledWoundedLimit, !AsymHp.ScaledWoundedLimit);

        if (Hero.MainHero != null)
            ctx.Equal("main_hero", VanillaLimit, GameAccess.Model.WoundedHitPointLimit(Hero.MainHero),
                ("max_hit_points", Hero.MainHero.MaxHitPoints));

        Hero? lord = Hero.AllAliveHeroes.Where(h => h != null && h.IsLord)
            .OrderByDescending(h => h.MaxHitPoints).FirstOrDefault();
        if (lord != null)
            ctx.Equal("highest_hp_lord", VanillaLimit, GameAccess.Model.WoundedHitPointLimit(lord),
                ("hero", lord.StringId), ("max_hit_points", lord.MaxHitPoints));
    }
}
