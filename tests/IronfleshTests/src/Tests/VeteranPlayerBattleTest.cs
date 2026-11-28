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
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Tests;

/// <summary>
/// The player's honourable battle (DESIGN §4.3.2-4.3.3, TESTING §5.2 Step 5), through <see cref="CampaignBattleDriver"/>
/// like campaign_battle_hp, but won:
/// <list type="number">
/// <item>Prepare (one frame, time stopped): recruits, a looter party at the main party, the player attacks.
/// MapEventStarted fires inside StartBattle (MapEvent.cs:703), so the difficulty line exists before the mission.
/// The test sums GetCustomStrength per side itself (the call the behaviour makes, MapEvent.cs:1602) and checks the
/// behaviour's captured F0/E0 and the last "Battle difficulty:" line against it.</item>
/// <item>Mission: spawn, deployment, the main hero's agent is seen by the probe, then every enemy agent is struck
/// down with Mission.KillAgentCheat so the MapEvent records casualties (rule 3).</item>
/// <item>End: EndMission, then the player's side is set as winner and the encounter finished
/// (CampaignBattleDriver.FinishEncounter), which raises MapEventEnded.</item>
/// <item>Assert, on the behaviour's record of this MapEvent: HasWinner, casualties, the initial strengths, the
/// verdict recomputed with BattleRule.Evaluate from the recorded facts, the main hero credited exactly when the
/// player's side counted and his agent was built, his count +1 in that case, every other credit +1, and the
/// post-battle line.</item>
/// </list>
/// Parties that join (a lord did in the 2026-11-28 campaign_battle_hp run) change the facts; every expectation is
/// computed from the facts of this run, never hard-coded. So that such a join does not make the battle "too easy"
/// and leave the counted path untested, the looters are sized against the main party plus every party that may
/// join the player's side (the filter of DefaultEncounterModel.FindNonAttachedNpcPartiesWhoWillJoinPlayerEncounter,
/// DefaultEncounterModel.cs:359-399, with a wider radius), and counted_path_exercised fails when the start check
/// still says "not counted".
/// The cleanup always ends a mission still running, finishes a player encounter still open and removes the looters,
/// so a failure here does not fail the next tests.
/// </summary>
internal sealed class VeteranPlayerBattleTest : ITest, ITestCleanup
{
    public const int Recruits = 5;
    public const int Looters = 12;
    public const int LooterBatch = 10;
    public const int MaxLooters = 600;
    /// <summary>The looters aim at this share of the expected player side's strength, so D is near 1 (DMin 0.5).</summary>
    public const float LooterStrengthShare = 1.0f;
    /// <summary>Joining candidates are looked for within this many encounter-joining radii (vanilla uses 1).</summary>
    public const float JoinRadiusSlack = 1.5f;
    public const string LooterPartyId = "ironflesh_test_vet_looters";
    public const double AfterKillSeconds = 2;
    /// <summary>Strength sums are floats summed in a different order than the behaviour's: allow rounding noise.</summary>
    public const float StrengthTolerance = 1e-3f;

    public string Name => "veteran_player_battle";
    public TestSetup Setup => TestSetup.NewCampaign;
    /// <summary>wait_mission 300 + three waits and end_mission at 120 each, plus slack.</summary>
    public double TimeoutSeconds => 900;

    private sealed class State
    {
        public readonly CampaignBattleDriver Driver = new("veteran_battle");
        public IronfleshVeteranBehavior Behaviour = null!;
        public long MessageMark, BattleMark;
        public int MainBefore;
        public Dictionary<string, int> HeroesBefore = new();
        public float OwnStart, EnemyStart;          // the test's own sums at the start
        public bool CapturedAtStart;
        public float CapturedOwn, CapturedEnemy;    // the behaviour's capture at the start
        public int PartiesAtStart;
        public bool MainAgentSeen;
        public int Killed;
        public JoinTracker? Joins;
    }

    private State _s = new();

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = _s = new State();
        CampaignBattleDriver d = s.Driver;

        yield return Step.Once("prepare_and_start", () => PrepareAndStart(ctx, s));
        yield return d.WaitMission(ctx);
        yield return d.WaitSpawned(ctx, "wait_spawned", CampaignBattleDriver.SpawnQuietSeconds);
        yield return CampaignBattleDriver.WaitOnce(CampaignBattleDriver.DeploymentGapSeconds, "deployment_gap");
        yield return CampaignBattleDriver.FinishDeployment(ctx);
        yield return d.WaitSpawned(ctx, "wait_after_deployment", CampaignBattleDriver.AfterDeploymentQuietSeconds);

