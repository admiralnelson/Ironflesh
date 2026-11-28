using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace IronfleshTests.Tests;

/// <summary>
/// Troop HP on a fresh campaign (TESTING §5.1): CharacterObject.MaxHitPoints() (CS/CharacterObject.cs:326) equals
/// the pure AsymHp.TroopCore recomputed from each troop's own Level and best melee skill, plus the wrapped model's
/// perk total (0 for regular troops in vanilla), rounded like the game. Looter is pinned at 45 (DESIGN.md:186,
/// computed for vanilla troop data; unverified under dadg).
/// </summary>
internal sealed class TroopHpFreshTest : SingleStepTest
{
    public const int LooterHp = 45;
    public const int SamplesPerTier = 3;

    public override string Name => "troop_hp_fresh";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        CharacterObject? looter = CharacterObject.Find("looter");
        if (looter == null)
        {
            ctx.True("looter_exists", false);
        }
        else
        {
            ctx.Equal("looter_pinned", LooterHp, looter.MaxHitPoints(), ("level", looter.Level),
                ("best_melee", GameAccess.BestMelee(looter)));
            Check(ctx, looter);
        }

        // A deterministic sample: up to SamplesPerTier regular soldiers per tier, ordered by id.
        var sample = CharacterObject.All
            .Where(c => c != null && !c.IsHero && !c.IsTemplate && !c.IsObsolete && c.IsSoldier)
            .GroupBy(c => c.Tier)
            .OrderBy(g => g.Key)
            .SelectMany(g => g.OrderBy(c => c.StringId, StringComparer.Ordinal).Take(SamplesPerTier))
            .ToList();
        ctx.True("sample_not_empty", sample.Count > 0, ("count", sample.Count));
        foreach (CharacterObject c in sample)
            Check(ctx, c);
    }

    private static void Check(RunContext ctx, CharacterObject c)
    {
        int best = GameAccess.BestMelee(c);
        float core = AsymHp.TroopCore(c.Level, best);
        float perks = GameAccess.BasePerkTotal(c);
        int expected = MathF.Round(Math.Max(1f, GameAccess.AddLikeExplainedNumber(core, perks)));
        ctx.Equal(c.StringId, expected, c.MaxHitPoints(), ("tier", c.Tier), ("level", c.Level),
            ("best_melee", best), ("core", core), ("base_perks", perks));
    }
}
