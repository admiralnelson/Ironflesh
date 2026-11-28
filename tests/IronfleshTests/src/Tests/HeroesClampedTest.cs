using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// No living hero has HitPoints above MaxHitPoints (DESIGN §5.2 row 5, PLAN step 4). On a fresh campaign this
/// mostly checks that the clamp sweep leaves nobody above max; the old-save case needs a fixture (TESTING §5.2).
/// </summary>
internal sealed class HeroesClampedTest : SingleStepTest
{
    public override string Name => "heroes_clamped";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        int checkedCount = 0, above = 0;
        foreach (Hero hero in Hero.AllAliveHeroes)
        {
            if (hero?.CharacterObject == null)
                continue;
            checkedCount++;
            int hp = hero.HitPoints, max = hero.MaxHitPoints;
            if (hp > max)
            {
                above++;
                if (above <= 10)
                    ctx.Result("hero_above_max", max, hp, false, ("hero", hero.StringId));
            }
        }
        ctx.Equal("heroes_above_max", 0, above, ("checked", checkedCount));
    }
}
