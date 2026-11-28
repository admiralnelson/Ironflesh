using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;

namespace IronfleshTests.Tests;

/// <summary>
/// A dead hero's entries are removed (DESIGN §4.3.5, TESTING §5.2 checklist "dead hero's entries removed"): a lord
/// with a seeded count is killed with KillCharacterAction.ApplyByMurder (Actions/KillCharacterAction.cs:148-151 →
/// ApplyInternal :32), which calls MakeDead (:102) and then raises HeroKilledEvent (:113). The victim is chosen
/// so the action really kills at once: not the player, not a clan leader (no succession or king election), not in a
/// party that is in a map event or siege (those only get a death mark, :47-50), not a player companion, not a child.
/// The first such lord by StringId, preferring one who leads no party.
/// </summary>
internal sealed class VeteranDeathCleanupTest : SingleStepTest
{
    public override string Name => "veteran_death_cleanup";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        IronfleshVeteranBehavior v = VeteranAccess.Require();
        Hero? victim = Hero.AllAliveHeroes
            .Where(h => h != null && h.IsLord && !h.IsChild && h != Hero.MainHero && !h.IsPlayerCompanion
                        && h.Clan != null && h.Clan != Clan.PlayerClan && h.Clan.Leader != h
                        && (h.PartyBelongedTo == null
                            || (h.PartyBelongedTo.MapEvent == null && h.PartyBelongedTo.SiegeEvent == null))
                        && VeteranAccess.Count(h) > 0)
            .OrderBy(h => h.PartyBelongedTo?.LeaderHero == h ? 1 : 0)
            .ThenBy(h => h.StringId, StringComparer.Ordinal)
            .FirstOrDefault();
        if (!ctx.True("victim_found", victim != null))
            return;

        Hero h0 = victim!;
        string id = h0.StringId;
        int count = VeteranAccess.Count(h0);
        int entries = v.Battles.Count;
        ctx.Info("victim", id, ("count", count), ("clan", h0.Clan?.StringId), ("leads_party", h0.PartyBelongedTo?.LeaderHero == h0),
            ("age", h0.Age), ("fraction_entry", v.Fractions.ContainsKey(id)));

        IronfleshBodyBehavior body = BodyAccess.Require();
        ctx.True("body_entry_before", body.Heights.ContainsKey(id), ("hero", id));

        KillCharacterAction.ApplyByMurder(h0, null, showNotification: false);

        ctx.True("victim_dead", !h0.IsAlive, ("death_mark", h0.DeathMark.ToString()));
        ctx.True("battles_entry_removed", !v.Battles.ContainsKey(id), ("hero", id));
        ctx.True("fraction_entry_removed", !v.Fractions.ContainsKey(id), ("hero", id));
        ctx.Equal("provider_returns_zero", 0, AsymHp.BattleCount(h0), ("hero", id));
        ctx.Equal("one_entry_less", entries - 1, v.Battles.Count, ("before", entries));
        // PLAN step 6: the body snapshot is removed on the same event.
        ctx.True("body_entries_removed", !body.Heights.ContainsKey(id) && !body.Builds.ContainsKey(id)
                                          && !body.Weights.ContainsKey(id), ("hero", id));
    }
}
