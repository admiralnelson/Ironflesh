using System.Reflection;
using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>
/// Targeted wounded-cache resync (PLAN step 4, DESIGN §5.2 row 2). With the scaled limit on, the wounded limit moves
/// with max HP, but TroopRoster._totalWoundedHeroes (TroopRoster.cs:29, read by TotalWoundedHeroes at :55) only
/// changes on an HP write that crosses the limit (Hero.cs:392-399, TroopRoster.cs:632-636).
/// <list type="number">
/// <item>Natural desync: a party lord at limit + 1 HP gets a higher best melee skill through Hero.SetSkillValue
/// (Hero.cs:1274-1277, no event, no HP write), which raises max HP and the limit, so the lord becomes wounded with a
/// stale cache. WoundedCacheResync.ResyncParty must fix the count.</item>
/// <item>Forced desync: the private cache field is set one too high by reflection, then resynced.</item>
/// </list>
/// The lord is put back to full HP and its old skill afterwards, in an order that keeps the cache right.
/// </summary>
internal sealed class WoundedCacheResyncTest : SingleStepTest
{
    public const string CacheField = "_totalWoundedHeroes";
    /// <summary>+150 best melee is +8 core HP (0.8·150/15), so the 20% limit rises by at least 1.</summary>
    public const int SkillBump = 150;

    public override string Name => "wounded_cache_resync";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        ctx.True("scaled_flag_on", AsymHp.ScaledWoundedLimit);
        ctx.True("resync_available", WoundedCacheResync.Available);

        Hero? hero = Hero.AllAliveHeroes
            .Where(h => h != null && h.IsLord && h != Hero.MainHero && !h.IsWounded && h.CharacterObject != null
                        && h.PartyBelongedTo != null && h.PartyBelongedTo != MobileParty.MainParty
                        && h.PartyBelongedToAsPrisoner == null)
            .OrderBy(h => h.StringId, StringComparer.Ordinal)
            .FirstOrDefault();
        if (!ctx.True("party_lord_found", hero != null))
            return;

        PartyBase party = hero!.PartyBelongedTo.Party;
        TroopRoster roster = party.MemberRoster;
        int max0 = hero.MaxHitPoints;
        int limit0 = AsymHp.WoundedLimit(max0);
        ctx.Equal("wounded_limit_scaled", limit0, GameAccess.Model.WoundedHitPointLimit(hero),
            ("hero", hero.StringId), ("max_hit_points", max0));
        ctx.Equal("hero_wounded_health_limit", limit0, hero.WoundedHealthLimit);

        // ---- 1. natural desync: raise max HP without an HP write ----
        hero.HitPoints = limit0 + 1;   // from above the limit: no crossing, no event
        SkillObject skill = BestMeleeSkill(hero);
        int oldSkill = hero.GetSkillValue(skill);
        hero.SetSkillValue(skill, oldSkill + SkillBump);
        int max1 = hero.MaxHitPoints;
        int limit1 = AsymHp.WoundedLimit(max1);
        ctx.True("max_hp_raised", max1 > max0, ("max_before", max0), ("max_after", max1), ("skill", skill.StringId));
        ctx.True("wounded_without_hp_write", hero.IsWounded, ("hit_points", hero.HitPoints), ("limit_after", limit1));
        ctx.Info("stale_before_resync", roster.TotalWoundedHeroes, ("manual", ManualCount(roster)),
            ("party", party.Id));

        int changed = WoundedCacheResync.ResyncParty(party);
        ctx.Equal("natural:roster_matches", ManualCount(roster), roster.TotalWoundedHeroes,
            ("changed_rosters", changed), ("party", party.Id));

        // Restore: heal first while the limit is still raised (a crossing write keeps the cache right), then the
        // skill, then clamp down to the old max (no crossing).
        hero.HitPoints = max1;
        hero.SetSkillValue(skill, oldSkill);
        hero.HitPoints = hero.MaxHitPoints;
        ctx.Equal("restored:roster_matches", ManualCount(roster), roster.TotalWoundedHeroes,
            ("hit_points", hero.HitPoints), ("max_hit_points", hero.MaxHitPoints));

        // ---- 2. forced desync by reflection ----
        FieldInfo? field = typeof(TroopRoster).GetField(CacheField, BindingFlags.Instance | BindingFlags.NonPublic);
        if (!ctx.True("cache_field_found", field != null && field.FieldType == typeof(int), ("field", CacheField)))
            return;
        int manual = ManualCount(roster);
        field!.SetValue(roster, manual + 1);
        ctx.Equal("forced:desynced", manual + 1, roster.TotalWoundedHeroes);
        int forcedChanged = WoundedCacheResync.ResyncParty(party);
        ctx.Equal("forced:roster_matches", manual, roster.TotalWoundedHeroes, ("party", party.Id));
        ctx.True("forced:reported_change", forcedChanged >= 1, ("changed_rosters", forcedChanged));
    }

    private static SkillObject BestMeleeSkill(Hero h)
        => new[] { DefaultSkills.OneHanded, DefaultSkills.TwoHanded, DefaultSkills.Polearm }
            .OrderByDescending(h.GetSkillValue).First();

    /// <summary>Heroes with IsWounded in the roster, counted from its elements.</summary>
    private static int ManualCount(TroopRoster roster)
    {
        int n = 0;
        foreach (TroopRosterElement e in roster.GetTroopRoster())
            if (e.Character != null && e.Character.IsHero && e.Character.HeroObject.IsWounded)
                n++;
        return n;
    }
}
