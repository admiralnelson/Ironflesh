using System.Diagnostics;
using Helpers;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Driver;

/// <summary>
/// A player campaign battle against a looter party, shared by campaign_battle_hp and veteran_player_battle
/// (TESTING §3.6 as built). One instance per test run: it holds the looter party, the MapEvent and the number of
/// humans expected to spawn. Every call below was checked against the decompiled code (citations at each call);
/// the sequence as a whole ran in game for campaign_battle_hp (no winner), the victory path is unverified.
/// </summary>
internal sealed class CampaignBattleDriver
{
    public const string LooterTroopId = "looter";
    public const string LooterClanId = "looters";

    public const double MissionLoadTimeoutSeconds = 300;
    public const double SpawnTimeoutSeconds = 120;
    /// <summary>Spawning counts as settled when no new agent appeared for this long (unverified need).</summary>
    public const double SpawnQuietSeconds = 15;
    public const double DeploymentGapSeconds = 3;
    public const double AfterDeploymentQuietSeconds = 5;
    public const double EndMissionTimeoutSeconds = 120;

    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <param name="stagePrefix">Prefix of the stage lines (campaign_battle_hp keeps "campaign_battle").</param>
    public CampaignBattleDriver(string stagePrefix) => StagePrefix = stagePrefix;

    public string StagePrefix { get; }
    public MobileParty? Looters { get; private set; }
    public MapEvent? Battle { get; private set; }
    /// <summary>Healthy members of every involved party when the battle started (battle size may spawn fewer).</summary>
    public int ExpectedHumans { get; private set; }

