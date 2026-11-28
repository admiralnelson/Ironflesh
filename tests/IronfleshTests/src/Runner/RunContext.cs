namespace IronfleshTests.Runner;

/// <summary>Shared state for drivers and tests. Only touched on the main thread (OnApplicationTick).</summary>
internal sealed class RunContext
{
    public RunContext(Job job, ResultWriter writer)
    {
        Job = job;
        Writer = writer;
    }

    public Job Job { get; }
    public ResultWriter Writer { get; }

    /// <summary>Set by OnInitialState every time the main menu becomes root; cleared when a game is started.</summary>
    public bool AtMenu { get; set; }

    /// <summary>Name of the running test, or of the setup / teardown unit.</summary>
    public string CurrentTest { get; set; } = "";

    /// <summary>True once the running test has a failing result or a fail line.</summary>
    public bool CurrentTestFailed { get; set; }

    // ---- Values captured by the drivers for later tests ----

    /// <summary>Hero.MainHero.HitPoints on the first frame the new campaign is ready (new_hero_hp).</summary>
    public int? MainHeroHpAtReady { get; set; }

    /// <summary>Hero.MainHero.MaxHitPoints on the same frame.</summary>
    public int? MainHeroMaxHpAtReady { get; set; }

    /// <summary>
    /// When true, IronfleshTestsSubModule adds a new <see cref="Driver.AgentProbe"/> to the next mission and stores it
    /// in <see cref="Probe"/>. Armed by a test right before it opens a mission, disarmed when it is added.
    /// </summary>
    public bool ProbeArmed { get; set; }

    /// <summary>The probe of the last mission opened while armed.</summary>
    public Driver.AgentProbe? Probe { get; set; }

    /// <summary>Writes a result line for the running test; a failing one marks the test failed.</summary>
    public bool Result(string caseName, object? expected, object? actual, bool pass,
        params (string Key, object? Value)[] extra)
    {
        var fields = new List<(string, object?)>
        {
            ("test", CurrentTest), ("case", caseName), ("expected", expected), ("actual", actual), ("pass", pass),
        };
        fields.AddRange(extra);
        Writer.Write("result", fields.ToArray());
        if (!pass)
            CurrentTestFailed = true;
        return pass;
    }

    /// <summary>Equality check on integers, the usual case for HP.</summary>
    public bool Equal(string caseName, int expected, int actual, params (string Key, object? Value)[] extra)
        => Result(caseName, expected, actual, expected == actual, extra);

    /// <summary>Boolean assertion.</summary>
    public bool True(string caseName, bool condition, params (string Key, object? Value)[] extra)
        => Result(caseName, true, condition, condition, extra);

    /// <summary>Informational line: never fails the test.</summary>
    public void Info(string caseName, object? value, params (string Key, object? Value)[] extra)
    {
        var fields = new List<(string, object?)> { ("test", CurrentTest), ("case", caseName), ("value", value) };
        fields.AddRange(extra);
        Writer.Write("info", fields.ToArray());
    }

    /// <summary>Records a stage of the setup drivers (useful when a run hangs).</summary>
    public void Stage(string name, params (string Key, object? Value)[] extra)
    {
        var fields = new List<(string, object?)> { ("name", name) };
        fields.AddRange(extra);
        Writer.Write("stage", fields.ToArray());
    }
}
