using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace IronfleshTests.Tests;

/// <summary>
/// Body snapshot on a fresh campaign (DESIGN §4.4.3, PLAN step 6): the provider and the creation flag are set; every
/// living hero has height, build and weight entries (or is pending for the next hourly flush); the main hero's
/// snapshot equals its body right after creation and its HP is full; every term lies inside the configured span.
/// Also logs how often the native HeightMultiplier and the managed key decode agree (DESIGN §4.4.6 #1, unverified):
/// an Info line, not a failure, plus a per-hero sample of 20 with the largest absolute difference.
/// For the main hero and every lord with a snapshot: the provider term equals the test's own recomputation from the
/// stored sliders and ironflesh.json, the "Constitution" line equals AsymHp.HeroCore (which holds the body term),
/// and the explained result rounds to Hero.MaxHitPoints.
/// </summary>
internal sealed class BodySnapshotTest : SingleStepTest
{
    public override string Name => "body_snapshot";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        IronfleshBodyBehavior b = BodyAccess.Require();
        ctx.True("provider_set", AsymHp.BodyTermProvider != null);
        ctx.True("creation_done", IronfleshBodyBehavior.CreationDone);
        ctx.Info("config", IronfleshConfig.Describe(AsymHp.Body), ("file", IronfleshConfig.LoadedFrom),
            ("warnings", IronfleshConfig.LastWarnings.ToArray()));

        var heroes = Hero.AllAliveHeroes.Where(h => h != null).ToList();
        heroes.AddRange(Hero.DeadOrDisabledHeroes.Where(h => h != null && h.IsAlive));
        BodyConfig c = AsymHp.Body;
        float span = (c.HeightPoints + c.BuildPoints + c.WeightPoints) / 2f + 1e-4f;
        int missing = 0, pending = 0, outOfSpan = 0, nonzeroKeys = 0, agree = 0;
        float maxGap = 0f;
        string maxGapHero = "";
        var missingIds = new List<string>();
        foreach (Hero h in heroes)
        {
            bool has = b.TryGet(h, out _, out _, out _) && b.Weights.ContainsKey(h.StringId);
            if (!has)
            {
                if (b.IsPending(h))
                    pending++;
                else
                {
                    missing++;
                    missingIds.Add(h.StringId);
                }
                continue;
            }
            float term = BodyAccess.Term(h);
            if (Math.Abs(term) > span)
                outOfSpan++;
            if (h.StaticBodyProperties.KeyPart8 != 0UL)
            {
                BodyReader.ReadHeight01(h, out float native, out float managed, out _);
                if (!float.IsNaN(native))
                {
                    nonzeroKeys++;
                    float gap = Math.Abs(native - managed);
                    if (gap <= 1f / 63f + 1e-4f)
                        agree++;
                    if (gap > maxGap)
                    {
                        maxGap = gap;
                        maxGapHero = h.StringId;
                    }
                }
            }
        }
        ctx.True("heroes_checked", heroes.Count > 1, ("count", heroes.Count));
        ctx.Equal("every_living_hero_snapshotted", 0, missing, ("pending", pending), ("missing", missingIds.Take(20).ToArray()));
        ctx.Equal("terms_inside_span", 0, outOfSpan, ("span", span));
        ctx.Info("native_vs_managed_height", agree, ("compared", nonzeroKeys), ("max_gap", maxGap),
            ("max_gap_hero", maxGapHero), ("native_failed", BodyReader.NativeFailed),
            ("note", "agreement within one 6-bit step; unverified design assumption"));

        Hero main = Hero.MainHero;
        if (!ctx.True("main_hero_snapshotted", b.TryGet(main, out float mh, out float mb, out float mw)))
            return;
        float liveHeight = BodyReader.ReadHeight01(main, out _, out _, out string source);
        ctx.Result("main_hero_height_matches_live", liveHeight, mh, Math.Abs(liveHeight - mh) < 1e-4f, ("source", source));
        // No in-game day has passed since creation, so DynamicBody has not drifted the live values yet.
        ctx.Result("main_hero_build_matches_live", main.Build, mb, Math.Abs(main.Build - mb) < 1e-4f);
        ctx.Result("main_hero_weight_matches_live", main.Weight, mw, Math.Abs(main.Weight - mw) < 1e-4f);
        ctx.Equal("main_hero_full_hp", main.MaxHitPoints, main.HitPoints, ("body_term", BodyAccess.Term(main)));

