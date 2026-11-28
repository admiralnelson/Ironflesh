using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;

namespace IronfleshTests.Tests;

/// <summary>
/// Every roster's cached TotalWoundedHeroes (TroopRoster.cs:29,55) equals a manual count of heroes with IsWounded,
/// after a resync (PLAN step 4, DESIGN §5.2 row 2). Also logs the resync time, since it runs hourly.
/// </summary>
internal sealed class WoundedCacheSyncTest : SingleStepTest
{
    public override string Name => "wounded_cache_sync";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        ctx.True("resync_available", WoundedCacheResync.Available);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int changed = WoundedCacheResync.ResyncAll();
        ctx.Info("resync_all", changed, ("ms", clock.Elapsed.TotalMilliseconds));

        int rosters = 0, mismatches = 0;
        foreach (MobileParty mobile in MobileParty.All)
            Compare(ctx, mobile?.Party, ref rosters, ref mismatches);
        foreach (Settlement settlement in Settlement.All)
            Compare(ctx, settlement?.Party, ref rosters, ref mismatches);
        ctx.Equal("roster_mismatches", 0, mismatches, ("rosters_with_heroes", rosters));
    }

    private static void Compare(RunContext ctx, PartyBase? party, ref int rosters, ref int mismatches)
    {
        if (party == null)
            return;
        foreach (TroopRoster? roster in new[] { party.MemberRoster, party.PrisonRoster })
        {
            if (roster == null || roster.TotalHeroes == 0)
                continue;
            rosters++;
            int manual = 0;
            foreach (TroopRosterElement e in roster.GetTroopRoster())
                if (e.Character != null && e.Character.IsHero && e.Character.HeroObject.IsWounded)
                    manual++;
            if (manual != roster.TotalWoundedHeroes)
            {
                mismatches++;
                if (mismatches <= 10)
                    ctx.Result("roster", manual, roster.TotalWoundedHeroes, false, ("party", party.Id));
            }
        }
    }
}
