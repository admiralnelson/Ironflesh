using System.Globalization;
using System.IO;
using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// ironflesh.json (DESIGN §4.4.7). Part 1: the deployed file was loaded at OnSubModuleLoad
/// (IronfleshConfig.LoadedFrom is the module's ironflesh.json, no warnings) and re-parsing it gives the active
/// AsymHp.Body. Part 2: a temp copy of the active settings with the height offset moved by 0.6 from the deployed
/// value (+0.6, or -0.6 when the deployed offset is 0.3 or more, see TestHeightOffset) is written to the system temp
/// folder (never to the module folder), read with IronfleshConfig.LoadFile and installed in memory in AsymHp.Body; a
/// sample hero's body term and max HP follow the test's own formula, then the original settings are restored in
/// finally and the term is back. The sample is the lord whose stored height is unsaturated under both offsets
/// (closest to the middle of that 0.4-wide window), so the delta is 0.6 × height points exactly; the main hero
/// otherwise (then only the formula is checked, not that the term moved).
/// </summary>
internal sealed class BodyConfigTest : SingleStepTest
{
    public const float TestOffsetStep = 0.6f;

    /// <summary>
    /// The deployed height offset moved by 0.6, downwards when that would leave -1..1 or reach the deployed value:
    /// offset &gt;= 0.3 gives offset - 0.6 (in -0.3..0.4), otherwise offset + 0.6 (in -0.4..0.9).
    /// </summary>
    public static float TestHeightOffset(float deployed)
        => deployed >= 0.3f ? deployed - TestOffsetStep : deployed + TestOffsetStep;

    public override string Name => "body_config";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        IronfleshBodyBehavior b = BodyAccess.Require();
        BodyConfig original = AsymHp.Body;

        // Part 1: the deployed file.
        string? from = IronfleshConfig.LoadedFrom;
        ctx.Info("config_source", from ?? "(defaults)", ("describe", IronfleshConfig.Describe(original)),
            ("warnings", IronfleshConfig.LastWarnings.ToArray()));
        bool loaded = from != null
                      && string.Equals(Path.GetFileName(from), IronfleshConfig.FileName, StringComparison.OrdinalIgnoreCase)
                      && string.Equals(Path.GetFileName(Path.GetDirectoryName(from)), IronfleshConfig.ModuleId,
                          StringComparison.OrdinalIgnoreCase);
        ctx.True("deployed_file_loaded", loaded, ("path", from));
        ctx.Equal("deployed_file_no_warnings", 0, IronfleshConfig.LastWarnings.Count,
            ("warnings", IronfleshConfig.LastWarnings.ToArray()));
        if (from != null)
        {
            var w = new List<string>();
            BodyConfig again = IronfleshConfig.LoadFile(from, w);
            ctx.True("deployed_file_matches_active", again == original, ("reparsed", IronfleshConfig.Describe(again)),
                ("active", IronfleshConfig.Describe(original)), ("warnings", w.ToArray()));
        }

        // Part 2: a temp file whose height offset differs from the deployed one by 0.6 (works for any deployed
        // offset, including the user's +0.6).
        float testOffset = TestHeightOffset(original.HeightOffset);
        float lo = Math.Min(original.HeightOffset, testOffset), hi = Math.Max(original.HeightOffset, testOffset);
        // Unsaturated for both settings: 0 < h + lo and h + hi < 1. The window is 1 - 0.6 = 0.4 wide.
        float mid = (-lo + 1f - hi) / 2f;
        Hero? pick = Hero.AllAliveHeroes
            .Where(h => h != null && h.IsLord && b.Heights.TryGetValue(h.StringId, out float v)
                        && v + lo > 0f && v + hi < 1f)
            .OrderBy(h => Math.Abs(b.Heights[h.StringId] - mid)).ThenBy(h => h.StringId, StringComparer.Ordinal)
            .FirstOrDefault() ?? Hero.MainHero;
        if (!ctx.True("sample_found", pick != null))
            return;
        Hero sample = pick!;
        if (!ctx.True("sample_has_snapshot", b.TryGet(sample, out float height, out float build, out float weight),
                ("hero", sample.StringId)))
            return;
        bool unsaturated = height + lo > 0f && height + hi < 1f;
        ctx.Info("sample", sample.StringId, ("height", height), ("deployed_offset", original.HeightOffset),
            ("test_offset", testOffset), ("unsaturated", unsaturated));