    // ---------------------------------------------------------------------------------------------------------
    // Map side
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Throws unless the main party stands on the open map, healthy enough to fight and without an encounter.
    /// An open game menu would refresh when the mission returns to the map, and PlayerEncounter.Finish would call
    /// GameMenu.ExitToLast on it (PlayerEncounter.cs:854-858). A settlement always has its menu open, and
    /// LeaveSettlementAction alone does not close it, so both are refused: a new campaign starts on the open map.
    /// </summary>
    public static void RequireOpenMap(bool requireHealthyHero)
    {
        if (!(GameStateManager.Current?.ActiveState is MapState))
            throw new InvalidOperationException("MapState is not active");
        if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null)
            throw new InvalidOperationException("an encounter or map event is already running");
        Hero hero = Hero.MainHero;
        if (requireHealthyHero && hero.IsWounded)
            throw new InvalidOperationException($"main hero is wounded ({hero.HitPoints}/{hero.MaxHitPoints})");
        if (MobileParty.MainParty.IsCurrentlyAtSea)
            throw new InvalidOperationException("main party is at sea; the test needs a land battle");
        if (Campaign.Current.CurrentMenuContext != null)
            throw new InvalidOperationException("a game menu is open: "
                                                + (Campaign.Current.CurrentMenuContext.GameMenu?.StringId ?? "?"));
        if (MobileParty.MainParty.CurrentSettlement != null)
            throw new InvalidOperationException("main party is in settlement "
                                                + MobileParty.MainParty.CurrentSettlement.StringId);
    }

    /// <summary>
    /// Stops campaign time: EncounterManager.HandleEncounters does nothing in Stop (EncounterManager.cs:27), so no
    /// native encounter can start before the test opens its own. The setter is ignored while TimeControlModeLock is
    /// set (Campaign.cs:364-372), so the resulting mode is logged.
    /// </summary>
    public static void StopTime(RunContext ctx)
    {
        CampaignTimeControlMode before = Campaign.Current.TimeControlMode;
        Campaign.Current.TimeControlMode = CampaignTimeControlMode.Stop;
        ctx.Info("time_control", Campaign.Current.TimeControlMode.ToString(), ("before", before.ToString()),
            ("locked", Campaign.Current.TimeControlModeLock));
    }

    /// <summary>
    /// BanditPartyComponent.CreateLooterParty (BanditPartyComponent.cs:111-115) with no template gives an empty
    /// roster at the given position (:28-37); ActualClan is set from the args (:150-155). MobileParty.CreateParty
    /// makes the string id unique (MobileParty.cs:3681-3683). The related settlement is only its home (:54-61); the
    /// nearest town or village is used, as the spawn behaviour uses one (BanditSpawnCampaignBehavior.cs:399-403,
    /// 444-453).
    /// </summary>
    public static MobileParty SpawnLooters(string partyId, int count, CampaignVec2 position)
    {
        Clan clan = LooterClan();
        CharacterObject looter = CharacterObject.Find(LooterTroopId)
                                 ?? throw new InvalidOperationException("looter troop not found");
        Settlement home = Settlement.All.Where(x => x.IsTown || x.IsVillage)
                              .OrderBy(x => x.Position.DistanceSquared(position)).FirstOrDefault()
                          ?? throw new InvalidOperationException("no town or village found");
        MobileParty party = BanditPartyComponent.CreateLooterParty(partyId, clan, home, false, null, position);
        if (count > 0)
            party.MemberRoster.AddToCounts(looter, count);
        return party;
    }

    public static Clan LooterClan()
        => Clan.BanditFactions.FirstOrDefault(c => c.StringId == LooterClanId)
           ?? throw new InvalidOperationException("looter clan not found");

    /// <summary>Spawns this test's looters at the main party's position.</summary>
    public MobileParty SpawnLootersAtMainParty(RunContext ctx, string partyId, int count)
    {
        MobileParty party = SpawnLooters(partyId, count, MobileParty.MainParty.Position);
        Looters = party;
        ctx.Info("looters_spawned_on_map", party.MemberRoster.TotalManCount, ("party", party.StringId),
            ("home", party.HomeSettlement?.StringId));
        return party;
    }

    /// <summary>
    /// The player attacks the looters: PlayerEncounter.RestartPlayerEncounter(defender, attacker)
    /// (PlayerEncounter.cs:577-585), StartBattle (a FieldBattleEventComponent for two mobile parties, :759-761, then
    /// nearby parties join, :763-765) and Update (Begin → Wait, :998-1007), the order a quest uses
    /// (MerchantArmyOfPoachersIssueBehavior.cs:716-720). MapEvent.Initialize raises MapEventStarted at its end
    /// (MapEvent.cs:703), so the Veteran difficulty line is printed inside this call. Does not open the mission.
    /// </summary>
    public MapEvent StartPlayerAttack(RunContext ctx)
    {
        MobileParty looters = Looters ?? throw new InvalidOperationException("looter party missing");
        PlayerEncounter.RestartPlayerEncounter(looters.Party, PartyBase.MainParty, forcePlayerOutFromSettlement: false);
        PlayerEncounter.StartBattle();
        PlayerEncounter.Update();

        MapEvent battle = PlayerEncounter.Battle ?? throw new InvalidOperationException("PlayerEncounter.Battle is null");
        Battle = battle;
        // One fail line only: a wrong side throws (TestRunner.FailUnit writes it), a right side writes a pass line.
        if (battle.PlayerSide != BattleSideEnum.Attacker)
            throw new InvalidOperationException($"player_side: expected Attacker, got {battle.PlayerSide}");
        ctx.Result("player_side", BattleSideEnum.Attacker.ToString(), battle.PlayerSide.ToString(), true);

        var parties = battle.InvolvedParties.ToList();
        ExpectedHumans = parties.Sum(p => p.NumberOfHealthyMembers);
        ctx.Info("involved_parties", parties.Count,
            ("parties", parties.Select(p => $"{p.Id}:{p.Side}:{p.NumberOfHealthyMembers}").ToArray()));
        return battle;
    }

    /// <summary>
    /// Arms the agent probe and runs the encounter menu's Attack consequence, MenuHelper.EncounterAttackConsequence
    /// (Helpers/MenuHelper.cs:211-316): for a field battle it opens CampaignMission.OpenBattleMission, calls
    /// PlayerEncounter.StartAttackMission and MapEvent.BeginWait, and never reads its MenuCallbackArgs (they are
    /// used only on the settlement and siege branches, :221-289).
    /// </summary>
    public void OpenMission(RunContext ctx)
    {
        ctx.Probe = null;
        ctx.ProbeArmed = true;
        MenuHelper.EncounterAttackConsequence(new MenuCallbackArgs((MenuContext?)null, TextObject.GetEmpty()));
    }

    // ---------------------------------------------------------------------------------------------------------
    // Mission side
    // ---------------------------------------------------------------------------------------------------------

    public Step WaitMission(RunContext ctx, string name = "wait_mission")
        => MissionWait.ForMission(ctx, name, MissionLoadTimeoutSeconds);

    /// <summary>Done when every expected human spawned, or no new agent appeared for <paramref name="quietSeconds"/>.</summary>
    public Step WaitSpawned(RunContext ctx, string name, double quietSeconds)
    {
        int lastCount = -1;
        double lastChange = 0;
        return new Step(name, () =>
        {
            AgentProbe probe = ctx.Probe ?? throw new InvalidOperationException("probe missing");
            probe.Flush();
            double now = _clock.Elapsed.TotalSeconds;
            if (probe.Agents.Count != lastCount)
            {
                lastCount = probe.Agents.Count;
                lastChange = now;
            }
            if (probe.Humans >= ExpectedHumans || now - lastChange > quietSeconds)
            {
                ctx.Stage(StagePrefix + "_" + name, ("humans", probe.Humans), ("expected", ExpectedHumans),
                    ("agents", probe.Agents.Count));
                return StepResult.Done;
            }
            return StepResult.Continue;
        }, SpawnTimeoutSeconds);
    }

    public static Step WaitOnce(double seconds, string name)
    {
        bool waited = false;
        return new Step(name, () =>
        {
            if (waited)
                return StepResult.Done;
            waited = true;
            return StepResult.Wait(seconds);
        });
    }

    /// <summary>
    /// SandBoxMissions.OpenBattleMission adds a BattleDeploymentHandler (SandBox/SandBoxMissions.cs:821), a
    /// DeploymentHandler subclass. HP values are set at spawn, so a failure is logged and the test goes on.
    /// </summary>
    public static Step FinishDeployment(RunContext ctx)
        => Step.Once("finish_deployment", () =>
        {
            Mission mission = Mission.Current;
            if (mission == null || mission.IsDeploymentFinished)
            {
                ctx.Info("deployment", "already finished");
                return;
            }
            DeploymentHandler? handler = mission.GetMissionBehavior<DeploymentHandler>();
            if (handler == null)
            {
                ctx.Info("deployment", "no DeploymentHandler");
                return;
            }
            try
            {
                handler.FinishDeployment();
                ctx.Info("deployment", "FinishDeployment called", ("handler", handler.GetType().FullName));
            }
            catch (Exception ex)
            {
                ctx.Info("deployment", "FinishDeployment threw", ("error", ex.GetType().Name + ": " + ex.Message));
            }
        });

    /// <summary>
    /// Mission.KillAgentCheat (MB/Mission.cs:5342) on every active agent of the player's enemy team
    /// (Mission.PlayerEnemyTeam, :1170; Team.ActiveAgents, Team.cs:101). It registers a 2000-damage blunt blow, so
    /// an agent is killed or knocked out; either way its PartyGroupAgentOrigin reports the troop to the MapEvent
    /// (SetKilled / SetWounded, CS/AgentOrigins/PartyGroupAgentOrigin.cs:98-115), which adds its power to
    /// MapEventSide.CasualtyStrength (MapEventSide.cs:562-580). Returns the number of agents hit.
    /// </summary>
    public static int KillEnemyAgents(RunContext ctx)
    {
        Mission? mission = Mission.Current;
        Team? enemy = mission?.PlayerEnemyTeam;
        if (mission == null || enemy == null)
        {
            ctx.Info("kill_enemies", 0, ("msg", mission == null ? "no mission" : "no enemy team"));
            return 0;
        }
        List<Agent> targets = enemy.ActiveAgents.Where(a => a != null && a.IsActive() && a.IsHuman).ToList();
        foreach (Agent a in targets)
            mission.KillAgentCheat(a);
        ctx.Info("kill_enemies", targets.Count, ("mode", mission.Mode.ToString()),
            ("left_active", enemy.ActiveAgents.Count(a => a != null && a.IsActive() && a.IsHuman)));
        return targets.Count;
    }

    /// <summary>
    /// Mission.EndMission, then wait until MissionState popped back to MapState (MissionState.cs:109-114). A
    /// mission that already ended by itself is accepted.
    /// </summary>
    public static Step EndMission(RunContext ctx)
    {
        bool endRequested = false;
        return new Step("end_mission", () =>
        {
            ctx.ProbeArmed = false;
            if (!endRequested)
            {
                endRequested = true;
                Mission.Current?.EndMission();
                return StepResult.Continue;
            }
            if (Mission.Current != null || !(GameStateManager.Current?.ActiveState is MapState))
                return StepResult.Continue;
            ctx.Probe = null;   // drop the ended mission's agents; on failure TestRunner.FailUnit clears it
            return StepResult.Done;
        }, EndMissionTimeoutSeconds);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Back on the map
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Closes the encounter and removes the looters if they still exist.
    /// <para>
    /// Without <paramref name="playerVictory"/> the mission produced no result, so PlayerEncounter.Finish
    /// (PlayerEncounter.cs:849-901) finds no winner and FieldBattleEventComponent.OnPlayerEncounterFinalizeBattle
    /// calls PlayerEncounter.LeaveBattle (FieldBattleEventComponent.cs:301-307), which finalises the map event because
    /// the main party leads its side (PlayerEncounter.cs:1392-1403).
    /// </para>
    /// <para>
    /// With <paramref name="playerVictory"/> the MapEvent gets the player's side as winner first, unless the mission
    /// already set it (CampaignMissionComponent.OnMissionResultReady → PlayerEncounter.SetPlayerVictorious,
    /// SandBox CampaignMissionComponent.cs:172-187, PlayerEncounter.cs:1131-1133, 1159-1163): MapEvent.SetOverrideWinner
    /// (MapEvent.cs:825-832), as the encounter menu's "capture the enemy" option does (MenuHelper.cs:469-473).
    /// That option then runs PlayerEncounter.Update, whose result states open loot and prisoner screens; the test
    /// calls PlayerEncounter.Finish instead, whose component sees HasWinner and finalises the map event directly
    /// (FieldBattleEventComponent.cs:301-305 → PlayerEncounter.FinalizeBattleFromComponent, PlayerEncounter.cs:1355-1359
    /// → MapEvent.FinalizeEvent, which raises MapEventEnded, MapEvent.cs:1469-1476). Loot, prisoners and experience
    /// are therefore not committed for the player (CalculateAndCommitMapEventResults is skipped for player events,
    /// MapEvent.cs:803-808); the Veteran counter does not need them.
    /// </para>
    /// </summary>
    public void FinishEncounter(RunContext ctx, bool playerVictory)
    {
        bool hadEncounter = PlayerEncounter.Current != null;
        if (playerVictory)
        {
            MapEvent? me = PlayerEncounter.Battle ?? MapEvent.PlayerMapEvent;
            bool hadWinner = me?.HasWinner ?? false;
            if (me != null && !hadWinner)
                me.SetOverrideWinner(me.PlayerSide);
            ctx.Info("player_victory", me?.HasWinner, ("winner_before", hadWinner), ("map_event", me != null),
                ("winning_side", me?.WinningSide.ToString()));
        }
        if (hadEncounter)
            PlayerEncounter.Finish();
        MobileParty? looters = Looters;
        bool looterActive = looters != null && looters.IsActive;
        if (looterActive)
            DestroyPartyAction.Apply(null, looters);
        ctx.Info("encounter_closed", hadEncounter, ("looters_destroyed", looterActive));
        ctx.True("encounter_cleared", PlayerEncounter.Current == null && MobileParty.MainParty.MapEvent == null,
            ("player_encounter", PlayerEncounter.Current != null), ("map_event", MobileParty.MainParty.MapEvent != null));
        // back_on_map is checked by WaitBackOnMap: right after Finish another game state can still be on top
        // (seen in game after a player victory, run 20261128-104352).
    }

    /// <summary>
    /// Waits until MapState is the active game state again after FinishEncounter, logging every other state seen.
    /// If a non-map, non-mission state is still on top after <paramref name="popAfterSeconds"/>, it is popped once
    /// per second (test-only recovery, logged) so the rest of the run is not blocked. Fails with the states seen.
    /// </summary>
    public static Step WaitBackOnMap(RunContext ctx, double timeoutSeconds = 20, double popAfterSeconds = 5)
    {
        var seen = new List<string>();
        var popped = new List<string>();
        Stopwatch? clock = null;
        double lastPop = -1;
        return new Step("wait_back_on_map", () =>
        {
            clock ??= Stopwatch.StartNew();
            double now = clock.Elapsed.TotalSeconds;
            GameState? state = GameStateManager.Current?.ActiveState;
            string name = state?.GetType().Name ?? "null";
            if (seen.Count == 0 || seen[seen.Count - 1] != name)
                seen.Add(name);
            if (state is MapState)
            {
                ctx.True("back_on_map", true, ("states_seen", seen.ToArray()), ("popped", popped.ToArray()));
                return StepResult.Done;
            }
            if (state != null && state is not MissionState && now >= popAfterSeconds && now - lastPop >= 1)
            {
                popped.Add(name);
                lastPop = now;
                GameStateManager.Current!.PopState(0);
            }
            if (now >= timeoutSeconds - 1)
                return StepResult.Fail($"MapState not active after {timeoutSeconds - 1:0} s; states seen: "
                                       + string.Join(", ", seen) + "; popped: " + string.Join(", ", popped));
            return StepResult.Continue;
        }, timeoutSeconds);
    }
}
