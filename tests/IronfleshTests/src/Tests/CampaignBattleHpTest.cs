using System.Diagnostics;
using Helpers;
using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Tests;

/// <summary>
/// Real campaign battle (PLAN step 3, TESTING §3.6 as built, §5.1): the main party, with recruits and two
/// party-leader HP perks on the main hero, attacks a looter party spawned next to it, through the same calls the
/// encounter menu's Attack option makes. <see cref="AgentProbe"/> reads every agent before AsymHpMissionLogic
/// (its OnAgentBuild runs first, because it is added earlier: Mission.AddMissionBehavior appends,
/// MB/Mission.cs:4089-4091, and OnAgentBuild is called in list order, :3834-3843) and after it.
/// <para>
/// Expected: a troop's Sandbox values are BaseHealthLimit = MaxHitPoints() and HealthLimit = base + flat perks
/// (SandboxAgentStatCalculateModel.cs:81-82, 600-655); Ironflesh then writes
/// HealthLimit = Health = round(ScalePartyPerkBonus(base, limit)). Looters have no leader hero, so no perk bonus
/// (:641) and nothing changes. Hero agents keep MaxHitPoints() / HitPoints (Agent.Character setter,
/// MB/Agent.cs:1268-1283; heroes skip the Sandbox write at :65-77).
/// </para>
/// <para>
/// Encounter sequence (each call verified against decompiled code, runtime unverified until the first run):
/// PlayerEncounter.RestartPlayerEncounter(defender, attacker) + StartBattle + Update, as a quest starts a field
/// battle (MerchantArmyOfPoachersIssueBehavior.cs:716-720), then MenuHelper.EncounterAttackConsequence
/// (Helpers/MenuHelper.cs:211-316), the encounter menu's Attack consequence: for a field battle it picks the map
/// patch scene, calls CampaignMission.OpenBattleMission(rec), PlayerEncounter.StartAttackMission and
/// MapEvent.BeginWait, and never reads its MenuCallbackArgs. The menu conversation path (encounter_meeting →
/// DoMeeting, PlayerEncounter.cs:1009-1056) is skipped on purpose, because it needs the conversation UI. No game
/// menu is opened, so nothing reacts when the mission returns to the map; the test ends the mission and closes the
/// encounter itself (PlayerEncounter.Finish, :849-901, which with no winner goes through LeaveBattle to finalise the
/// map event), then removes the looters (DestroyPartyAction.Apply).
/// </para>
/// </summary>
internal sealed class CampaignBattleHpTest : ITest
{
    public const int Recruits = 10;
    public const int Looters = 12;
    public const string LooterTroopId = "looter";
    public const string LooterClanId = "looters";
    public const string LooterPartyId = "ironflesh_test_looters";

    public const double MissionLoadTimeoutSeconds = 300;
    public const double SpawnTimeoutSeconds = 120;
    /// <summary>Spawning counts as settled when no new agent appeared for this long (unverified need).</summary>
    public const double SpawnQuietSeconds = 15;
    public const double DeploymentGapSeconds = 3;
    public const double AfterDeploymentQuietSeconds = 5;
    public const double EndMissionTimeoutSeconds = 120;
    public const int MaxMismatchLines = 20;

    /// <summary>
    /// The party-leader perks given to the main hero. Hardy Frontline's primary effect is +5 HP to every troop
    /// in the party (DefaultPerks.cs:2003, read at SandboxAgentStatCalculateModel.cs:643); Well Built's secondary
    /// effect is +5 HP to foot troops (DefaultPerks.cs:2094, read at :648 when !agent.HasMount).
    /// </summary>
    private static IEnumerable<(PerkObject Perk, bool Primary, bool FootOnly)> GivenPerks()
    {
        yield return (DefaultPerks.Polearm.HardyFrontline, true, false);
        yield return (DefaultPerks.Athletics.WellBuilt, false, true);
    }

    /// <summary>The other perks GetEffectiveMaxHealth reads for a troop (SandboxAgentStatCalculateModel.cs:642-654).</summary>
    private static IEnumerable<PerkObject> OtherHpPerks()
    {
        yield return DefaultPerks.TwoHanded.ThickHides;
        yield return DefaultPerks.Crossbow.PickedShots;
        yield return DefaultPerks.Polearm.HardKnock;
        yield return DefaultPerks.OneHanded.UnwaveringDefense;
        yield return DefaultPerks.Medicine.MinisterOfHealth;
    }

