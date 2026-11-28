using System.Diagnostics;
using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>
/// An AI-vs-AI battle (TESTING §3.6 "AI vs AI", §5.2 Step 5): a looter party, sized to about the strength of a
/// lord's party, is spawned on that party and attacks it with StartBattleAction.ApplyStartBattle
/// (Actions/StartBattleAction.cs:107-110 → ApplyInternal :13-36, which creates the map event through
/// EncounterModel.CreateMapEventComponentForEncounter). Looters are a bandit clan; the lord's faction must be at war
/// with them (FactionManager.IsAtWarAgainstFaction, FactionManager.cs:128-141; DefaultDiplomacyModel.IsAtConstantWar,
/// :1019-1028), otherwise MapEvent.Update ends the event diplomatically (MapEvent.cs:767-769), so this is checked
/// before the start. Campaign time then runs in UnstoppableFastForward (Campaign.cs:362-374) until the behaviour has
/// a record of this MapEvent (it is written from MapEventEnded, MapEvent.cs:1476).
/// <para>
/// Asserts: the behaviour captured F0/E0 equal to the test's own per-side GetCustomStrength sums at the start, and
/// the recorded F0/E0 equal to those sums plus every party that joined while time ran (<see cref="JoinTracker"/>); each
/// side's recorded verdict equals BattleRule.Evaluate of its recorded facts; the record is not a player event and
/// the main hero did not fight; the lord is credited exactly when his side counted and he is still alive, with his
/// count +1 (or his entry gone if he died in the battle); every credit is +1 from the count the test captured; the
/// lord's "Veteran (battles)" line follows his count (his max HP is logged with the expected change of that term).
/// The cleanup always stops time, removes the join listener, undoes the main party's IgnoreForHours, finishes a
/// player encounter that opened while time ran, ends the map event if it is still running and removes the looters.
/// </para>
/// </summary>
internal sealed class VeteranAiBattleTest : ITest, ITestCleanup
{
    public const string LooterPartyId = "ironflesh_test_ai_looters";
    public const int LooterBatch = 10;
    public const int MaxLooters = 400;
    /// <summary>The looters aim at this share of the lord party's strength, so D for the lord side is near 1.</summary>
    public const float LooterStrengthShare = 1.0f;
    public const int MinLordPartyHealthy = 10;
    /// <summary>The lord party must be this many encounter-joining radii away from the main party.</summary>
    public const float MinDistanceInJoinRadii = 6f;
    /// <summary>Other parties ignore the main party this long while time runs (MobileParty.IgnoreForHours).</summary>
    public const float MainPartyIgnoreHours = 72f;
    public const double BattleTimeoutSeconds = 240;
    public const double ReportMarginSeconds = 5;
    public const float StrengthTolerance = 1e-3f;

    public string Name => "veteran_ai_battle";
    public TestSetup Setup => TestSetup.NewCampaign;
    public double TimeoutSeconds => 360;

    private sealed class State
    {
        public IronfleshVeteranBehavior Behaviour = null!;
        public MobileParty? LordParty, Looters;
        public Hero? Lord;
        public MapEvent? Battle;
        public long BattleMark;
        public Dictionary<string, int> HeroesBefore = new();
        public int LordBefore, LordMaxHpBefore;
        public float? LordLineBefore;
        public float OwnStart, EnemyStart, CapturedDef, CapturedAtt;
        public bool Captured;
        public float SpeedBefore;
        public bool TimeStarted;
        public int TimeReapplied;
        public JoinTracker? Joins;
        public bool MainPartyIgnored;
    }

