using System.Reflection;
using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// Old-save clamp, simulated (PLAN step 4, DESIGN §5.2 row 5): a living lord's stored health is forced above its max
/// by writing the private Hero._health field (CS/Hero.cs:87), the way a save made with vanilla 100+ HP loads, since
/// the HitPoints setter would clamp the write (Hero.cs:377-392). Then AsymHpCampaignBehavior.ClampAllHeroes, the
/// method the session-launch and daily listeners call, must bring it back to MaxHitPoints. The campaign is
/// discarded after the run, so nothing is restored.
/// </summary>
internal sealed class HpClampTest : SingleStepTest
{
    public const string HealthField = "_health";
    public const int Excess = 25;

    public override string Name => "hp_clamp";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        FieldInfo? field = typeof(Hero).GetField(HealthField, BindingFlags.Instance | BindingFlags.NonPublic);
        if (!ctx.True("health_field_found", field != null && field.FieldType == typeof(int),
                ("field", HealthField), ("type", field?.FieldType.FullName)))
            return;

        Hero? hero = Hero.AllAliveHeroes
            .Where(h => h != null && h.IsLord && h != Hero.MainHero && h.CharacterObject != null && !h.IsWounded)
            .OrderBy(h => h.StringId, StringComparer.Ordinal)
            .FirstOrDefault();
        if (!ctx.True("lord_found", hero != null))
            return;

        int max = hero!.MaxHitPoints;
        field!.SetValue(hero, max + Excess);
        ctx.Result("forced_above_max", max + Excess, hero.HitPoints, hero.HitPoints == max + Excess,
            ("hero", hero.StringId), ("max_hit_points", max));

        int clamped = AsymHpCampaignBehavior.ClampAllHeroes();
        ctx.True("clamp_counted_it", clamped >= 1, ("clamped", clamped));
        ctx.Equal("clamped_to_max", hero.MaxHitPoints, hero.HitPoints, ("hero", hero.StringId));
        ctx.True("not_wounded_by_clamp", !hero.IsWounded, ("wounded_limit", hero.WoundedHealthLimit));
    }
}
