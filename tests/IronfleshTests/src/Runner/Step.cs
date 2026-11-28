namespace IronfleshTests.Runner;

internal enum StepStatus
{
    /// <summary>Not finished: call again next frame.</summary>
    Continue,
    /// <summary>Finished: go to the next step.</summary>
    Done,
    /// <summary>Failed: the rest of the unit is skipped (TESTING §3.4).</summary>
    Fail,
    /// <summary>Not finished: call again after <see cref="StepResult.Seconds"/> real seconds.</summary>
    Wait,
}

internal readonly struct StepResult
{
    public StepStatus Status { get; }
    public string Message { get; }
    public double Seconds { get; }

    private StepResult(StepStatus status, string message, double seconds)
    {
        Status = status;
        Message = message;
        Seconds = seconds;
    }

    public static readonly StepResult Continue = new(StepStatus.Continue, "", 0);
    public static readonly StepResult Done = new(StepStatus.Done, "", 0);
    public static StepResult Fail(string message) => new(StepStatus.Fail, message, 0);
    public static StepResult Wait(double seconds) => new(StepStatus.Wait, "", seconds);
}

/// <summary>One unit of work, called once per frame from OnApplicationTick until it is Done or fails.</summary>
internal sealed class Step
{
    public const double DefaultTimeoutSeconds = 60;

    public string Name { get; }
    public Func<StepResult> Body { get; }
    public double TimeoutSeconds { get; }

    public Step(string name, Func<StepResult> body, double timeoutSeconds = DefaultTimeoutSeconds)
    {
        Name = name;
        Body = body;
        TimeoutSeconds = timeoutSeconds;
    }

    /// <summary>A step that runs once and is Done unless it throws.</summary>
    public static Step Once(string name, Action body, double timeoutSeconds = DefaultTimeoutSeconds)
        => new(name, () => { body(); return StepResult.Done; }, timeoutSeconds);
}

/// <summary>What a test needs before its steps run (TESTING §3.4). Tests with the same setup share it.</summary>
internal enum TestSetup
{
    /// <summary>Runs at the main menu, before any game is started.</summary>
    None,
    /// <summary>A fresh sandbox campaign after scripted character creation (TESTING §3.5).</summary>
    NewCampaign,
    /// <summary>
    /// A CustomGame at CustomBattleState (TESTING §3.5). Runs after the campaign group, once that game has ended;
    /// each test opens and ends its own mission.
    /// </summary>
    CustomBattle,
}

internal interface ITest
{
    string Name { get; }
    TestSetup Setup { get; }
    double TimeoutSeconds { get; }

    /// <summary>Called when the test starts, so steps may read game state that exists only then.</summary>
    IEnumerable<Step> CreateSteps(RunContext ctx);
}

/// <summary>
/// A test with its own cleanup (TESTING §3.4 "Cleanup"): the runner adds a unit after the test that always runs,
/// after a pass, a failure, a skipped test or a global timeout, like the group teardown. Its steps must cope with
/// any state the test may have left (nothing done yet, half done, a different game loaded). A failing cleanup step
/// counts as a harness error.
/// </summary>
internal interface ITestCleanup
{
    IEnumerable<Step> CreateCleanupSteps(RunContext ctx);
}

/// <summary>Base for tests that are one synchronous check.</summary>
internal abstract class SingleStepTest : ITest
{
    public abstract string Name { get; }
    public abstract TestSetup Setup { get; }
    public virtual double TimeoutSeconds => 60;

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        yield return Step.Once("run", () => Run(ctx));
    }

    protected abstract void Run(RunContext ctx);
}
