using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;

namespace IronfleshTests.Tests;

/// <summary>
/// A dead hero's body entries are removed (DESIGN §4.4.3; StringIds of dead heroes can be reused). A lord with a body
/// snapshot that the action kills at once (<see cref="BodyAccess.PickKillableLord"/>) is killed with
/// KillCharacterAction.ApplyByMurder (Actions/KillCharacterAction.cs:148-151 → ApplyInternal :32, MakeDead :102,
/// HeroKilledEvent :113). Runs after veteran_death_cleanup, so it kills a second lord. Asserts: the lord had height,
/// build and weight entries, is dead afterwards, has none of the three entries, the three dictionaries are one entry
/// shorter, and the behaviour reports no snapshot for him.
/// </summary>
internal sealed class BodyDeathCleanupTest : SingleStepTest
{
    public override string Name => "body_death_cleanup";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        IronfleshBodyBehavior b = BodyAccess.Require();
        Hero? victim = BodyAccess.PickKillableLord(h => b.Heights.ContainsKey(h.StringId)
                                                         && b.Builds.ContainsKey(h.StringId)
                                                         && b.Weights.ContainsKey(h.StringId));
        if (!ctx.True("victim_found", victim != null))
            return;

        Hero h0 = victim!;
        string id = h0.StringId;
        int heights = b.Heights.Count, builds = b.Builds.Count, weights = b.Weights.Count;
        ctx.Info("victim", id, ("clan", h0.Clan?.StringId), ("leads_party", h0.PartyBelongedTo?.LeaderHero == h0),
            ("height", b.Heights[id]), ("build", b.Builds[id]), ("weight", b.Weights[id]), ("term", BodyAccess.Term(h0)));

        KillCharacterAction.ApplyByMurder(h0, null, showNotification: false);

        ctx.True("victim_dead", !h0.IsAlive, ("death_mark", h0.DeathMark.ToString()));
        ctx.True("height_removed", !b.Heights.ContainsKey(id), ("hero", id));
        ctx.True("build_removed", !b.Builds.ContainsKey(id), ("hero", id));
        ctx.True("weight_removed", !b.Weights.ContainsKey(id), ("hero", id));
        ctx.True("one_entry_less", b.Heights.Count == heights - 1 && b.Builds.Count == builds - 1
                                   && b.Weights.Count == weights - 1,
            ("heights", $"{heights}->{b.Heights.Count}"), ("builds", $"{builds}->{b.Builds.Count}"),
            ("weights", $"{weights}->{b.Weights.Count}"));
        ctx.True("no_snapshot_reported", !b.TryGet(h0, out _, out _, out _), ("hero", id));
    }
}