    public string Name => "campaign_battle_hp";
    public TestSetup Setup => TestSetup.NewCampaign;
    /// <summary>
    /// Above the sum of the waiting steps' timeouts (wait_mission 300 + two spawn waits and end_mission at 120 each
    /// = 660; the other steps finish in one frame), so a slow step fails on its own timeout with its own message
    /// rather than on the test timeout. It was 600, which a slow scene load plus slow spawns could reach first.
    /// </summary>
    public double TimeoutSeconds => 900;

    private sealed class State
    {
        public MobileParty? Looters;
        public int ExpectedHumans;
        public int HeroHp, HeroMaxHp;
        public bool HeroHasOtherHpPerks;
    }

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = new State();
        var clock = Stopwatch.StartNew();

        // One step, so the looters are created and the encounter is opened in the same map frame: no campaign tick
        // (AI or EncounterManager.HandleEncounters) runs while the looter party sits on the main party without an
        // encounter. Prepare also stops campaign time, which HandleEncounters checks (EncounterManager.cs:27).
        yield return Step.Once("prepare_and_start", () =>
        {
            Prepare(ctx, s);
            StartBattle(ctx, s);
        });

        yield return MissionWait.ForMission(ctx, "wait_mission", MissionLoadTimeoutSeconds);

        yield return WaitSpawned(ctx, s, clock, "wait_spawned", SpawnQuietSeconds);
        yield return WaitOnce(DeploymentGapSeconds, "deployment_gap");

        // Same handling as custom_battle_hp: SandBoxMissions.OpenBattleMission adds a BattleDeploymentHandler
        // (SandBox/SandBoxMissions.cs:821), a DeploymentHandler subclass. Not needed for the HP values, which are set
        // at spawn, so a failure is logged and the test goes on.
        yield return Step.Once("finish_deployment", () =>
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

        // Agents that spawn only after deployment (unverified whether any do) are probed too.
        yield return WaitSpawned(ctx, s, clock, "wait_after_deployment", AfterDeploymentQuietSeconds);

        // An exception in Assert is recorded as a failed case instead of failing the unit, so end_mission and
        // finish_encounter still close the mission and the encounter.
        yield return Step.Once("assert", () =>
        {
            ctx.Info("deployment_finished", Mission.Current?.IsDeploymentFinished);
            try
            {
                Assert(ctx, s, ctx.Probe ?? throw new InvalidOperationException("probe missing"));
            }
            catch (Exception ex)
            {
                ctx.Result("assert_exception", null, ex.GetType().Name + ": " + ex.Message, false,
                    ("stack", ex.StackTrace));
            }
        });

        bool endRequested = false;
        yield return new Step("end_mission", () =>
        {
            ctx.ProbeArmed = false;
            if (!endRequested)
            {
                endRequested = true;
                Mission.Current?.EndMission();
                return StepResult.Continue;
            }
            // MissionState pops back to MapState once the mission is over (MissionState.cs:109-114).
            if (Mission.Current != null || !(GameStateManager.Current?.ActiveState is MapState))
                return StepResult.Continue;
            ctx.Probe = null;   // drop the ended mission's agents; on failure TestRunner.FailUnit clears it
            return StepResult.Done;
        }, EndMissionTimeoutSeconds);

        yield return Step.Once("finish_encounter", () => FinishEncounter(ctx, s));
    }

    /// <summary>Recruits and perks for the main party, then a looter party at the main party's position.</summary>
    private static void Prepare(RunContext ctx, State s)
    {
        if (!(GameStateManager.Current?.ActiveState is MapState))
            throw new InvalidOperationException("MapState is not active");
        if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null)
            throw new InvalidOperationException("an encounter or map event is already running");
        Hero hero = Hero.MainHero;
        if (hero.IsWounded)
            throw new InvalidOperationException($"main hero is wounded ({hero.HitPoints}/{hero.MaxHitPoints})");
        if (MobileParty.MainParty.IsCurrentlyAtSea)
            throw new InvalidOperationException("main party is at sea; the test needs a land battle");
        // An open game menu would refresh when the mission returns to the map, and PlayerEncounter.Finish would call
        // GameMenu.ExitToLast on it (PlayerEncounter.cs:854-858). A settlement always has its menu open, and
        // LeaveSettlementAction alone does not close it, so both are refused: a new campaign starts on the open map.
        if (Campaign.Current.CurrentMenuContext != null)
            throw new InvalidOperationException("a game menu is open: "
                                                + (Campaign.Current.CurrentMenuContext.GameMenu?.StringId ?? "?"));
        if (MobileParty.MainParty.CurrentSettlement != null)
            throw new InvalidOperationException("main party is in settlement "
                                                + MobileParty.MainParty.CurrentSettlement.StringId);