    private State _s = new();

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = _s = new State();
        yield return Step.Once("prepare_and_start", () => PrepareAndStart(ctx, s));
        yield return WaitBattleEnd(ctx, s);
        yield return Step.Once("stop_time", () =>
        {
            CampaignBattleDriver.StopTime(ctx);
            s.Joins?.Dispose();
        });
        yield return Step.Once("assert", () => Assert(ctx, s));
    }

    public IEnumerable<Step> CreateCleanupSteps(RunContext ctx)
    {
        yield return Step.Once("cleanup", () =>
        {
            State s = _s;
            s.Joins?.Dispose();
            if (Campaign.Current == null)
                return;
            if (s.TimeStarted)
                Campaign.Current.SpeedUpMultiplier = s.SpeedBefore;
            CampaignBattleDriver.StopTime(ctx);
            // Undo IgnoreForHours (MobileParty.cs:2638-2646): ShouldBeIgnored tests _ignoredUntilTime.IsFuture
            // (:1047-1052), which Now is not, so later tests and the saved game see the main party as before.
            bool unignored = false;
            if (s.MainPartyIgnored && MobileParty.MainParty != null)
            {
                MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Now);
                unignored = true;
            }
            // An encounter some party opened with the player while time ran (wait_battle_end fails on it). Finish
            // closes its menu (PlayerEncounter.cs:854-858) and leaves or finalises its map event (:849-901).
            bool encounterFinished = false;
            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.Finish();
                encounterFinished = true;
            }
            ctx.Info("cleanup_main_party", unignored, ("player_encounter_finished", encounterFinished));
            MapEvent? me = s.Battle;
            bool finalized = false;
            if (me != null && !me.IsFinalized)
            {
                me.FinalizeEvent();   // the battle did not end in time (MapEvent.cs:1449-1452)
                finalized = true;
            }
            bool destroyed = false;
            if (s.Looters != null && s.Looters.IsActive && s.Looters.MapEvent == null)
            {
                DestroyPartyAction.Apply(null, s.Looters);
                destroyed = true;
            }
            ctx.Info("cleanup", true, ("map_event_finalized_here", finalized), ("looters_destroyed", destroyed),
                ("time", Campaign.Current.TimeControlMode.ToString()));
        });
    }

    private static void PrepareAndStart(RunContext ctx, State s)
    {
        if (!(GameStateManager.Current?.ActiveState is MapState))
            throw new InvalidOperationException("MapState is not active");
        if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null)
            throw new InvalidOperationException("the player is in an encounter or map event");
        CampaignBattleDriver.StopTime(ctx);
        s.Behaviour = VeteranAccess.Require();

        Clan looterClan = CampaignBattleDriver.LooterClan();
        MobileParty lordParty = PickLordParty(looterClan)
                                ?? throw new InvalidOperationException("no free lord party at war with looters found");
        Hero lord = lordParty.LeaderHero;
        s.LordParty = lordParty;
        s.Lord = lord;

        // Size the looters to the lord party's strength (MilitaryPowerModel through GetCustomStrength).
        float target = LooterStrengthShare
                       * lordParty.Party.GetCustomStrength(BattleSideEnum.Defender, MapEvent.PowerCalculationContext.PlainBattle);
        MobileParty looters = CampaignBattleDriver.SpawnLooters(LooterPartyId, 0, lordParty.Position);
        s.Looters = looters;
        CharacterObject looter = CharacterObject.Find(CampaignBattleDriver.LooterTroopId)!;
        while (looters.MemberRoster.TotalManCount < MaxLooters
               && looters.Party.GetCustomStrength(BattleSideEnum.Attacker, MapEvent.PowerCalculationContext.PlainBattle) < target)
            looters.MemberRoster.AddToCounts(looter, LooterBatch);

        s.HeroesBefore = VeteranAccess.HeroCounts(new[] { lordParty.Party, looters.Party });
        s.LordBefore = VeteranAccess.Count(lord);
        s.LordMaxHpBefore = lord.MaxHitPoints;
        s.LordLineBefore = VeteranAccess.BattlesLine(lord);
        s.BattleMark = s.Behaviour.BattlesEvaluated;

        // MobileParty.IgnoreForHours (MobileParty.cs:2638-2641), as PlayerEncounter.ProtectPlayerSide uses it, so no
        // party starts an encounter with the player while time runs.
        MobileParty.MainParty.IgnoreForHours(MainPartyIgnoreHours);
        s.MainPartyIgnored = true;

        StartBattleAction.ApplyStartBattle(looters, lordParty);
        MapEvent battle = lordParty.MapEvent ?? throw new InvalidOperationException("no map event after ApplyStartBattle");
        s.Battle = battle;
        ctx.Result("ai_event_not_player", false, battle.IsPlayerMapEvent, !battle.IsPlayerMapEvent);

        s.OwnStart = VeteranAccess.SideStrength(battle, BattleSideEnum.Defender);
        s.EnemyStart = VeteranAccess.SideStrength(battle, BattleSideEnum.Attacker);
        s.Captured = s.Behaviour.TryGetInitial(battle, out s.CapturedDef, out s.CapturedAtt);
        s.Joins = new JoinTracker(battle);   // follows parties that join while time runs
        ctx.True("initial_captured", s.Captured);
        ctx.Result("initial_defender_matches", s.OwnStart, s.CapturedDef, Near(s.OwnStart, s.CapturedDef));
        ctx.Result("initial_attacker_matches", s.EnemyStart, s.CapturedAtt, Near(s.EnemyStart, s.CapturedAtt));

        ctx.Stage("veteran_ai_battle_start", ("lord", lord.StringId), ("lord_party", lordParty.StringId),
            ("lord_party_healthy", lordParty.Party.NumberOfHealthyMembers), ("looters", looters.MemberRoster.TotalManCount),
            ("target_strength", target), ("lord_count", s.LordBefore), ("lord_max_hp", s.LordMaxHpBefore),
            ("involved", battle.InvolvedParties.Select(p => $"{p.Id}:{p.Side}:{p.NumberOfHealthyMembers}").ToArray()),
            ("d_lord", AsymHp.Difficulty(s.EnemyStart, s.OwnStart)));

        s.SpeedBefore = Campaign.Current.SpeedUpMultiplier;
        s.TimeStarted = true;
        Campaign.Current.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
        ctx.Info("time_control", Campaign.Current.TimeControlMode.ToString(), ("speed_up", s.SpeedBefore),
            ("locked", Campaign.Current.TimeControlModeLock));
    }

    /// <summary>
    /// A deterministic pick: the first lord party (by StringId) that is free on the open map, led by a healthy lord
    /// other than the player, at war with the looters and far from the main party.
    /// </summary>
    private static MobileParty? PickLordParty(Clan looterClan)
    {
        CampaignVec2 main = MobileParty.MainParty.Position;
        float minDist = Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius * MinDistanceInJoinRadii;
        return MobileParty.AllLordParties
            .Where(p => p != null && p.IsActive && p != MobileParty.MainParty
                        && p.LeaderHero is { IsLord: true, IsWounded: false } h && h != Hero.MainHero
                        && p.MapEvent == null && p.SiegeEvent == null && p.BesiegedSettlement == null
                        && p.CurrentSettlement == null && p.Army == null && p.AttachedTo == null
                        && !p.IsCurrentlyAtSea && p.Party.NumberOfHealthyMembers >= MinLordPartyHealthy
                        && p.MapFaction != null && p.MapFaction.IsAtWarWith(looterClan)
                        && p.Position.DistanceSquared(main) > minDist * minDist)
            .OrderBy(p => p.StringId, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static Step WaitBattleEnd(RunContext ctx, State s)
    {
        Stopwatch? clock = null;
        return new Step("wait_battle_end", () =>
        {
            clock ??= Stopwatch.StartNew();
            if (VeteranAccess.FindRecord(s.BattleMark, s.Battle) != null)
            {
                ctx.Info("battle_ended_after_s", Math.Round(clock.Elapsed.TotalSeconds, 2),
                    ("time_reapplied", s.TimeReapplied), ("campaign_time", CampaignTime.Now.ToString()));
                return StepResult.Done;
            }
            if (PlayerEncounter.Current != null)
                return StepResult.Fail("a player encounter started while time was running");
            // Something (a notification, an inquiry) may stop time; start it again unless it is locked.
            if (Campaign.Current.TimeControlMode != CampaignTimeControlMode.UnstoppableFastForward
                && !Campaign.Current.TimeControlModeLock)
            {
                Campaign.Current.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
                s.TimeReapplied++;
            }
            if (clock.Elapsed.TotalSeconds > BattleTimeoutSeconds - ReportMarginSeconds)
            {
                MapEvent? me = s.Battle;
                return StepResult.Fail($"no record after {Math.Round(clock.Elapsed.TotalSeconds)}s: "
                                       + $"finalized={me?.IsFinalized}, state={me?.BattleState}, "
                                       + $"time={Campaign.Current.TimeControlMode}, locked={Campaign.Current.TimeControlModeLock}, "
                                       + $"reapplied={s.TimeReapplied}, records={s.Behaviour.BattlesSince(s.BattleMark).Count}");
            }
            return StepResult.Continue;
        }, BattleTimeoutSeconds);
    }

    private static void Assert(RunContext ctx, State s)
    {
        BattleRecord? r = VeteranAccess.FindRecord(s.BattleMark, s.Battle);
        if (!ctx.True("battle_record_found", r != null))
            return;
        BattleRecord rec = r!;
        ctx.Info("tuning_log", s.Behaviour.RecentLog.LastOrDefault(l => l.Contains("Veteran battle:")));
        ctx.True("record_not_player_event", !rec.IsPlayerEvent && !rec.MainFought && !rec.MainCredited);

        BattleFacts lordFacts = rec.Facts[(int)BattleSideEnum.Defender];
        BattleFacts looterFacts = rec.Facts[(int)BattleSideEnum.Attacker];
        ctx.True("record_has_initial", lordFacts.HasInitial && looterFacts.HasInitial);
        // The start sums plus every party that joined later (one strength per party, as the behaviour keeps them).
        JoinTracker? joins = s.Joins;
        float wantDef = joins?.Side(BattleSideEnum.Defender) ?? s.CapturedDef;
        float wantAtt = joins?.Side(BattleSideEnum.Attacker) ?? s.CapturedAtt;
        ctx.Result("record_initial_matches_joins", wantDef, lordFacts.OwnInitial,
            Near(wantDef, lordFacts.OwnInitial) && Near(wantAtt, lordFacts.EnemyInitial)
            && Near(wantAtt, looterFacts.OwnInitial) && Near(wantDef, looterFacts.EnemyInitial),
            ("attacker_expected", wantAtt), ("attacker_record", looterFacts.OwnInitial),
            ("defender_start", s.CapturedDef), ("attacker_start", s.CapturedAtt),
            ("late_joins", joins?.LateJoins), ("parties", joins?.Parties.ToArray()), ("listener_error", joins?.Error));

        VeteranAccess.CheckRecordConsistency(ctx, "record", rec, s.HeroesBefore);

        Hero lord = s.Lord!;
        BattleOutcome expected = BattleRule.Evaluate(lordFacts);
        bool alive = lord.IsAlive;
        bool credited = rec.Credited.Any(c => c.HeroId == lord.StringId);
        bool expectCredited = expected.Counted && alive;
        ctx.Result("lord_credited", expectCredited, credited, credited == expectCredited,
            ("lord", lord.StringId), ("verdict", expected.Verdict.ToString()), ("d", expected.D), ("alive", alive),
            ("prisoner", lord.IsPrisoner), ("winner", looterFacts.HasWinner));

        if (!alive)
        {
            // HeroKilledEvent removes the entry (DESIGN §4.3.5); the record never credits a death-marked hero.
            ctx.True("dead_lord_entry_removed", !VeteranAccess.HasEntry(lord), ("lord", lord.StringId));
            return;
        }
        int after = VeteranAccess.Count(lord);
        ctx.Equal("lord_count", s.LordBefore + (expectCredited ? VeteranAccess.WholeCredit(expected) : 0), after,
            ("before", s.LordBefore));

        float? line = VeteranAccess.BattlesLine(lord);
        float want = AsymHp.VeteranBattles(after);
        bool lineOk = after == 0 ? line == null : line.HasValue && Math.Abs(line.Value - want) < 1e-3f;
        float termDelta = want - AsymHp.VeteranBattles(s.LordBefore);
        ctx.Result("lord_battles_line", after == 0 ? null : want, line, lineOk, ("line_before", s.LordLineBefore),
            ("max_hp_before", s.LordMaxHpBefore), ("max_hp_after", lord.MaxHitPoints),
            ("battles_term_delta", termDelta),
            ("note", "max HP may also move with skills and level gained in the battle"));
    }

    private static bool Near(float a, float b) => Math.Abs(a - b) <= StrengthTolerance * Math.Max(1f, Math.Abs(a));
}
