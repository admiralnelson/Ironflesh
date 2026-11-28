using System.Diagnostics;
using IronfleshTests.Driver;

namespace IronfleshTests.Runner;

/// <summary>
/// Step runner (TESTING §3.4). Ticked once per frame from OnApplicationTick on the main thread. The plan is a flat
/// list of units: wait for the menu, then per setup group (TestSetup) its setup, its tests and its teardown, then
/// the summary and done marker, then shutdown. Every step call is wrapped in try/catch, because an exception that
/// leaves OnApplicationTick reaches native code (TESTING §3.4). Teardown units always run.
/// </summary>
internal sealed class TestRunner
{
    private enum UnitKind { Setup, Test, Cleanup, Teardown, Finish, Shutdown }

    private sealed class Unit
    {
        public UnitKind Kind;
        public TestSetup? Group;          // null: needed by every group (the initial menu wait)
        public ITest? Test;
        public string Name = "";
        public Func<IEnumerable<Step>> Factory = () => Array.Empty<Step>();
        public List<Step>? Steps;
    }

    private readonly RunContext _ctx;
    private readonly Stopwatch _clock;
    private readonly double _deadline;
    private readonly List<Unit> _units = new();

    private int _unit;
    private int _step;
    private double _unitStart;
    private double _stepStart;
    private double _waitUntil;
    private bool _finished;

    private readonly HashSet<TestSetup> _failedGroups = new();
    private bool _abortAll;          // the menu never came up, or the global timeout hit
    private bool _globalTimedOut;
    private int _passed, _failed, _harnessErrors;
    private bool _summaryWritten;

    public TestRunner(RunContext ctx, Stopwatch clock, IReadOnlyList<ITest> registry)
    {
        _ctx = ctx;
        _clock = clock;
        _deadline = clock.Elapsed.TotalSeconds + ctx.Job.TimeoutSeconds;
        BuildPlan(registry);
    }

    public bool Finished => _finished;

    private void BuildPlan(IReadOnlyList<ITest> registry)
    {
        foreach (string name in _ctx.Job.Tests)
        {
            if (!registry.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                _harnessErrors++;
                _ctx.Writer.Write("fail", ("test", name), ("step", "(plan)"), ("msg", "unknown test name in job"));
            }
        }

        List<ITest> selected = registry.Where(t => _ctx.Job.Selects(t.Name)).ToList();
        _ctx.Writer.Write("plan", ("tests", selected.Select(t => t.Name).ToArray()), ("profile", _ctx.Job.Profile),
            ("timeout_s", _ctx.Job.TimeoutSeconds));

        _units.Add(new Unit
        {
            Kind = UnitKind.Setup, Group = null, Name = "wait_main_menu", Factory = () => MenuDriver.WaitForMenu(_ctx),
        });

        // Group order is the enum order: None (menu), NewCampaign, CustomBattle. Between two game groups the previous
        // game is ended before the next setup; after the last group the summary and done marker come first, then
        // the game is ended (order: summary, done, EndGame, quit).
        Unit? deferredTeardown = null;
        foreach (var group in selected.GroupBy(t => t.Setup).OrderBy(g => (int)g.Key))
        {
            TestSetup setup = group.Key;
            if (setup != TestSetup.None && deferredTeardown != null)
            {
                _units.Add(deferredTeardown);
                deferredTeardown = null;
            }

            if (setup == TestSetup.NewCampaign)
            {
                _units.Add(new Unit
                {
                    Kind = UnitKind.Setup, Group = setup, Name = "setup_new_campaign",
                    Factory = () => MenuDriver.StartNewCampaign(_ctx).Concat(CreationDriver.CreateCharacter(_ctx)),
                });
            }
            else if (setup == TestSetup.CustomBattle)
            {
                _units.Add(new Unit
                {
                    Kind = UnitKind.Setup, Group = setup, Name = "setup_custom_battle",
                    Factory = () => MenuDriver.StartCustomBattleGame(_ctx),
                });
            }

            foreach (ITest test in group)
            {
                _units.Add(new Unit { Kind = UnitKind.Test, Group = setup, Test = test, Name = test.Name, Factory = () => test.CreateSteps(_ctx) });
                // Per-test cleanup (ITestCleanup): always runs right after its test, like a teardown.
                if (test is ITestCleanup cleanup)
                {
                    _units.Add(new Unit
                    {
                        Kind = UnitKind.Cleanup, Group = setup, Name = test.Name + "/cleanup",
                        Factory = () => cleanup.CreateCleanupSteps(_ctx),
                    });
                }
            }

            if (setup != TestSetup.None)
            {
                deferredTeardown = new Unit
                {
                    Kind = UnitKind.Teardown, Group = setup, Name = "teardown_" + setup,
                    Factory = () => MenuDriver.EndGameAndWaitForMenu(_ctx),
                };
            }
        }

        _units.Add(new Unit { Kind = UnitKind.Finish, Name = "finish", Factory = () => new[] { Step.Once("summary", WriteSummary) } });
        if (deferredTeardown != null)
            _units.Add(deferredTeardown);
        _units.Add(new Unit { Kind = UnitKind.Shutdown, Name = "shutdown", Factory = () => MenuDriver.Quit(_ctx) });
    }

