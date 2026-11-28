using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// Battle-count seeding on a new campaign (DESIGN §4.3.5, TESTING §5.2 Step 5). Runs early in the campaign group,
/// before any test starts a battle:
/// <list type="bullet">
/// <item>the behaviour exists, is seeded (sentinel) and has set AsymHp.BattleCountProvider;</item>
/// <item>the main hero's count is 0 (reset at character creation, OnCharacterCreationIsOverEvent i == 0);</item>
/// <item>every other living hero has an entry equal to the age seed recomputed here from AsymHp.AgeSeed with the
/// occupation factor chosen here (lords SeedOccLord, wanderers SeedOccWanderer = half, everyone else 0);</item>
/// <item>a seeded lord's max-HP explanation has a "Veteran (battles)" line equal to VeteranBattles(count), and the
/// provider returns the dictionary value.</item>
/// </list>
/// Campaign time may have run for a few frames since seeding (the seed uses the age at seeding time), so a count
/// within [AgeSeed(age − AgeSlackYears), AgeSeed(age)] is accepted. A hero credited by an AI battle that already
/// ended (any record in the behaviour) is reported, not failed.
/// </summary>
internal sealed class VeteranSeedingTest : SingleStepTest
{
    /// <summary>About 8 game days: more than the campaign can advance before this test runs.</summary>
    public const float AgeSlackYears = 0.1f;
    public const int MaxMismatchLines = 20;

    public override string Name => "veteran_seeding";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        IronfleshVeteranBehavior v = VeteranAccess.Require();
        ctx.True("seeded", v.IsSeeded);
        ctx.True("provider_set", AsymHp.BattleCountProvider != null);
        ctx.Result("wanderer_factor_is_half", AsymHp.SeedOccLord * 0.5f, AsymHp.SeedOccWanderer,
            Math.Abs(AsymHp.SeedOccWanderer - AsymHp.SeedOccLord * 0.5f) < 1e-6f);

        Hero main = Hero.MainHero;
        ctx.Result("main_hero_count", 0, VeteranAccess.Count(main), VeteranAccess.HasEntry(main) && VeteranAccess.Count(main) == 0,
            ("has_entry", VeteranAccess.HasEntry(main)));

        // Heroes already credited by an ended battle (AI battles may run while the campaign settles).
        var credited = new HashSet<string>(v.BattlesSince(0).SelectMany(r => r.Credited).Select(c => c.HeroId));
        ctx.Info("battles_before_test", v.BattlesEvaluated, ("credited_heroes", credited.Count));

        var heroes = Hero.AllAliveHeroes.Concat(Hero.DeadOrDisabledHeroes.Where(h => h.IsAlive))
            .Where(h => h != null && h != main).Distinct().ToList();
        int lords = 0, wanderers = 0, others = 0, missing = 0, mismatches = 0, explained = 0, positive = 0;
        foreach (Hero h in heroes)
        {
            float occ = h.IsLord ? AsymHp.SeedOccLord : h.IsWanderer ? AsymHp.SeedOccWanderer : 0f;
            if (h.IsLord) lords++; else if (h.IsWanderer) wanderers++; else others++;
            int hi = AsymHp.AgeSeed(h.Age, occ);
            int lo = AsymHp.AgeSeed(h.Age - AgeSlackYears, occ);
            if (!v.Battles.TryGetValue(h.StringId, out int actual))
            {
                missing++;
                if (missing + mismatches <= MaxMismatchLines)
                    ctx.Result("missing/" + h.StringId, hi, null, false, ("age", h.Age), ("occupation", h.Occupation.ToString()));
                continue;
            }
            if (actual > 0) positive++;
            if (actual >= lo && actual <= hi)
                continue;
            if (credited.Contains(h.StringId) && actual >= lo)
            {
                explained++;
                continue;
            }
            mismatches++;
            if (missing + mismatches <= MaxMismatchLines)
            {
                ctx.Result("seed/" + h.StringId, hi, actual, false, ("low", lo), ("age", h.Age),
                    ("occupation", h.Occupation.ToString()), ("is_lord", h.IsLord), ("is_wanderer", h.IsWanderer));
            }
        }
        ctx.Equal("seed_mismatches", 0, missing + mismatches, ("heroes", heroes.Count), ("lords", lords),
            ("wanderers", wanderers), ("others", others), ("missing", missing), ("wrong", mismatches),
            ("explained_by_battle", explained), ("positive", positive));
        ctx.True("some_lord_seeded", positive > 0, ("positive", positive));

        // The provider and the explanation line on the lord with the highest count.
        Hero? top = heroes.Where(h => h.IsLord).OrderByDescending(VeteranAccess.Count).ThenBy(h => h.StringId)
            .FirstOrDefault();
        if (!ctx.True("top_lord_found", top != null && VeteranAccess.Count(top) > 0))
            return;
        int count = VeteranAccess.Count(top!);
        ctx.Equal("provider_returns_count", count, AsymHp.BattleCount(top!), ("hero", top!.StringId));
        float want = AsymHp.VeteranBattles(count);
        float? line = VeteranAccess.BattlesLine(top!);
        ctx.Result("top_lord_battles_line", want, line, line.HasValue && Math.Abs(line.Value - want) < 1e-3f,
            ("hero", top!.StringId), ("count", count), ("age", top.Age), ("max_hit_points", top.MaxHitPoints));
    }
}
