using System.Globalization;
using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>
/// Readers and expected strings shared by the veteran_* tests (TESTING §5.2 Step 5). The player lines are rebuilt
/// here from English literals, not through the behaviour's TextObjects, so a localisation error ("Error at id",
/// TextObject.cs:180-188) or a changed format is caught. Verdicts are recomputed with the same pure function the
/// behaviour uses (BattleRule.Evaluate), fed from the facts the behaviour recorded, so the tests check the plumbing
/// (facts gathered, rule applied, credit written, lines printed), and the offline BattleRuleTests check the rule.
/// </summary>
internal static class VeteranAccess
{
    public const string DifficultyPrefix = "Battle difficulty:";

    public static IronfleshVeteranBehavior Require()
        => IronfleshVeteranBehavior.Instance ?? throw new InvalidOperationException("IronfleshVeteranBehavior.Instance is null");

    /// <summary>The saved counter of a hero, read from the behaviour's dictionary (0 when missing).</summary>
    public static int Count(Hero h)
    {
        IronfleshVeteranBehavior? v = IronfleshVeteranBehavior.Instance;
        return v != null && h?.StringId != null && v.Battles.TryGetValue(h.StringId, out int n) ? n : 0;
    }

    public static bool HasEntry(Hero h)
        => IronfleshVeteranBehavior.Instance?.Battles.ContainsKey(h.StringId) ?? false;

    public static string FormatD(float d) => d.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>"Battle difficulty: {D} ({LABEL})", plus " (not counted: {REASON})" when the start check fails.</summary>
    public static string DifficultyLine(in BattleOutcome pre)
        => pre.Counted
            ? $"Battle difficulty: {FormatD(pre.D)} ({AsymHp.DifficultyLabel(pre.D)})"
            : $"Battle difficulty: {FormatD(pre.D)} ({AsymHp.DifficultyLabel(pre.D)}) (not counted: {BattleRule.Reason(pre.Verdict)})";

    public static string CountedLine(int before, int after) => $"Veteran battle counted: {before} → {after}";

    public static string NotCountedLine(BattleVerdict v, float d)
        => $"Battle not counted: {BattleRule.Reason(v)} (difficulty {FormatD(d)}, {AsymHp.DifficultyLabel(d)})";

    /// <summary>Summed GetCustomStrength of one side's involved parties, the call the behaviour makes per party.</summary>
    public static float SideStrength(MapEvent me, BattleSideEnum side)
        => me.InvolvedParties.Where(p => p.Side == side).Sum(p => p.GetCustomStrength(side, me.SimulationContext));

    /// <summary>The counters of every hero in the member rosters of the given parties.</summary>
    public static Dictionary<string, int> HeroCounts(IEnumerable<PartyBase> parties)
    {
        var d = new Dictionary<string, int>();
        foreach (PartyBase p in parties)
        {
            for (int i = 0; i < p.MemberRoster.Count; i++)
            {
                Hero? h = p.MemberRoster.GetCharacterAtIndex(i)?.HeroObject;
                if (h != null)
                    d[h.StringId] = Count(h);
            }
        }
        return d;
    }

    /// <summary>The value of the "Veteran (battles)" line of the hero's max-HP explanation, or null when absent.</summary>
    public static float? BattlesLine(Hero h)
    {
        foreach (var (name, number) in GameAccess.Model.MaxHitpoints(h.CharacterObject, true).GetLines())
            if (name == ExplainedLinesTest.VetBattlesLine)
                return number;
        return null;
    }

    /// <summary>The whole battles a counted side adds with an empty fraction: 1 while GreatOddsWeight is 1.</summary>
    public static int WholeCredit(in BattleOutcome o) => o.Counted ? (int)o.Weight : 0;

    /// <summary>The record of <paramref name="me"/> among the records added since <paramref name="mark"/>, or null.</summary>
    public static BattleRecord? FindRecord(long mark, MapEvent? me)
        => me == null ? null : Require().BattlesSince(mark).LastOrDefault(r => ReferenceEquals(r.MapEvent, me));