        BodyConfig want = original with { HeightOffset = testOffset };
        string temp = Path.Combine(Path.GetTempPath(), $"ironflesh_test_{Guid.NewGuid():N}.json");
        float term0 = AsymHp.BodyTerm(sample);
        int max0 = sample.MaxHitPoints;
        float core0 = AsymHp.HeroCore(sample);   // includes the troop floor (DESIGN 4.2)
        try
        {
            File.WriteAllText(temp, Json(want));
            var warnings = new List<string>();
            BodyConfig parsed = IronfleshConfig.LoadFile(temp, warnings);
            ctx.True("temp_parsed", parsed == want, ("parsed", IronfleshConfig.Describe(parsed)),
                ("want", IronfleshConfig.Describe(want)), ("warnings", warnings.ToArray()));
            ctx.Equal("temp_no_warnings", 0, warnings.Count, ("warnings", warnings.ToArray()));

            AsymHp.Body = parsed;   // in memory only; restored in finally
            float term1 = AsymHp.BodyTerm(sample);
            float? own0 = BodyAccess.IndependentTerm(height, build, weight, original);
            float? own1 = BodyAccess.IndependentTerm(height, build, weight, parsed);
            if (own0.HasValue && own1.HasValue)
            {
                ctx.Result("term_follows_offset", own1.Value, term1, Math.Abs(own1.Value - term1) <= 1e-4f,
                    ("hero", sample.StringId), ("height", height), ("term_before", term0), ("own_before", own0.Value));
                float delta = own1.Value - own0.Value;
                ctx.Result("term_delta", delta, term1 - term0, Math.Abs(term1 - term0 - delta) <= 1e-4f,
                    ("unsaturated", unsaturated),
                    ("unsaturated_expected", (testOffset - original.HeightOffset) * original.HeightPoints));
                ctx.True("term_changed", Math.Abs(term1 - term0) > 1e-3f || original.HeightPoints == 0f || !unsaturated,
                    ("delta", term1 - term0), ("expected_delta", delta));
                // Max HP follows the change in HeroCore, not the raw term: HeroCore = max(core + Body, TroopCore), so part
                // of the term can be absorbed by the troop floor (seen in game, run 20261128-112629: term +7.2, max +6).
                // Max HP is rounded, so the change is within 1 of the core change (no other input moved).
                int max1 = sample.MaxHitPoints;
                float core1 = AsymHp.HeroCore(sample);
                ctx.Result("max_hp_follows_core", core1 - core0, max1 - max0, Math.Abs(max1 - max0 - (core1 - core0)) <= 1f,
                    ("max_before", max0), ("max_after", max1), ("core_before", core0), ("core_after", core1),
                    ("term_delta", delta));
            }
            else
            {
                ctx.Info("term_follows_offset", "skipped: normaliseHeightByGender is on", ("term_before", term0),
                    ("term_after", term1));
            }
        }
        finally
        {
            AsymHp.Body = original;
            try
            {
                File.Delete(temp);
            }
            catch (Exception)
            {
                // a leftover temp file is harmless
            }
        }
        ctx.Result("restored_term", term0, AsymHp.BodyTerm(sample), Math.Abs(AsymHp.BodyTerm(sample) - term0) <= 1e-6f);
        ctx.Equal("restored_max_hp", max0, sample.MaxHitPoints);
        ctx.True("temp_file_removed", !File.Exists(temp), ("path", temp));
    }

    private static string Json(BodyConfig c)
    {
        static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        return "{\n  \"_comment\": \"written by the IronfleshTests body_config test\",\n  \"body\": {\n"
               + $"    \"height\": {{ \"offset\": {F(c.HeightOffset)}, \"points\": {F(c.HeightPoints)} }},\n"
               + $"    \"build\": {{ \"offset\": {F(c.BuildOffset)}, \"points\": {F(c.BuildPoints)} }},\n"
               + $"    \"weight\": {{ \"offset\": {F(c.WeightOffset)}, \"points\": {F(c.WeightPoints)} }},\n"
               + $"    \"normaliseHeightByGender\": {(c.NormaliseHeightByGender ? "true" : "false")}\n"
               + "  }\n}\n";
    }
}