        // Stop campaign time: EncounterManager.HandleEncounters does nothing in Stop (EncounterManager.cs:27), so no
        // native encounter can start before RestartPlayerEncounter. The setter is ignored while TimeControlModeLock
        // is set (Campaign.cs:364-372), so the resulting mode is logged.
        CampaignTimeControlMode before = Campaign.Current.TimeControlMode;
        Campaign.Current.TimeControlMode = CampaignTimeControlMode.Stop;
        ctx.Info("time_control", Campaign.Current.TimeControlMode.ToString(), ("before", before.ToString()),
            ("locked", Campaign.Current.TimeControlModeLock));

        CharacterObject recruit = hero.Culture?.BasicTroop ?? CharacterObject.Find("imperial_recruit")
                                  ?? throw new InvalidOperationException("no basic troop found");
        MobileParty.MainParty.MemberRoster.AddToCounts(recruit, Recruits);

        // HeroDeveloper.AddPerk → Hero.SetPerkValueInternal (HeroDeveloper.cs:304-307); MobileParty.GetPerkOwnerHero
        // reads the leader's Hero.GetPerkValue for PartyLeader-role perks (MobileParty.cs:2886-2891).
        // Side effect: Well Built's primary effect is +5 HP to the hero personally (PartyRole.Personal,
        // DefaultPerks.cs:2094), so Hero.MaxHitPoints rises while HitPoints stays and the main hero ends below max.
        // That is why StartBattle takes the main hero's HP snapshot after this, on purpose.
        foreach (var (perk, primary, footOnly) in GivenPerks())
        {
            bool had = hero.GetPerkValue(perk);
            if (!had)
                hero.HeroDeveloper.AddPerk(perk);
            ctx.Info("perk/" + perk.StringId, primary ? perk.PrimaryBonus : perk.SecondaryBonus,
                ("role", (primary ? perk.PrimaryRole : perk.SecondaryRole).ToString()), ("foot_only", footOnly),
                ("had_before", had), ("has_now", hero.GetPerkValue(perk)));
        }
        s.HeroHasOtherHpPerks = OtherHpPerks().Any(hero.GetPerkValue);

        // BanditPartyComponent.CreateLooterParty (BanditPartyComponent.cs:111-115) with no template gives an empty
        // roster at the given position (:28-37); ActualClan is set from the args (:150-155). The related settlement
        // is only its home (:54-61); the nearest town or village is used, as the spawn behaviour uses one
        // (BanditSpawnCampaignBehavior.cs:399-403, 444-453).
        Clan clan = Clan.BanditFactions.FirstOrDefault(c => c.StringId == LooterClanId)
                    ?? throw new InvalidOperationException("looter clan not found");
        CharacterObject looter = CharacterObject.Find(LooterTroopId)
                                 ?? throw new InvalidOperationException("looter troop not found");
        CampaignVec2 position = MobileParty.MainParty.Position;
        Settlement home = Settlement.All.Where(x => x.IsTown || x.IsVillage)
                              .OrderBy(x => x.Position.DistanceSquared(position)).FirstOrDefault()
                          ?? throw new InvalidOperationException("no town or village found");
        MobileParty party = BanditPartyComponent.CreateLooterParty(LooterPartyId, clan, home, false, null, position);
        party.MemberRoster.AddToCounts(looter, Looters);
        s.Looters = party;

