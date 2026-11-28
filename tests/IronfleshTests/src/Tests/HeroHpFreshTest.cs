using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace IronfleshTests.Tests;

/// <summary>
/// Hero HP on a fresh campaign (TESTING §5.1): for the main hero and every living lord, Hero.MaxHitPoints
/// (CS/Hero.cs:375) equals the pure AsymHp formulas fed from the hero's own level, attributes, skills, TotalXp and
/// the wrapped model's perks, the Veteran battle count (PLAN step 5) and the body snapshot (PLAN step 6), both read from
/// the behaviours' dictionaries. No cap:
/// values above 100 are allowed. Only mismatches, the main hero and the totals are written, to keep the file short.
/// </summary>
internal sealed class HeroHpFreshTest : SingleStepTest
{
    public override string Name => "hero_hp_fresh";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        // Since PLAN step 5 the Veteran behaviour sets the battle provider; the count is read from its saved
        // dictionary here, not through the AsymHp.BattleCount adapter.
        ctx.True("battle_provider_set", AsymHp.BattleCountProvider != null);
        ctx.True("veteran_behaviour_present", IronfleshVeteranBehavior.Instance != null);
        ctx.True("body_provider_set", AsymHp.BodyTermProvider != null);
        ctx.True("body_behaviour_present", IronfleshBodyBehavior.Instance != null);

        var heroes = new List<Hero>();
        if (Hero.MainHero != null)
            heroes.Add(Hero.MainHero);
        heroes.AddRange(Hero.AllAliveHeroes.Where(h => h != null && h.IsLord && h != Hero.MainHero));

        int checkedCount = 0, mismatches = 0, mbMismatches = 0, maxDiff = 0, over100 = 0, maxHp = 0;
        string maxDiffHero = "", maxHpHero = "";
        foreach (Hero h in heroes)
        {
            (int expected, Dictionary<string, object> inputs) = Expected(h);
            int actual = h.MaxHitPoints;
            int diff = Math.Abs(actual - expected);
            checkedCount++;
            if (actual > 100) over100++;
            if (actual > maxHp) { maxHp = actual; maxHpHero = h.StringId; }
            if (diff > maxDiff) { maxDiff = diff; maxDiffHero = h.StringId; }
            if (diff != 0) mismatches++;

            // Ironflesh's adapter against the independent probe (GameAccess.MightyBlowShare).
            float adapterMb = AsymHp.MightyBlowShare(h.CharacterObject);
            float probeMb = GameAccess.MightyBlowShare(h.CharacterObject);
            bool mbOk = Math.Abs(adapterMb - probeMb) <= 1e-4f;
            if (!mbOk) mbMismatches++;
            if (!mbOk || h == Hero.MainHero)
            {
                ctx.Result("mighty_blow/" + (h == Hero.MainHero ? "main_hero" : h.StringId), probeMb, adapterMb, mbOk,
                    ("hero", h.StringId));
            }

            if (diff != 0 || h == Hero.MainHero)
            {
                ctx.Equal(h == Hero.MainHero ? "main_hero" : h.StringId, expected, actual,
                    ("hero", h.StringId), ("inputs", inputs));
            }
        }

        ctx.True("heroes_checked", checkedCount > 1, ("count", checkedCount));
        ctx.Result("all_heroes_match", 0, mismatches, mismatches == 0,
            ("count", checkedCount), ("max_diff", maxDiff), ("max_diff_hero", maxDiffHero));
        ctx.Result("mighty_blow_adapter_matches", 0, mbMismatches, mbMismatches == 0, ("count", checkedCount));
        ctx.Info("no_cap", over100, ("max_hp", maxHp), ("max_hp_hero", maxHpHero),
            ("note", "number of heroes above 100 HP; >0 is allowed (no cap)"));
    }

    /// <summary>
    /// The same sum, in the same order, as AsymHpCharacterStatsModel.MaxHitpoints: core, then the perk share,
    /// then the two Veteran terms, floored at 1 and rounded by CharacterObject.MaxHitPoints (MathF.Round).
    /// </summary>
    private static (int, Dictionary<string, object>) Expected(Hero h)
    {
        CharacterObject c = h.CharacterObject;
        bool presence = AsymHp.PresenceEnabled;
        int level = c.Level;
        int vigor = h.GetAttributeValue(DefaultCharacterAttributes.Vigor);
        int endurance = h.GetAttributeValue(DefaultCharacterAttributes.Endurance);
        int social = presence ? h.GetAttributeValue(DefaultCharacterAttributes.Social) : 0;
        int best = GameAccess.BestMelee(h);
        int leadership = h.GetSkillValue(DefaultSkills.Leadership);
        float body = BodyAccess.Term(h);   // PLAN step 6: stored raw sliders + ironflesh.json, 0 without a snapshot
        int battles = VeteranAccess.Count(h);   // PLAN step 5: the behaviour's dictionary, 0 when missing
        int totalXp = h.HeroDeveloper?.TotalXp ?? 0;

        float core = AsymHp.HeroCore(level, vigor, endurance, best, leadership, body, social, presence);
        float basePerks = GameAccess.BasePerkTotal(c);
        float mightyBlow = GameAccess.MightyBlowShare(c);
        float perkShare = AsymHp.HeroPerkShare(basePerks, mightyBlow);
        float vetXp = AsymHp.VeteranXp(totalXp);
        float vetBattles = AsymHp.VeteranBattles(battles);

        // The model guards with != 0 / > 0, then ExplainedNumber.Add drops |v| <= 1e-5. All three terms are >= 0,
        // so the game-side 1e-5 skip is the only one that matters.
        float sum = core;
        sum = GameAccess.AddLikeExplainedNumber(sum, perkShare);
        sum = GameAccess.AddLikeExplainedNumber(sum, vetXp);
        sum = GameAccess.AddLikeExplainedNumber(sum, vetBattles);
        int expected = MathF.Round(Math.Max(1f, sum));

        var inputs = new Dictionary<string, object>
        {
            ["level"] = level, ["vigor"] = vigor, ["endurance"] = endurance, ["best_melee"] = best,
            ["leadership"] = leadership, ["body"] = body, ["social"] = social, ["presence"] = presence, ["total_xp"] = totalXp,
            ["core"] = core, ["base_perks"] = basePerks, ["mighty_blow"] = mightyBlow, ["perk_share"] = perkShare,
            ["vet_xp"] = vetXp, ["battles"] = battles, ["vet_battles"] = vetBattles, ["sum"] = sum,
        };
        return (expected, inputs);
    }
}
