using IronfleshTests.Runner;

namespace IronfleshTests.Tests;

/// <summary>
/// Informational (TESTING §5.1, DESIGN §6.10): the main hero's HitPoints on the first ready frame after character
/// creation. SetMainHeroInitialStats writes 100 (CharacterCreationContent.cs:138-148), but the Hero.HitPoints
/// setter clamps to the max HP of that moment (Hero.cs:377-392), so the value documents the gap Step 6 closes. Never
/// fails; only a missing capture (setup did not reach the ready check) fails.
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
        // Informational only, so it is logged as "info", not as a pass/fail result.
        ctx.Info("hit_points_after_creation", hp,
            ("vanilla_writes", DocumentedHp), ("max_hit_points", max), ("full", hp == max));
    }
}