    /// <summary>
    /// Checks one record: each side's recorded outcome equals BattleRule.Evaluate of its recorded facts, every
    /// credited hero went up by the whole credit of its side and still has that count (unless he died since), and
    /// no hero was credited on a side that did not count. Writes one result per check group.
    /// </summary>
    public static void CheckRecordConsistency(RunContext ctx, string prefix, BattleRecord r,
        IReadOnlyDictionary<string, int>? before)
    {
        foreach (BattleSideEnum side in new[] { BattleSideEnum.Defender, BattleSideEnum.Attacker })
        {
            BattleFacts f = r.Facts[(int)side];
            BattleOutcome expected = BattleRule.Evaluate(f);
            BattleOutcome actual = r.Outcomes[(int)side];
            ctx.Result($"{prefix}/{side}/verdict", expected.Verdict.ToString(), actual.Verdict.ToString(),
                expected.Verdict == actual.Verdict && Math.Abs(expected.D - actual.D) < 1e-4f
                && Math.Abs(expected.Weight - actual.Weight) < 1e-4f,
                ("d", actual.D), ("label", AsymHp.DifficultyLabel(actual.D)), ("weight", actual.Weight),
                ("hard_siege", actual.HardSiege), ("has_initial", f.HasInitial), ("f0", f.OwnInitial),
                ("e0", f.EnemyInitial), ("fallback_ratio", f.FallbackRatio), ("has_winner", f.HasWinner),
                ("casualties_total", f.TotalCasualtyStrength), ("casualties_own", f.OwnCasualtyStrength),
                ("raid", f.IsRaid), ("errand", f.IsErrand), ("siege_assault", f.IsSiegeAssault),
                ("siege_days", f.SiegeDays));
        }

        int bad = 0;
        var details = new List<string>();
        foreach (HeroCredit c in r.Credited)
        {
            BattleOutcome o = r.Outcomes[(int)c.Side];
            int whole = WholeCredit(o);
            int delta = c.After - c.Before;
            // With the underdog weight on, a carried fraction can add one more whole battle.
            bool ok = o.Counted && (delta == whole || (AsymHp.GreatOddsWeight != 1f && delta == whole + 1));
            if (before != null && before.TryGetValue(c.HeroId, out int b) && b != c.Before)
                ok = false;
            Hero? h = Hero.AllAliveHeroes.FirstOrDefault(x => x.StringId == c.HeroId);
            if (h != null && h.IsAlive && Count(h) != c.After)
                ok = false;
            if (!ok)
                bad++;
            details.Add($"{c.HeroId}:{c.Side}:{c.Before}->{c.After}" + (ok ? "" : " (bad)"));
        }
        ctx.Result(prefix + "/credits_consistent", 0, bad, bad == 0, ("credited", details.ToArray()),
            ("note", AsymHp.GreatOddsWeight == 1f
                ? "each credit adds 1 (GreatOddsWeight off)"
                : "GreatOddsWeight on: a fractional remainder may change the whole credit"));
    }
}

/// <summary>
/// The test's own F0/E0 for one MapEvent, kept the way the behaviour keeps them (DESIGN §4.3.2 "As built"): one
/// strength per party, taken with GetCustomStrength(side, SimulationContext) (MapEvent.cs:1602) when the party joins,
/// overwritten when it joins again, never subtracted. Seeded from the parties involved at the start, then fed by
/// CampaignEvents.OnPartyAddedToMapEventEvent (raised at MapEvent.cs:562), so a party that joins while campaign time
/// runs moves the expectation instead of failing the comparison. <see cref="Dispose"/> removes the listener
/// (IMbEventBase.ClearListeners, MbEvent.cs:45); call it from the test's cleanup as well.
/// </summary>
internal sealed class JoinTracker : IDisposable
{
    private readonly MapEvent _mapEvent;
    private readonly Dictionary<PartyBase, (BattleSideEnum Side, float Strength)> _parties = new();
    private bool _listening;

    public JoinTracker(MapEvent mapEvent)
    {
        _mapEvent = mapEvent;
        foreach (PartyBase p in mapEvent.InvolvedParties)
            Record(p);
        CampaignEvents.OnPartyAddedToMapEventEvent.AddNonSerializedListener(this, OnPartyAdded);
        _listening = true;
    }

    /// <summary>Joins seen after the start (a rejoin counts again).</summary>
    public int LateJoins { get; private set; }

    public IReadOnlyList<string> Parties
        => _parties.Select(kv => $"{kv.Key.Id}:{kv.Value.Side}:{kv.Value.Strength:0.###}").ToArray();

    public float Side(BattleSideEnum side) => _parties.Values.Where(v => v.Side == side).Sum(v => v.Strength);

    /// <summary>Exceptions thrown inside the listener (caught: they would propagate into the campaign loop).</summary>
    public string? Error { get; private set; }

    private void OnPartyAdded(PartyBase party)
    {
        try
        {
            if (party == null || party.MapEvent != _mapEvent)
                return;
            Record(party);
            LateJoins++;
        }
        catch (Exception ex)
        {
            Error ??= ex.GetType().Name + ": " + ex.Message;
        }
    }

    private void Record(PartyBase p)
    {
        BattleSideEnum side = p.Side;
        if (side == BattleSideEnum.Defender || side == BattleSideEnum.Attacker)
            _parties[p] = (side, p.GetCustomStrength(side, _mapEvent.SimulationContext));
    }

    public void Dispose()
    {
        if (!_listening)
            return;
        _listening = false;
        CampaignEvents.OnPartyAddedToMapEventEvent.ClearListeners(this);
    }
}