    public void Tick()
    {
        if (_finished)
            return;

        double now = _clock.Elapsed.TotalSeconds;
        if (!_globalTimedOut && now > _deadline)
        {
            _globalTimedOut = true;
            _abortAll = true;
            _harnessErrors++;
            _ctx.Writer.Write("fail", ("test", "(runner)"), ("step", "(global)"),
                ("msg", $"global timeout of {_ctx.Job.TimeoutSeconds}s reached"));
            Unit current = _units[_unit];
            if (current.Steps != null && current.Kind is UnitKind.Setup or UnitKind.Test)
            {
                FailUnit(current, current.Steps.Count > _step ? current.Steps[_step].Name : "(end)", "aborted by global timeout", null);
                return;
            }
        }

        Unit unit = _units[_unit];
        if (unit.Steps == null && !StartUnit(unit, now))
            return;

        if (now < _waitUntil)
            return;

        Step step = unit.Steps![_step];
        if (now - _stepStart > step.TimeoutSeconds)
        {
            FailUnit(unit, step.Name, $"step timeout after {step.TimeoutSeconds}s", null);
            return;
        }
        if (unit.Kind == UnitKind.Test && now - _unitStart > unit.Test!.TimeoutSeconds)
        {
            FailUnit(unit, step.Name, $"test timeout after {unit.Test.TimeoutSeconds}s", null);
            return;
        }

        StepResult r;
        try
        {
            r = step.Body();
        }
        catch (Exception ex)
        {
            FailUnit(unit, step.Name, ex.GetType().Name + ": " + ex.Message, ex);
            return;
        }

        switch (r.Status)
        {
            case StepStatus.Continue:
                break;
            case StepStatus.Wait:
                _waitUntil = now + Math.Max(0, r.Seconds);
                break;
            case StepStatus.Fail:
                FailUnit(unit, step.Name, r.Message, null);
                break;
            case StepStatus.Done:
                _step++;
                _stepStart = _clock.Elapsed.TotalSeconds;
                _waitUntil = 0;
                if (_step >= unit.Steps.Count)
                    CompleteUnit(unit);
                break;
        }
    }

    /// <summary>Materialises the unit's steps, or skips it. Returns false when the unit was skipped.</summary>
    private bool StartUnit(Unit unit, double now)
    {
        bool skip = unit.Kind is UnitKind.Setup or UnitKind.Test
                    && (_abortAll || (unit.Group is { } g && _failedGroups.Contains(g)));
        if (skip)
        {
            if (unit.Kind == UnitKind.Test)
            {
                _failed++;
                _ctx.Writer.Write("fail", ("test", unit.Name), ("step", "(not run)"),
                    ("msg", _abortAll ? "run aborted before this test" : "setup failed"));
            }
            Advance();
            return false;
        }

        _ctx.CurrentTest = unit.Name;
        _ctx.CurrentTestFailed = false;
        try
        {
            unit.Steps = unit.Factory().ToList();
        }
        catch (Exception ex)
        {
            unit.Steps = new List<Step>();
            FailUnit(unit, "(create steps)", ex.GetType().Name + ": " + ex.Message, ex);
            return false;
        }

        _step = 0;
        _unitStart = now;
        _stepStart = now;
        _waitUntil = 0;
        if (unit.Kind == UnitKind.Test)
            _ctx.Writer.Write("test_start", ("test", unit.Name), ("setup", unit.Test!.Setup.ToString()));
        else
            _ctx.Stage(unit.Name + ":start");

        if (unit.Steps.Count == 0)
        {
            CompleteUnit(unit);
            return false;
        }
        return true;
    }

    private void CompleteUnit(Unit unit)
    {
        if (unit.Kind == UnitKind.Test)
        {
            bool pass = !_ctx.CurrentTestFailed;
            if (pass) _passed++; else _failed++;
            _ctx.Writer.Write("test_end", ("test", unit.Name), ("pass", pass),
                ("seconds", Math.Round(_clock.Elapsed.TotalSeconds - _unitStart, 2)));
        }
        else
        {
            _ctx.Stage(unit.Name + ":done");
        }

        if (unit.Kind == UnitKind.Shutdown)
        {
            _finished = true;
            return;
        }
        Advance();
    }

    private void FailUnit(Unit unit, string stepName, string message, Exception? ex)
    {
        _ctx.Writer.Write("fail", ("test", unit.Name), ("step", stepName), ("msg", message),
            ("exception", ex?.ToString()));

        switch (unit.Kind)
        {
            case UnitKind.Test:
                // A failed test must not leave an armed probe for the next mission or hold its mission's agents.
                _ctx.ProbeArmed = false;
                _ctx.Probe = null;
                _failed++;
                _ctx.Writer.Write("test_end", ("test", unit.Name), ("pass", false),
                    ("seconds", Math.Round(_clock.Elapsed.TotalSeconds - _unitStart, 2)));
                break;
            case UnitKind.Setup:
                _harnessErrors++;
                if (unit.Group is { } g) _failedGroups.Add(g);
                else _abortAll = true;
                break;
            case UnitKind.Cleanup:
            case UnitKind.Teardown:
            case UnitKind.Finish:
                _harnessErrors++;
                if (unit.Kind == UnitKind.Finish && !_summaryWritten)
                    TryWriteDoneFail();
                break;
            case UnitKind.Shutdown:
                // Nothing left to run: the runner script's timeout and kill are the backstop (TESTING §4).
                _finished = true;
                return;
        }
        Advance();
    }

    private void Advance()
    {
        _unit++;
        _step = 0;
        _waitUntil = 0;
        if (_unit >= _units.Count)
            _finished = true;
    }

    private void WriteSummary()
    {
        bool pass = _failed == 0 && _harnessErrors == 0 && _passed > 0;
        _ctx.Writer.Write("summary", ("passed", _passed), ("failed", _failed), ("harness_errors", _harnessErrors),
            ("pass", pass));
        _summaryWritten = true;
        ResultWriter.WriteDone(_ctx.Job.DoneFile, pass);
    }

    private void TryWriteDoneFail()
    {
        try { ResultWriter.WriteDone(_ctx.Job.DoneFile, false); }
        catch { /* the runner script reports a missing done marker as exit code 2 */ }
    }
}