        ctx.Stage("campaign_battle_prepared", ("recruit", recruit.StringId),
            ("main_party_healthy", PartyBase.MainParty.NumberOfHealthyMembers),
            ("looter_party", party.StringId), ("looters", party.MemberRoster.TotalManCount), ("home", home.StringId),
            ("other_hp_perks", s.HeroHasOtherHpPerks));
    }

    private static void StartBattle(RunContext ctx, State s)
    {
        MobileParty looters = s.Looters ?? throw new InvalidOperationException("looter party missing");

        // RestartPlayerEncounter(defenderParty, attackerParty) (PlayerEncounter.cs:577-585): player attacks.
        PlayerEncounter.RestartPlayerEncounter(looters.Party, PartyBase.MainParty, forcePlayerOutFromSettlement: false);
        PlayerEncounter.StartBattle();   // FieldBattleEventComponent for two mobile parties (:759-761)
        PlayerEncounter.Update();        // Begin → Wait (:998-1007)

        MapEvent battle = PlayerEncounter.Battle ?? throw new InvalidOperationException("PlayerEncounter.Battle is null");
        // One fail line only: a wrong side throws (TestRunner.FailUnit writes it), a right side writes a pass line.
        if (battle.PlayerSide != BattleSideEnum.Attacker)
            throw new InvalidOperationException($"player_side: expected Attacker, got {battle.PlayerSide}");
        ctx.Result("player_side", BattleSideEnum.Attacker.ToString(), battle.PlayerSide.ToString(), true);

        // Other parties near the battle may join (AddNearbyPartiesToPlayerMapEvent, :763-765); every involved
        // party's healthy members are expected to spawn (battle size permitting).
        var parties = battle.InvolvedParties.ToList();
        s.ExpectedHumans = parties.Sum(p => p.NumberOfHealthyMembers);
        ctx.Info("involved_parties", parties.Count,
            ("parties", parties.Select(p => $"{p.Id}:{p.Side}:{p.NumberOfHealthyMembers}").ToArray()));

        s.HeroHp = Hero.MainHero.HitPoints;
        s.HeroMaxHp = Hero.MainHero.MaxHitPoints;

        ctx.Probe = null;
        ctx.ProbeArmed = true;
        // The encounter menu's Attack consequence. Its MenuCallbackArgs is only read on the settlement and siege
        // branches (MenuHelper.cs:221-289), never for a field battle (:290-316).
        MenuHelper.EncounterAttackConsequence(new MenuCallbackArgs((MenuContext?)null, TextObject.GetEmpty()));
        ctx.Stage("campaign_battle_start", ("expected_humans", s.ExpectedHumans), ("hero_hp", s.HeroHp),
            ("hero_max_hp", s.HeroMaxHp));
    }

    private static void Assert(RunContext ctx, State s, AgentProbe probe)
    {
        probe.Flush();
        List<ProbedAgent> humans = probe.Agents.Where(a => a.IsHuman && a.Character is CharacterObject).ToList();
        PartyBase main = PartyBase.MainParty;
        PartyBase? looterParty = s.Looters?.Party;

        ctx.Result("humans_spawned", s.ExpectedHumans, humans.Count, humans.Count > 0,
            ("attackers", humans.Count(a => a.Side == BattleSideEnum.Attacker)),
            ("defenders", humans.Count(a => a.Side == BattleSideEnum.Defender)),
            ("note", "expected = healthy members of every involved party; the battle size may spawn fewer"));

        List<ProbedAgent> mainTroops = humans.Where(a => !a.IsHero && a.Combatant == main).ToList();
        List<ProbedAgent> looterTroops = humans.Where(a => !a.IsHero && looterParty != null && a.Combatant == looterParty).ToList();
        ctx.True("main_party_troops_spawned", mainTroops.Count > 0, ("count", mainTroops.Count));
        ctx.True("looters_spawned", looterTroops.Count > 0, ("count", looterTroops.Count));

        int mismatches = 0;
        void Mismatch(string name, object? expected, object? actual, ProbedAgent a)
        {
            mismatches++;
            if (mismatches <= MaxMismatchLines)
            {
                ctx.Result(name, expected, actual, false, ("character", a.Character?.StringId),
                    ("pre_base", a.BuildBaseHealthLimit), ("pre_limit", a.BuildHealthLimit), ("pre_health", a.BuildHealth),
                    ("base", a.BaseHealthLimit), ("limit", a.HealthLimit), ("health", a.Health), ("read", a.Read));
            }
        }

        // ---- Troops: formula base, Sandbox flat bonus, Ironflesh scaling ----
        int withBonus = 0, mainWithBonus = 0;
        float perkPrimary = DefaultPerks.Polearm.HardyFrontline.PrimaryBonus;
        float perkFoot = DefaultPerks.Athletics.WellBuilt.SecondaryBonus;
        foreach (ProbedAgent a in humans.Where(a => !a.IsHero))
        {
            var c = (CharacterObject)a.Character!;
            int formula = c.MaxHitPoints();
            if (!a.Read)
            {
                Mismatch("troop_not_read", true, false, a);
                continue;
            }
            if (!Same(a.BuildBaseHealthLimit, formula))
                Mismatch("troop_base_is_formula", formula, a.BuildBaseHealthLimit, a);
            if (!Same(a.BuildHealth, a.BuildHealthLimit))
                Mismatch("troop_sandbox_full", a.BuildHealthLimit, a.BuildHealth, a);

            float expected = a.BuildHealthLimit <= a.BuildBaseHealthLimit
                ? a.BuildHealthLimit
                : MathF.Round(AsymHp.ScalePartyPerkBonus(a.BuildBaseHealthLimit, a.BuildHealthLimit));
            if (!Same(a.HealthLimit, expected))
                Mismatch("troop_limit_scaled", expected, a.HealthLimit, a);
            if (!Same(a.Health, a.HealthLimit))
                Mismatch("troop_health_full", a.HealthLimit, a.Health, a);
            if (!Same(a.BaseHealthLimit, a.BuildBaseHealthLimit))
                Mismatch("troop_base_unchanged", a.BuildBaseHealthLimit, a.BaseHealthLimit, a);

            bool bonus = a.BuildHealthLimit > a.BuildBaseHealthLimit;
            if (bonus) withBonus++;
            if (a.Combatant == main)
            {
                if (bonus) mainWithBonus++;
                // Hardy Frontline applies to every troop on land; Well Built to foot troops. Exact only when the hero
                // has none of the other troop HP perks.
                float flat = perkPrimary + (a.HasMount ? 0f : perkFoot);
                float actualFlat = a.BuildHealthLimit - a.BuildBaseHealthLimit;
                bool ok = s.HeroHasOtherHpPerks ? actualFlat >= perkPrimary - 1e-3f : Same(actualFlat, flat);
                if (!ok)
                    Mismatch("main_troop_flat_bonus", flat, actualFlat, a);
            }
            else if (looterParty != null && a.Combatant == looterParty)
            {
                // No leader hero → no party perks (SandboxAgentStatCalculateModel.cs:634-641): nothing to scale.
                if (bonus || !Same(a.HealthLimit, formula) || !Same(a.Health, formula))
                    Mismatch("looter_untouched", formula, a.HealthLimit, a);
            }
        }

        ctx.Info("troops_with_bonus", withBonus, ("main_party", mainWithBonus), ("main_party_troops", mainTroops.Count),
            ("looters", looterTroops.Count));
        ctx.True("main_party_troop_has_bonus", mainWithBonus > 0, ("main_party_troops", mainTroops.Count),
            ("msg", mainWithBonus > 0 ? null : "no main-party troop got a party-leader perk bonus: perks not applied?"));

        // One line per (party, character): formula base, Sandbox limit, Ironflesh limit.
        foreach (var g in humans.Where(a => !a.IsHero)
                     .GroupBy(a => (Party: (a.Combatant as PartyBase)?.Id ?? "?", Id: a.Character!.StringId, a.HasMount))
                     .OrderBy(g => g.Key.Party, StringComparer.Ordinal).ThenBy(g => g.Key.Id, StringComparer.Ordinal))
        {
            ProbedAgent first = g.First();
            ctx.Info("character/" + g.Key.Party + "/" + g.Key.Id, first.HealthLimit, ("count", g.Count()),
                ("mounted", g.Key.HasMount), ("base", first.BuildBaseHealthLimit), ("sandbox_limit", first.BuildHealthLimit),
                ("ironflesh_limit", first.HealthLimit), ("health", first.Health));
        }

        // DESIGN §4.1 style example on a real agent: base + flat bonus → scaled.
        ProbedAgent? example = mainTroops.Where(a => a.Read && a.BuildHealthLimit > a.BuildBaseHealthLimit)
            .OrderBy(a => a.BuildBaseHealthLimit).FirstOrDefault();
        if (example != null)
        {
            ctx.Info("design_example", example.HealthLimit, ("character", example.Character!.StringId),
                ("base", example.BuildBaseHealthLimit), ("flat_bonus", example.BuildHealthLimit - example.BuildBaseHealthLimit),
                ("vanilla_style_limit", example.BuildHealthLimit), ("scaled_limit", example.HealthLimit));
        }

        // ---- Heroes: untouched ----
        List<ProbedAgent> heroes = humans.Where(a => a.IsHero).ToList();
        ProbedAgent? mainHero = heroes.FirstOrDefault(a => ((CharacterObject)a.Character!).HeroObject == Hero.MainHero);
        if (ctx.True("main_hero_agent_found", mainHero != null, ("heroes", heroes.Count)))
        {
            ProbedAgent h = mainHero!;
            ctx.Result("main_hero_limit", s.HeroMaxHp, h.HealthLimit,
                h.Read && Same(h.HealthLimit, s.HeroMaxHp) && Same(h.BuildHealthLimit, s.HeroMaxHp),
                ("pre_limit", h.BuildHealthLimit), ("base", h.BaseHealthLimit));
            ctx.Result("main_hero_health", s.HeroHp, h.Health,
                h.Read && Same(h.Health, s.HeroHp) && Same(h.BuildHealth, s.HeroHp), ("pre_health", h.BuildHealth));
        }
        foreach (ProbedAgent h in heroes.Where(a => a != mainHero))
        {
            Hero? hero = ((CharacterObject)h.Character!).HeroObject;
            if (hero == null || !h.Read || !Same(h.HealthLimit, h.BuildHealthLimit) || !Same(h.Health, h.BuildHealth)
                || !Same(h.HealthLimit, hero.MaxHitPoints))
                Mismatch("hero_untouched", hero?.MaxHitPoints, h.HealthLimit, h);
        }

        ctx.Equal("agent_mismatches", 0, mismatches, ("humans", humans.Count), ("heroes", heroes.Count));
    }

    /// <summary>
    /// Back on the map: close the encounter and remove the looters if they still exist. The mission produced no
    /// result, so PlayerEncounter.Finish (PlayerEncounter.cs:849-901, 1350-1353) finds no winner and its
    /// FieldBattleEventComponent calls PlayerEncounter.LeaveBattle (FieldBattleEventComponent.cs:301-307), which
    /// finalises the map event because the main party leads its side (PlayerEncounter.cs:1392-1403).
    /// </summary>
    private static void FinishEncounter(RunContext ctx, State s)
    {
        bool hadEncounter = PlayerEncounter.Current != null;
        if (hadEncounter)
            PlayerEncounter.Finish();
        MobileParty? looters = s.Looters;
        bool looterActive = looters != null && looters.IsActive;
        if (looterActive)
            DestroyPartyAction.Apply(null, looters);
        ctx.Info("encounter_closed", hadEncounter, ("looters_destroyed", looterActive));
        ctx.True("encounter_cleared", PlayerEncounter.Current == null && MobileParty.MainParty.MapEvent == null,
            ("player_encounter", PlayerEncounter.Current != null), ("map_event", MobileParty.MainParty.MapEvent != null));
        ctx.True("back_on_map", GameStateManager.Current?.ActiveState is MapState);
    }

    private static bool Same(float actual, float expected) => Math.Abs(actual - expected) < 1e-3f;

    private static Step WaitSpawned(RunContext ctx, State s, Stopwatch clock, string name, double quietSeconds)
    {
        int lastCount = -1;
        double lastChange = 0;
        return new Step(name, () =>
        {
            AgentProbe probe = ctx.Probe ?? throw new InvalidOperationException("probe missing");
            probe.Flush();
            double now = clock.Elapsed.TotalSeconds;
            if (probe.Agents.Count != lastCount)
            {
                lastCount = probe.Agents.Count;
                lastChange = now;
            }
            if (probe.Humans >= s.ExpectedHumans || now - lastChange > quietSeconds)
            {
                ctx.Stage("campaign_battle_" + name, ("humans", probe.Humans), ("expected", s.ExpectedHumans),
                    ("agents", probe.Agents.Count));
                return StepResult.Done;
            }
            return StepResult.Continue;
        }, SpawnTimeoutSeconds);
    }

    private static Step WaitOnce(double seconds, string name)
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
}