        yield return Step.Once("main_agent_and_kills", () =>
        {
            AgentProbe? probe = ctx.Probe;
            probe?.Flush();
            s.MainAgentSeen = probe != null && probe.Agents.Any(a =>
                a.IsHero && (a.Character as CharacterObject)?.HeroObject == Hero.MainHero);
            ctx.Info("main_agent_seen", s.MainAgentSeen, ("agents", probe?.Agents.Count));
            s.Killed = CampaignBattleDriver.KillEnemyAgents(ctx);
        });
        yield return CampaignBattleDriver.WaitOnce(AfterKillSeconds, "after_kills");

        yield return CampaignBattleDriver.EndMission(ctx);
        yield return Step.Once("finish_encounter_victory", () => d.FinishEncounter(ctx, playerVictory: true));
        yield return CampaignBattleDriver.WaitBackOnMap(ctx);
        yield return Step.Once("assert", () => Guarded(ctx, () => Assert(ctx, s)));
    }

    public IEnumerable<Step> CreateCleanupSteps(RunContext ctx)
    {
        // A mission still open (the test failed inside it, or while it loaded): end it and wait for the map.
        bool endRequested = false;
        yield return new Step("cleanup_end_mission", () =>
        {
            ctx.ProbeArmed = false;
            if (Campaign.Current == null || GameStateManager.Current == null)
                return StepResult.Done;
            if (Mission.Current != null)
            {
                if (!endRequested)
                {
                    endRequested = true;
                    Mission.Current.EndMission();
                }
                return StepResult.Continue;
            }
            if (!(GameStateManager.Current.ActiveState is MapState))
                return StepResult.Continue;   // a mission still loading, or popping back
            ctx.Probe = null;
            ctx.Info("cleanup_mission", endRequested);
            return StepResult.Done;
        }, CampaignBattleDriver.MissionLoadTimeoutSeconds + CampaignBattleDriver.EndMissionTimeoutSeconds);

        yield return Step.Once("cleanup_encounter", () =>
        {
            State s = _s;
            s.Joins?.Dispose();
            if (Campaign.Current == null)
                return;
            // No winner: Finish leaves the battle and the map event is finalised, the path campaign_battle_hp ran in
            // game (CampaignBattleDriver.FinishEncounter, FieldBattleEventComponent.cs:301-307).
            bool finished = false;
            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.Finish();
                finished = true;
            }
            MobileParty? looters = s.Driver.Looters;
            bool destroyed = false;
            if (looters != null && looters.IsActive && looters.MapEvent == null)
            {
                DestroyPartyAction.Apply(null, looters);
                destroyed = true;
            }
            ctx.Info("cleanup", true, ("player_encounter_finished", finished), ("looters_destroyed", destroyed));
        });
    }

    /// <summary>
    /// The strength the player's side may have once nearby parties join: the main party plus every party that passes
    /// the filter of DefaultEncounterModel.FindNonAttachedNpcPartiesWhoWillJoinPlayerEncounter
    /// (DefaultEncounterModel.cs:375-392) within <see cref="JoinRadiusSlack"/> joining radii and is at war with the
    /// looters, with its attached parties (PlayerEncounter.cs:1364-1366). An estimate: CanPartyJoinBattle decides.
    /// </summary>
    private static float ExpectedPlayerSideStrength(Clan looterClan, out List<string> candidates)
    {
        const BattleSideEnum side = BattleSideEnum.Attacker;
        MapEvent.PowerCalculationContext context = MapEvent.PowerCalculationContext.PlainBattle;
        MobileParty main = MobileParty.MainParty;
        float radius = Campaign.Current.Models.EncounterModel.GetEncounterJoiningRadius * JoinRadiusSlack;
        float total = main.Party.GetCustomStrength(side, context);
        candidates = new List<string>();
        foreach (MobileParty p in MobileParty.All.ToList())
        {
            if (p == null || p == main || !p.IsActive || p.MapEvent != null || p.SiegeEvent != null
                || p.CurrentSettlement != null || p.AttachedTo != null || p.IsBandit
                || p.Position.DistanceSquared(main.Position) > radius * radius
                || !(p.IsLordParty || p.IsPatrolParty || p.ShouldJoinPlayerBattles)
                || p.MapFaction == null || !p.MapFaction.IsAtWarWith(looterClan))
                continue;
            foreach (MobileParty q in new[] { p }.Concat(p.AttachedParties))
            {
                total += q.Party.GetCustomStrength(side, context);
                candidates.Add($"{q.StringId}:{q.MemberRoster.TotalManCount}");
            }
        }
        return total;
    }

    private void PrepareAndStart(RunContext ctx, State s)
    {
        CampaignBattleDriver.RequireOpenMap(requireHealthyHero: false);
        Hero hero = Hero.MainHero;
        if (hero.IsWounded)
        {
            // campaign_battle_hp fights for a few seconds before it ends; a wounded hero would not spawn.
            int before = hero.HitPoints;
            hero.HitPoints = hero.MaxHitPoints;
            ctx.Info("main_hero_healed", hero.HitPoints, ("before", before));
        }
        CampaignBattleDriver.StopTime(ctx);
        s.Behaviour = VeteranAccess.Require();

        CharacterObject recruit = hero.Culture?.BasicTroop ?? CharacterObject.Find("imperial_recruit")
                                  ?? throw new InvalidOperationException("no basic troop found");
        MobileParty.MainParty.MemberRoster.AddToCounts(recruit, Recruits);
        MobileParty looters = s.Driver.SpawnLootersAtMainParty(ctx, LooterPartyId, Looters);
        float target = LooterStrengthShare * ExpectedPlayerSideStrength(CampaignBattleDriver.LooterClan(),
            out List<string> candidates);
        CharacterObject looter = CharacterObject.Find(CampaignBattleDriver.LooterTroopId)!;
        while (looters.MemberRoster.TotalManCount < MaxLooters
               && looters.Party.GetCustomStrength(BattleSideEnum.Defender, MapEvent.PowerCalculationContext.PlainBattle) < target)
            looters.MemberRoster.AddToCounts(looter, LooterBatch);
        ctx.Info("looters_sized", looters.MemberRoster.TotalManCount, ("target_strength", target),
            ("join_candidates", candidates.ToArray()));

        s.MessageMark = s.Behaviour.MessagesShown;
        s.BattleMark = s.Behaviour.BattlesEvaluated;
        s.MainBefore = VeteranAccess.Count(hero);

        MapEvent battle = s.Driver.StartPlayerAttack(ctx);
        // Same frame as the start: no strength changed since the parties joined.
        s.HeroesBefore = VeteranAccess.HeroCounts(battle.InvolvedParties);
        s.PartiesAtStart = battle.InvolvedParties.Count();
        BattleSideEnum ps = battle.PlayerSide;
        s.OwnStart = VeteranAccess.SideStrength(battle, ps);
        s.EnemyStart = VeteranAccess.SideStrength(battle, ps.GetOppositeSide());
        s.CapturedAtStart = s.Behaviour.TryGetInitial(battle, out float def, out float att);
        s.CapturedOwn = ps == BattleSideEnum.Attacker ? att : def;
        s.CapturedEnemy = ps == BattleSideEnum.Attacker ? def : att;
        s.Joins = new JoinTracker(battle);

        // Assertions before the mission are guarded: a throw here would skip OpenMission and leave the encounter open.
        Guarded(ctx, () => AssertStart(ctx, s, battle));
        s.Driver.OpenMission(ctx);
        ctx.Stage("veteran_battle_start", ("expected_humans", s.Driver.ExpectedHumans), ("main_before", s.MainBefore),
            ("f0", s.OwnStart), ("e0", s.EnemyStart));
    }

    private static void AssertStart(RunContext ctx, State s, MapEvent battle)
    {
        ctx.True("initial_captured", s.CapturedAtStart);
        ctx.Result("initial_own_matches", s.OwnStart, s.CapturedOwn, Near(s.OwnStart, s.CapturedOwn));
        ctx.Result("initial_enemy_matches", s.EnemyStart, s.CapturedEnemy, Near(s.EnemyStart, s.CapturedEnemy));

        // The start check, as PrintDifficulty runs it: rules 1, 4 and 5 on the initial strengths only.
        var facts = new BattleFacts
        {
            IsRaid = battle.IsRaid,
            IsAttacker = battle.PlayerSide == BattleSideEnum.Attacker,
            IsErrand = battle.IsForcingVolunteers || battle.IsForcingSupplies,
            IsSiegeAssault = battle.IsSiegeAssault,
            HasInitial = true,
            OwnInitial = s.OwnStart,
            EnemyInitial = s.EnemyStart,
            SiegeDays = -1f,
        };
        BattleOutcome pre = BattleRule.Evaluate(facts, initialOnly: true);
        string expected = VeteranAccess.DifficultyLine(pre);
        IReadOnlyList<string> lines = s.Behaviour.MessagesSince(s.MessageMark);
        string? last = lines.LastOrDefault(l => l.StartsWith(VeteranAccess.DifficultyPrefix, StringComparison.Ordinal));
        ctx.Result("difficulty_line", expected, last, last == expected, ("lines", lines.ToArray()),
            ("d", pre.D), ("verdict", pre.Verdict.ToString()));
        // Without this the test would also pass on a "too easy" battle and never check the credit and its line.
        ctx.True("counted_path_exercised", pre.Counted, ("d", pre.D), ("verdict", pre.Verdict.ToString()),
            ("parties", battle.InvolvedParties.Select(p => $"{p.Id}:{p.Side}:{p.NumberOfHealthyMembers}").ToArray()));
    }

    private static void Assert(RunContext ctx, State s)
    {
        IronfleshVeteranBehavior v = s.Behaviour;
        MapEvent? battle = s.Driver.Battle;
        BattleRecord? r = VeteranAccess.FindRecord(s.BattleMark, battle);
        if (!ctx.True("battle_record_found", r != null, ("records_since", v.BattlesSince(s.BattleMark).Count),
                ("log", v.RecentLog.LastOrDefault())))
            return;
        BattleRecord rec = r!;
        ctx.Info("tuning_log", v.RecentLog.LastOrDefault(l => l.Contains("Veteran battle:")));

        ctx.True("record_is_player_event", rec.IsPlayerEvent);
        BattleSideEnum ps = rec.PlayerSide;
        ctx.Result("record_player_side", BattleSideEnum.Attacker.ToString(), ps.ToString(), ps == BattleSideEnum.Attacker);
        ctx.Result("main_fought", s.MainAgentSeen, rec.MainFought, rec.MainFought == s.MainAgentSeen);
        if (ps != BattleSideEnum.Attacker && ps != BattleSideEnum.Defender)
            return;

        BattleFacts f = rec.Facts[(int)ps];
        ctx.True("has_winner", f.HasWinner);
        ctx.True("casualties_recorded", f.TotalCasualtyStrength > AsymHp.MinCasualtyStrength,
            ("total", f.TotalCasualtyStrength), ("own", f.OwnCasualtyStrength), ("killed_agents", s.Killed));
        ctx.True("record_has_initial", f.HasInitial);
        // The capture at the start plus any party that joined later (none is expected while the mission runs).
        int partiesAtEnd = battle?.InvolvedParties.Count() ?? -1;
        JoinTracker? joins = s.Joins;
        joins?.Dispose();
        BattleSideEnum enemySide = ps.GetOppositeSide();
        float wantOwn = joins?.Side(ps) ?? s.CapturedOwn;
        float wantEnemy = joins?.Side(enemySide) ?? s.CapturedEnemy;
        ctx.Result("record_initial_matches_joins", wantOwn, f.OwnInitial,
            Near(wantOwn, f.OwnInitial) && Near(wantEnemy, f.EnemyInitial),
            ("enemy_expected", wantEnemy), ("enemy_record", f.EnemyInitial), ("own_start", s.CapturedOwn),
            ("enemy_start", s.CapturedEnemy), ("parties_at_start", s.PartiesAtStart), ("late_joins", joins?.LateJoins),
            ("listener_error", joins?.Error));

        VeteranAccess.CheckRecordConsistency(ctx, "record", rec, s.HeroesBefore);

        BattleOutcome expected = BattleRule.Evaluate(f);
        Hero main = Hero.MainHero;
        bool expectCredited = expected.Counted && s.MainAgentSeen && main.IsAlive;
        ctx.Result("main_credited", expectCredited, rec.MainCredited, rec.MainCredited == expectCredited,
            ("verdict", expected.Verdict.ToString()), ("d", expected.D), ("main_agent_seen", s.MainAgentSeen));

        int after = VeteranAccess.Count(main);
        int want = s.MainBefore + (expectCredited ? VeteranAccess.WholeCredit(expected) : 0);
        ctx.Equal("main_count", want, after, ("before", s.MainBefore));

        string expectedLine = expected.Counted && rec.MainCredited
            ? VeteranAccess.CountedLine(s.MainBefore, after)
            : VeteranAccess.NotCountedLine(expected.Counted ? BattleVerdict.NotInBattle : expected.Verdict, expected.D);
        IReadOnlyList<string> lines = v.MessagesSince(s.MessageMark);
        string? post = lines.LastOrDefault(l => !l.StartsWith(VeteranAccess.DifficultyPrefix, StringComparison.Ordinal));
        ctx.Result("post_battle_line", expectedLine, post, post == expectedLine, ("lines", lines.ToArray()));

        float wantLine = AsymHp.VeteranBattles(after);
        float? line = VeteranAccess.BattlesLine(main);
        bool lineOk = after == 0 ? line == null : line.HasValue && Math.Abs(line.Value - wantLine) < 1e-3f;
        ctx.Result("main_battles_line", after == 0 ? null : wantLine, line, lineOk, ("count", after),
            ("max_hit_points", main.MaxHitPoints), ("parties_at_end", partiesAtEnd));
    }

    private static bool Near(float a, float b) => Math.Abs(a - b) <= StrengthTolerance * Math.Max(1f, Math.Abs(a));

    /// <summary>An exception becomes a failed assert_exception case, so the steps after it still run.</summary>
    private static void Guarded(RunContext ctx, Action body)
    {
        try
        {
            body();
        }
        catch (Exception ex)
        {
            ctx.Result("assert_exception", null, ex.GetType().Name + ": " + ex.Message, false, ("stack", ex.StackTrace));
        }
    }
}