        CheckTermsAndLines(ctx, b, heroes);
        LogHeightSample(ctx, heroes);
    }

    /// <summary>
    /// For the main hero and every living lord with a snapshot: the game adapter AsymHp.BodyTerm(hero) (through the
    /// provider) equals the term the test recomputes from the stored sliders and the active config
    /// (<see cref="BodyAccess.IndependentTerm"/>); the "Constitution" line of the explained MaxHitpoints equals
    /// AsymHp.HeroCore(hero), which contains the body term (AsymHpCharacterStatsModel); and the explained result
    /// rounds to Hero.MaxHitPoints (CharacterObject.MaxHitPoints, CS/CharacterObject.cs:326-329).
    /// </summary>
    private static void CheckTermsAndLines(RunContext ctx, IronfleshBodyBehavior b, List<Hero> heroes)
    {
        BodyConfig c = AsymHp.Body;
        int checkedCount = 0, termMismatch = 0, lineMismatch = 0, resultMismatch = 0, nonzero = 0;
        var bad = new List<string>();
        foreach (Hero h in heroes.Where(x => x == Hero.MainHero || x.IsLord))
        {
            if (!b.TryGet(h, out float height, out float build, out float weight))
                continue;
            checkedCount++;
            float adapter = AsymHp.BodyTerm(h);
            float? own = BodyAccess.IndependentTerm(height, build, weight, c);
            if (Math.Abs(adapter) > 1e-4f)
                nonzero++;
            if (own.HasValue && Math.Abs(own.Value - adapter) > 1e-4f)
            {
                termMismatch++;
                bad.Add($"{h.StringId}: term {adapter} vs {own}");
            }
            var en = GameAccess.Model.MaxHitpoints(h.CharacterObject, true);
            var lines = en.GetLines();
            float core = AsymHp.HeroCore(h);
            if (lines.Count == 0 || lines[0].name != ExplainedLinesTest.CoreLine || Math.Abs(lines[0].number - core) > 1e-3f)
            {
                lineMismatch++;
                bad.Add($"{h.StringId}: core line {(lines.Count > 0 ? lines[0].number : float.NaN)} vs {core}");
            }
            if (MathF.Round(en.ResultNumber) != h.MaxHitPoints)
            {
                resultMismatch++;
                bad.Add($"{h.StringId}: explained {en.ResultNumber} vs max {h.MaxHitPoints}");
            }
        }
        ctx.True("terms_checked", checkedCount > 1, ("count", checkedCount));
        ctx.Equal("adapter_term_matches_independent", 0, termMismatch, ("count", checkedCount),
            ("normalise_skipped", c.NormaliseHeightByGender), ("bad", bad.Take(20).ToArray()));
        ctx.Equal("core_line_contains_body", 0, lineMismatch, ("count", checkedCount));
        ctx.Equal("explained_result_matches_max_hp", 0, resultMismatch, ("count", checkedCount));
        // With the default 12/10 points almost every hero has a nonzero term; 0 would mean the term is not wired.
        bool anyPoints = c.HeightPoints > 0f || c.BuildPoints > 0f || c.WeightPoints > 0f;
        ctx.True("body_term_nonzero_somewhere", !anyPoints || nonzero > 0, ("nonzero", nonzero), ("count", checkedCount));
    }

    /// <summary>Info: native and managed height of the first 20 heroes (by StringId) with a nonzero key.</summary>
    private static void LogHeightSample(RunContext ctx, List<Hero> heroes)
    {
        var sample = new List<Dictionary<string, object>>();
        float maxAbs = 0f;
        foreach (Hero h in heroes.Where(x => x.StaticBodyProperties.KeyPart8 != 0UL)
                     .OrderBy(x => x.StringId, StringComparer.Ordinal).Take(SampleSize))
        {
            float used = BodyReader.ReadHeight01(h, out float native, out float managed, out string source);
            float gap = float.IsNaN(native) ? float.NaN : Math.Abs(native - managed);
            if (!float.IsNaN(gap) && gap > maxAbs)
                maxAbs = gap;
            sample.Add(new Dictionary<string, object>
            {
                ["hero"] = h.StringId, ["female"] = h.IsFemale, ["native"] = native, ["managed"] = managed,
                ["used"] = used, ["source"] = source,
            });
        }
        ctx.Info("height_sample", sample.Count, ("max_abs_diff", maxAbs), ("heroes", sample.ToArray()));
    }

    private const int SampleSize = 20;
}
