using System.Diagnostics;
using IronfleshTests.Runner;
using IronfleshTests.Tests;
using TaleWorlds.MountAndBlade;
using Debug = TaleWorlds.Library.Debug;

namespace IronfleshTests;

/// <summary>
/// In-game test harness (TESTING §3). Does nothing unless IRONFLESH_TEST_JOB names a job.txt (TESTING §2.6), so a
/// stray deploy is harmless. With a job it runs the selected tests from OnApplicationTick, writes JSON lines and a
/// done marker, ends the game and quits.
/// </summary>
public sealed class IronfleshTestsSubModule : MBSubModuleBase
{
    private readonly Stopwatch _clock = new();
    private RunContext? _ctx;
    private TestRunner? _runner;
    private bool _menuSeenOnce;
    private bool _tickFaulted;

    /// <summary>Every in-game test, in run order within its setup group (TESTING §5.1).</summary>
    private static IReadOnlyList<ITest> Registry() => new ITest[]
    {
        new HarnessLoadedTest(),
        new ModelIsWrapperTest(),
        new NewHeroHpTest(),
        // Before anything can credit a battle: counts must still equal the seeds.
        new VeteranSeedingTest(),
        new TroopHpFreshTest(),
        new HeroHpFreshTest(),
        new BodySnapshotTest(),
        // Swaps AsymHp.Body in memory and restores it in finally; nothing between the swap and the restore ticks.
        new BodyConfigTest(),
        new ExplainedLinesTest(),
        new WoundedLimitTest(),
        new HeroesClampedTest(),
        new WoundedCacheSyncTest(),
        new PartyPerkScalingTest(),
        // These change hero state (forced health, skills, the main hero's body, restored), so they run after the
        // read-only campaign checks.
        new BodyLockTest(),
        new HpClampTest(),
        new WoundedCacheResyncTest(),
        // Kills one lord (not a clan leader); no later test depends on him.
        new VeteranDeathCleanupTest(),
        // Kills a second lord (one with a body snapshot).
        new BodyDeathCleanupTest(),
        // Creates a wanderer and runs a few game hours until the hourly flush snapshots him; the cleanup removes him.
        new BodyNewHeroTest(),
        // The battle tests open real missions or run campaign time and change the main party (recruits, perks). A
        // failure mid-mission leaves the campaign teardown, whose EndGame also ends a running mission.
        new CampaignBattleHpTest(),
        new VeteranPlayerBattleTest(),
        new VeteranAiBattleTest(),
        // Last in the campaign group: it ends the game and loads its own save, so a later test would run in the
        // loaded game. Its cleanup always deletes the save.
        new VeteranSaveRoundtripTest(),
        // CustomBattle group: runs after the campaign has ended (TestRunner plan order).
        new CustomBattleHpTest(),
    };

    protected override void OnSubModuleLoad()
    {
        base.OnSubModuleLoad();
        try
        {
            Job? job = Job.FromEnvironment();
            if (job == null)
            {
                Debug.Print($"{ResultWriter.LogPrefix} loaded, {Job.EnvVar} not set: idle");
                return;
            }

            _clock.Start();
            var writer = new ResultWriter(job.ResultFile, _clock);
            _ctx = new RunContext(job, writer);
            writer.Write("loaded", ("job", job.Path), ("profile", job.Profile),
                ("assembly", typeof(IronfleshTestsSubModule).Assembly.Location));
            _runner = new TestRunner(_ctx, _clock, Registry());
        }
        catch (Exception ex)
        {
            // Without a usable job there is nowhere to write results: stay idle, the runner script times out.
            Debug.Print($"{ResultWriter.LogPrefix} job load failed: {ex}");
            _ctx = null;
            _runner = null;
        }
    }

    /// <summary>
    /// Fires every time the main menu becomes root, including after EndGame (Module.cs:452-462, 689-717). Never
    /// starts a game here. The focus setting is changed in memory only, never saved (TESTING §2.5).
    /// </summary>
    public override void OnInitialState()
    {
        base.OnInitialState();
        if (_ctx == null)
            return;

        try
        {
            if (!_menuSeenOnce)
            {
                _menuSeenOnce = true;
                BannerlordConfig.StopGameOnFocusLost = false;   // never BannerlordConfig.Save()
            }
            _ctx.AtMenu = true;
            _ctx.Stage("main_menu");
        }
        catch (Exception ex)
        {
            Debug.Print($"{ResultWriter.LogPrefix} OnInitialState failed: {ex}");
        }
    }

    /// <summary>
    /// Adds the agent probe when a test armed it (TESTING §3.3). OnBeforeMissionBehaviorInitialize runs before the
    /// OnBehaviorInitialize loop (MB/Mission.cs:3369-3383, MBSubModuleBase.cs:105), so the probe is a full behaviour.
    /// </summary>
    public override void OnBeforeMissionBehaviorInitialize(Mission mission)
    {
        base.OnBeforeMissionBehaviorInitialize(mission);
        if (_ctx == null || !_ctx.ProbeArmed || mission == null)
            return;
        try
        {
            var probe = new Driver.AgentProbe();
            mission.AddMissionBehavior(probe);
            _ctx.Probe = probe;
            _ctx.ProbeArmed = false;
            _ctx.Stage("agent_probe_added", ("scene", mission.SceneName));
        }
        catch (Exception ex)
        {
            Debug.Print($"{ResultWriter.LogPrefix} probe add failed: {ex}");
        }
    }

    protected override void OnApplicationTick(float dt)
    {
        base.OnApplicationTick(dt);
        if (_runner == null || _runner.Finished || _tickFaulted)
            return;

        // The runner catches step exceptions itself; this guard only covers a bug in the runner, because an
        // exception leaving OnApplicationTick reaches native code (TESTING §3.4).
        try
        {
            _runner.Tick();
        }
        catch (Exception ex)
        {
            _tickFaulted = true;
            Debug.Print($"{ResultWriter.LogPrefix} runner fault: {ex}");
            try
            {
                _ctx!.Writer.Write("fail", ("test", "(runner)"), ("step", "(tick)"), ("msg", ex.Message),
                    ("exception", ex.ToString()));
                ResultWriter.WriteDone(_ctx.Job.DoneFile, false);
            }
            catch
            {
                // nothing else to do; the runner script's timeout is the backstop
            }
        }
    }
}
