using System.Diagnostics;
using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.CustomBattle;
using TaleWorlds.MountAndBlade.CustomBattle.CustomBattle;

namespace IronfleshTests.Tests;

/// <summary>
/// Custom-battle agent HP (PLAN step 3, TESTING §3.5, §5.2): every human agent, generals included, has
/// BaseHealthLimit == HealthLimit == Health == round(TroopCore(level, best melee)) after OnAgentBuild
/// (AsymHpMissionLogic.OnNonCampaignAgentBuild); mounts keep the value they were built with.
/// <para>
/// The sides are built the way CustomBattleHelper.GetCustomBattleParties does (CustomBattleHelper.cs:180-221):
/// player side with Side set and the player added and made general, enemy side with its commander added. Looters are
/// not loaded in a CustomGame: SandBox's bandits.xml lists only the Campaign game types (SandBox/SubModule.xml:73-77).
/// The looter entry is kept on purpose: it is expected to be missing, is logged as troop_missing and skipped, and
/// the recruits on both sides cover the lowest tier. The battle is a "Battle" on battle_terrain_029
/// (CustomBattleData.cs:17), summer, 6:00, player commander and defender.
/// </para>
/// </summary>
internal sealed class CustomBattleHpTest : ITest
{
    public const string Scene = CustomBattleData.CoreContentDefaultSceneName;
    public const string Season = "summer";
    public const float TimeOfDay = 6f;

    public const double MissionLoadTimeoutSeconds = 300;
    public const double SpawnTimeoutSeconds = 120;
    /// <summary>Spawning counts as settled when no new agent appeared for this long (unverified need).</summary>
    public const double SpawnQuietSeconds = 15;
    public const double DeploymentGapSeconds = 3;
    public const double AfterDeploymentSeconds = 2;
    public const double EndMissionTimeoutSeconds = 120;
    public const int MaxMismatchLines = 20;

    private static readonly (string Id, int Count)[] PlayerTroops =
    {
        ("imperial_recruit", 3), ("imperial_infantryman", 3), ("imperial_legionary", 2), ("imperial_archer", 2),
    };

    private static readonly (string Id, int Count)[] EnemyTroops =
    {
        ("looter", 3), ("sturgian_recruit", 3), ("sturgian_warrior", 3), ("sturgian_spearman", 2),
    };

    public string Name => "custom_battle_hp";
    public TestSetup Setup => TestSetup.CustomBattle;
    public double TimeoutSeconds => 600;

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        int expectedHumans = 0;
        var clock = Stopwatch.StartNew();

        yield return Step.Once("start_battle", () =>
        {
            ctx.Probe = null;
            ctx.ProbeArmed = true;
            expectedHumans = StartBattle(ctx);
        });

        yield return new Step("wait_mission", () =>
            Mission.Current != null && ctx.Probe != null && ctx.Probe.Humans > 0 ? StepResult.Done : StepResult.Continue,
            MissionLoadTimeoutSeconds);

        int lastCount = -1;
        double lastChange = 0;
        yield return new Step("wait_spawned", () =>
        {
            AgentProbe probe = ctx.Probe!;
            probe.Flush();
            double now = clock.Elapsed.TotalSeconds;
            if (probe.Agents.Count != lastCount)
            {
                lastCount = probe.Agents.Count;
                lastChange = now;
            }
            if (probe.Humans >= expectedHumans || now - lastChange > SpawnQuietSeconds)
            {
                ctx.Stage("custom_battle_spawned", ("humans", probe.Humans), ("expected", expectedHumans),
                    ("agents", probe.Agents.Count));
                return StepResult.Done;
            }
            return StepResult.Continue;
        }, SpawnTimeoutSeconds);

        yield return WaitOnce(DeploymentGapSeconds, "deployment_gap");

        // TESTING §3.5: DeploymentHandler.FinishDeployment (DeploymentHandler.cs:63-66), checked with
        // Mission.IsDeploymentFinished (Mission.cs:1131). Not needed for the HP values, which are set at spawn, so a
        // failure here is logged and the test goes on.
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

        yield return WaitOnce(AfterDeploymentSeconds, "after_deployment");

