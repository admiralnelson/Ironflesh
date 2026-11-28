using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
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
/// Encounter sequence (ran in game on 2026-11-28): <see cref="CampaignBattleDriver"/>, shared with
/// veteran_player_battle. PlayerEncounter.RestartPlayerEncounter(defender, attacker) + StartBattle + Update, as a
/// quest starts a field battle, then MenuHelper.EncounterAttackConsequence, the encounter menu's Attack consequence.
/// The menu conversation path (encounter_meeting → DoMeeting, PlayerEncounter.cs:1009-1056) is skipped on purpose,
/// because it needs the conversation UI. No game menu is opened, so nothing reacts when the mission returns to the
/// map; the test ends the mission and closes the encounter itself with no winner (PlayerEncounter.Finish →
/// LeaveBattle), then removes the looters.
/// </para>
/// </summary>
internal sealed class CampaignBattleHpTest : ITest
{
    public const int Recruits = 10;
    public const int Looters = 12;
    public const string LooterPartyId = "ironflesh_test_looters";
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
        public CampaignBattleDriver Driver = new("campaign_battle");
        public int HeroHp, HeroMaxHp;
        public bool HeroHasOtherHpPerks;
    }

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = new State();
        CampaignBattleDriver d = s.Driver;

        // One step, so the looters are created and the encounter is opened in the same map frame: no campaign tick
        // (AI or EncounterManager.HandleEncounters) runs while the looter party sits on the main party without an
        // encounter. Prepare also stops campaign time, which HandleEncounters checks (EncounterManager.cs:27).
        yield return Step.Once("prepare_and_start", () =>
        {
            Prepare(ctx, s);
            StartBattle(ctx, s);
        });

        yield return d.WaitMission(ctx);
        yield return d.WaitSpawned(ctx, "wait_spawned", CampaignBattleDriver.SpawnQuietSeconds);
        yield return CampaignBattleDriver.WaitOnce(CampaignBattleDriver.DeploymentGapSeconds, "deployment_gap");
        yield return CampaignBattleDriver.FinishDeployment(ctx);
        // Agents that spawn only after deployment (unverified whether any do) are probed too.
        yield return d.WaitSpawned(ctx, "wait_after_deployment", CampaignBattleDriver.AfterDeploymentQuietSeconds);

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

        yield return CampaignBattleDriver.EndMission(ctx);
        yield return Step.Once("finish_encounter", () => d.FinishEncounter(ctx, playerVictory: false));
        yield return CampaignBattleDriver.WaitBackOnMap(ctx);
    }

    /// <summary>Recruits and perks for the main party, then a looter party at the main party's position.</summary>
    private static void Prepare(RunContext ctx, State s)
    {
        CampaignBattleDriver.RequireOpenMap(requireHealthyHero: true);
        CampaignBattleDriver.StopTime(ctx);
        Hero hero = Hero.MainHero;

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

        MobileParty party = s.Driver.SpawnLootersAtMainParty(ctx, LooterPartyId, Looters);
        ctx.Stage("campaign_battle_prepared", ("recruit", recruit.StringId),
            ("main_party_healthy", PartyBase.MainParty.NumberOfHealthyMembers),
            ("looter_party", party.StringId), ("looters", party.MemberRoster.TotalManCount),
            ("home", party.HomeSettlement?.StringId), ("other_hp_perks", s.HeroHasOtherHpPerks));
    }

    private static void StartBattle(RunContext ctx, State s)
    {
        s.Driver.StartPlayerAttack(ctx);
        s.HeroHp = Hero.MainHero.HitPoints;
        s.HeroMaxHp = Hero.MainHero.MaxHitPoints;
        s.Driver.OpenMission(ctx);
        ctx.Stage("campaign_battle_start", ("expected_humans", s.Driver.ExpectedHumans), ("hero_hp", s.HeroHp),
            ("hero_max_hp", s.HeroMaxHp));
    }

    private static void Assert(RunContext ctx, State s, AgentProbe probe)
    {
        probe.Flush();
        List<ProbedAgent> humans = probe.Agents.Where(a => a.IsHuman && a.Character is CharacterObject).ToList();
        PartyBase main = PartyBase.MainParty;
        PartyBase? looterParty = s.Driver.Looters?.Party;

        ctx.Result("humans_spawned", s.Driver.ExpectedHumans, humans.Count, humans.Count > 0,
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

    private static bool Same(float actual, float expected) => Math.Abs(actual - expected) < 1e-3f;
}
