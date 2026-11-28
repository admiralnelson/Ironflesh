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
        new TroopHpFreshTest(),
        new HeroHpFreshTest(),
        new ExplainedLinesTest(),
        new WoundedLimitVanillaTest(),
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