        yield return Step.Once("assert", () =>
        {
            ctx.Info("deployment_finished", Mission.Current?.IsDeploymentFinished);
            Assert(ctx, ctx.Probe!, expectedHumans);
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
            // MissionState pops back to CustomBattleState once the mission is over (MissionState.cs:109-114).
            if (Mission.Current != null || !(GameStateManager.Current?.ActiveState is CustomBattleState))
                return StepResult.Continue;
            ctx.Probe = null;   // drop the ended mission's agents; on failure TestRunner.FailUnit clears it
            return StepResult.Done;
        }, EndMissionTimeoutSeconds);
    }

    /// <summary>Builds both sides and opens the mission. Returns the number of humans expected to spawn.</summary>
    private static int StartBattle(RunContext ctx)
    {
        var om = Game.Current.ObjectManager;
        BasicCharacterObject player = om.GetObject<BasicCharacterObject>("commander_1")
                                      ?? throw new InvalidOperationException("commander_1 not found");
        BasicCharacterObject enemyCommander = om.GetObject<BasicCharacterObject>("commander_2")
                                              ?? om.GetObject<BasicCharacterObject>("commander_11")
                                              ?? throw new InvalidOperationException("no enemy commander found");
        BasicCultureObject playerCulture = om.GetObject<BasicCultureObject>("empire")
                                           ?? throw new InvalidOperationException("culture empire not found");
        BasicCultureObject enemyCulture = om.GetObject<BasicCultureObject>("sturgia") ?? playerCulture;

        var playerParty = new CustomBattleCombatant(new TextObject("Ironflesh test player"), playerCulture,
            new Banner(playerCulture.Banner, playerCulture.Color, playerCulture.Color2), BattleEnvironment.Land);
        var enemyParty = new CustomBattleCombatant(new TextObject("Ironflesh test enemy"), enemyCulture,
            new Banner(enemyCulture.Banner, enemyCulture.Color, enemyCulture.Color2), BattleEnvironment.Land);

        playerParty.Side = BattleSideEnum.Defender;
        playerParty.AddCharacter(player, 1);
        playerParty.SetGeneral(player);
        enemyParty.Side = BattleSideEnum.Attacker;
        enemyParty.AddCharacter(enemyCommander, 1);

        int expected = 2 + AddTroops(ctx, playerParty, PlayerTroops) + AddTroops(ctx, enemyParty, EnemyTroops);

        CustomBattleData data = CustomBattleHelper.PrepareBattleData(player, null, playerParty, enemyParty,
            CustomBattlePlayerSide.Defender, CustomBattlePlayerType.Commander, CustomBattleHelper.DefaultBattleGameTypeStringId,
            Scene, Season, TimeOfDay, null, null, null, 0, false, "");
        ctx.Stage("custom_battle_start", ("scene", Scene), ("player", player.StringId),
            ("enemy_commander", enemyCommander.StringId), ("expected_humans", expected));
        CustomBattleHelper.StartGame(data);
        return expected;
    }

    private static int AddTroops(RunContext ctx, CustomBattleCombatant party, (string Id, int Count)[] troops)
    {
        int added = 0;
        foreach (var (id, count) in troops)
        {
            BasicCharacterObject? c = Game.Current.ObjectManager.GetObject<BasicCharacterObject>(id);
            if (c == null)
            {
                ctx.Info("troop_missing", id, ("note", "not loaded in this game type; skipped"));
                continue;
            }
            party.AddCharacter(c, count);
            added += count;
        }
        return added;
    }

    private static void Assert(RunContext ctx, AgentProbe probe, int expectedHumans)
    {
        probe.Flush();
        List<ProbedAgent> humans = probe.Agents.Where(a => a.IsHuman && a.Character != null).ToList();
        List<ProbedAgent> mounts = probe.Agents.Where(a => !a.IsHuman).ToList();

        ctx.Result("humans_spawned", expectedHumans, humans.Count, humans.Count >= expectedHumans,
            ("attackers", humans.Count(a => a.Side == BattleSideEnum.Attacker)),
            ("defenders", humans.Count(a => a.Side == BattleSideEnum.Defender)));
        ctx.True("both_sides_spawned", humans.Any(a => a.Side == BattleSideEnum.Attacker)
                                       && humans.Any(a => a.Side == BattleSideEnum.Defender));

        int mismatches = 0;
        foreach (ProbedAgent a in humans)
        {
            int expected = ExpectedHp(a.Character!);
            bool ok = a.Read && Same(a.BaseHealthLimit, expected) && Same(a.HealthLimit, expected) && Same(a.Health, expected);
            if (ok)
                continue;
            mismatches++;
            if (mismatches <= MaxMismatchLines)
            {
                ctx.Result("agent/" + a.Character!.StringId, expected, a.HealthLimit, false,
                    ("base_health_limit", a.BaseHealthLimit), ("health", a.Health), ("read", a.Read));
            }
        }

        // One line per character: the formula value, the agent value and what the agent had before Ironflesh.
        foreach (var g in humans.GroupBy(a => a.Character!.StringId).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            ProbedAgent first = g.First();
            BasicCharacterObject c = first.Character!;
            int expected = ExpectedHp(c);
            ctx.Result("character/" + g.Key, expected, first.HealthLimit,
                g.All(a => a.Read && Same(a.HealthLimit, expected) && Same(a.Health, expected) && Same(a.BaseHealthLimit, expected)),
                ("count", g.Count()), ("level", c.Level), ("best_melee", GameAccess.BestMelee(c)),
                ("before_ironflesh", first.BuildHealthLimit), ("is_hero", c.IsHero));
        }

        ctx.Equal("human_mismatches", 0, mismatches, ("humans", humans.Count));

        // Mounts are filtered out by IsHuman in AsymHpMissionLogic, so their values stay as built.
        int mountChanged = mounts.Count(m => m.Read && (!Same(m.HealthLimit, m.BuildHealthLimit) || !Same(m.Health, m.BuildHealth)));
        ctx.Equal("mounts_unchanged", 0, mountChanged, ("mounts", mounts.Count));
    }

    /// <summary>round(TroopCore) recomputed from the character's own data, as MathF.Round does (Library/MathF.cs:154).</summary>
    private static int ExpectedHp(BasicCharacterObject c)
        => MathF.Round(AsymHp.TroopCore(c.Level, GameAccess.BestMelee(c)));

    private static bool Same(float actual, float expected) => Math.Abs(actual - expected) < 1e-3f;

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
