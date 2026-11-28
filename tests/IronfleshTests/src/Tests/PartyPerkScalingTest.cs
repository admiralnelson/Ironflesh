using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;

namespace IronfleshTests.Tests;

/// <summary>
/// Party-perk scaling (PLAN step 3, DESIGN §5.2 row 3), checked in the game process: the HealthLimit that
/// AsymHpMissionLogic writes for a campaign troop agent (ScaledTroopHealthLimit) equals the pure
/// round(AsymHp.ScalePartyPerkBonus(base, limit)), on representative values and on real troop bases. This does not
/// open a battle: a campaign-battle test that reads real agents (troop HealthLimit and Health, hero agents at
/// MaxHitPoints()) needs CampaignDriver (TESTING §3.6) and is future work (TESTING §5.2).
/// </summary>
internal sealed class PartyPerkScalingTest : SingleStepTest
{
    /// <summary>Flat Sandbox perk bonuses to try: none, one perk (+5), several, every foot perk (+28, DESIGN §4.1).</summary>
    public static readonly int[] Bonuses = { 0, 5, 10, 18, 28 };

    public override string Name => "party_perk_scaling";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        // DESIGN §4.1 example: a 45-HP troop with +28 gets 45 + 28·0.45 = 57.6 -> 58.
        ctx.Result("design_example", 58f, AsymHpMissionLogic.ScaledTroopHealthLimit(45f, 73f),
            AsymHpMissionLogic.ScaledTroopHealthLimit(45f, 73f) == 58f);
        // A limit below the base (an earlier behaviour lowered it) is left alone.
        ctx.Result("below_base_unchanged", 40f, AsymHpMissionLogic.ScaledTroopHealthLimit(45f, 40f),
            AsymHpMissionLogic.ScaledTroopHealthLimit(45f, 40f) == 40f);

        int checkedCount = 0, mismatches = 0;
        var bases = new List<(string Label, float Base)>();
        for (int b = (int)AsymHp.TroopMin; b <= (int)AsymHp.TroopMax; b += 5)
            bases.Add(("base_" + b, b));
        CharacterObject? looter = CharacterObject.Find("looter");
        if (looter != null)
            bases.Add(("looter", looter.MaxHitPoints()));

        foreach (var (label, baseHp) in bases)
        {
            foreach (int bonus in Bonuses)
            {
                float limit = baseHp + bonus;
                float expected = bonus == 0 ? limit : MathF.Round(AsymHp.ScalePartyPerkBonus(baseHp, limit));
                float actual = AsymHpMissionLogic.ScaledTroopHealthLimit(baseHp, limit);
                checkedCount++;
                bool ok = actual == expected && actual >= baseHp && actual <= limit;
                if (!ok)
                {
                    mismatches++;
                    ctx.Result($"{label}+{bonus}", expected, actual, false, ("base", baseHp), ("limit", limit));
                }
            }
        }
        ctx.Equal("scaling_mismatches", 0, mismatches, ("checked", checkedCount));
        ctx.Info("campaign_battle", "not run", ("note", "real campaign-battle agent test needs CampaignDriver (future work)"));
    }
}
