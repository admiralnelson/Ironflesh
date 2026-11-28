using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// Explanation lines (TESTING §5.1). TextObject.ToString swallows errors and returns "Error at id: ..."
/// (TextObject.cs:180-188), so the exact strings are asserted. ExplainedNumber.GetLines lists the base line first,
/// then the Add lines (ExplainedNumber.cs:37-57, 161-167). The Veteran lines appear only when their term is nonzero:
/// "Veteran (experience)" for TotalXp > 0, "Veteran (battles)" for VeteranBattles(BattleCount) > 0 (since PLAN step 5:
/// lords from their age seed, the main hero not right after character creation, where his count is 0).
/// </summary>
internal sealed class ExplainedLinesTest : SingleStepTest
{
    public const string CoreLine = "Constitution";
    public const string VetXpLine = "Veteran (experience)";
    public const string VetBattlesLine = "Veteran (battles)";

    public override string Name => "explained_lines";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        if (Hero.MainHero != null)
            CheckHero(ctx, "main_hero", Hero.MainHero);

        // The lord with the most experience, so the Veteran (experience) line is exercised for sure.
        Hero? veteran = Hero.AllAliveHeroes.Where(h => h != null && h.IsLord && h.HeroDeveloper != null)
            .OrderByDescending(h => h.HeroDeveloper.TotalXp).FirstOrDefault();
        if (veteran != null)
            CheckHero(ctx, "top_xp_lord", veteran);
        else
            ctx.True("top_xp_lord_exists", false);

        CharacterObject? looter = CharacterObject.Find("looter");
        if (looter != null)
        {
            var lines = Lines(looter);
            ctx.Result("looter:first_line", CoreLine, lines.FirstOrDefault().name, lines.Count > 0 && lines[0].name == CoreLine,
                ("lines", Describe(lines)));
        }
    }

    private static void CheckHero(RunContext ctx, string label, Hero h)
    {
        CharacterObject c = h.CharacterObject;
        var lines = Lines(c);
        string[] names = lines.Select(l => l.name).ToArray();
        object described = Describe(lines);

        ctx.Result(label + ":first_line", CoreLine, names.FirstOrDefault(), names.Length > 0 && names[0] == CoreLine,
            ("hero", h.StringId), ("lines", described));

        int totalXp = h.HeroDeveloper?.TotalXp ?? 0;
        bool wantXp = AsymHp.VeteranXp(totalXp) > 0f;
        ctx.Result(label + ":veteran_experience_line", wantXp, names.Contains(VetXpLine), wantXp == names.Contains(VetXpLine),
            ("total_xp", totalXp));

        bool wantBattles = AsymHp.VeteranBattles(AsymHp.BattleCount(h)) > 0f;
        ctx.Result(label + ":veteran_battles_line", wantBattles, names.Contains(VetBattlesLine),
            wantBattles == names.Contains(VetBattlesLine));

        // No line text may be a swallowed localisation error.
        string? broken = names.FirstOrDefault(n => n == null || n.StartsWith("Error", StringComparison.Ordinal));
        ctx.True(label + ":no_error_text", broken == null, ("broken", broken));

        // With descriptions the result must not change.
        float with = GameAccess.Model.MaxHitpoints(c, true).ResultNumber;
        float without = GameAccess.Model.MaxHitpoints(c, false).ResultNumber;
        ctx.Result(label + ":same_result", without, with, with == without);
    }

    private static List<(string name, float number)> Lines(CharacterObject c)
        => GameAccess.Model.MaxHitpoints(c, true).GetLines();

    private static object Describe(List<(string name, float number)> lines)
        => lines.Select(l => new Dictionary<string, object> { ["name"] = l.name, ["number"] = l.number }).ToArray();
}
