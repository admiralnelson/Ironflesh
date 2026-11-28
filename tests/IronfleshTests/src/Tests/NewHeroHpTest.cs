using IronfleshTests.Runner;

namespace IronfleshTests.Tests;

/// <summary>
/// The main hero starts at full HP (TESTING §5.1, DESIGN §5.2 row 4). SetMainHeroInitialStats writes 100
/// (CharacterCreationContent.cs:138-148), which the Hero.HitPoints setter clamps to the max of that moment
/// (Hero.cs:377-392); AsymHpCampaignBehavior refills it at OnCharacterCreationIsOverEvent i == 9 (PLAN step 4). The
/// values are captured by CreationDriver on the first ready frame.
/// </summary>
internal sealed class NewHeroHpTest : SingleStepTest
{
    public const int DocumentedHp = 100;

    public override string Name => "new_hero_hp";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        if (ctx.MainHeroHpAtReady is not int hp)
        {
            ctx.True("captured_at_ready", false);
            return;
        }

        int max = ctx.MainHeroMaxHpAtReady ?? -1;
        ctx.Info("hp_at_ready", hp, ("max_hit_points", max), ("vanilla_writes", DocumentedHp));
        ctx.Equal("full_after_creation", max, hp, ("vanilla_writes", DocumentedHp));
    }
}
