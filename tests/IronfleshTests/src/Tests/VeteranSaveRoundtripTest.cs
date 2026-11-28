using System.Text.RegularExpressions;
using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>
/// Save round trip of the Veteran counter (TESTING §3.7, §5.2 checklist "save round-trip keeps counts"):
/// <list type="number">
/// <item>Snapshot the behaviour's two dictionaries and the top lord's count and "Veteran (battles)" line.</item>
/// <item>Campaign.SaveHandler.SaveAs("ironflesh_test_&lt;run&gt;") only queues the save (SaveHandler.cs:61-64); MapState.OnTick
/// runs SaveTick while a save is queued (MapState.cs:131-134, SaveHandler.cs:84-121). Wait for OnSaveOverEvent
/// (CampaignEvents.cs:1033, raised by SaveHandler.OnSaveEnded :144-151) and assert ok. SaveLimitReached reports false
/// (Core/MBSaveLoad.cs:182-186).</item>
/// <item>EndGame and wait for the menu (MenuDriver), then load the save by name (MenuDriver.LoadSavedGame).</item>
/// <item>Assert: a new behaviour instance, both dictionaries identical (sentinel included), the provider set and
/// answering the saved count, the top lord's line unchanged, and the loaded slot name.</item>
/// </list>
/// Last in the campaign group, because the rest of the group would run in the loaded game. The cleanup always deletes
/// the save (MBSaveLoad.DeleteSaveGame, Core/MBSaveLoad.cs:199-212). A successful save also writes BannerlordConfig
/// (SandBoxSaveManager.cs:18-24, with the in-memory StopGameOnFocusLost = false); the runner restores that file.
/// AutoSaveInterval must be -1 (set by the runner, TESTING §4), so no autosave runs during the run.
/// </summary>
internal sealed class VeteranSaveRoundtripTest : ITest, ITestCleanup
{
    public const string SavePrefix = "ironflesh_test_";
    public const double SaveTimeoutSeconds = 120;

    public string Name => "veteran_save_roundtrip";
    public TestSetup Setup => TestSetup.NewCampaign;
    /// <summary>Save 120 + EndGame 180 + menu settle + load 600 + settle, plus slack.</summary>
    public double TimeoutSeconds => 1000;

    private sealed class State
    {
        public string SaveName = "";
        public object ListenerOwner = new();
        public bool SaveOver, SaveOk;
        public string? SavedAs;
        public IronfleshVeteranBehavior? Before;
        public Dictionary<string, int> Battles = new();
        public Dictionary<string, float> Fractions = new();
        // PLAN step 6: the body snapshots must survive the round trip too.
        public Dictionary<string, float>[] Body = Array.Empty<Dictionary<string, float>>();
        public string? TopLord;
        public int TopCount;
        public float? TopLine;
    }

    private State _s = new();

    /// <summary>"ironflesh_test_" + the run folder name (out\test-runs\&lt;run&gt;), reduced to [A-Za-z0-9_-].</summary>
    public static string SaveNameFor(RunContext ctx)
    {
        string run = "";
        try
        {
            run = Path.GetFileName(Path.GetDirectoryName(ctx.Job.ResultFile)) ?? "";
        }
        catch (ArgumentException)
        {
            // fall back to a timestamp below
        }
        run = Regex.Replace(run, "[^A-Za-z0-9_-]", "_");
        if (run.Length == 0)
            run = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        return SavePrefix + run;
    }

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = _s = new State { SaveName = SaveNameFor(ctx) };

        yield return Step.Once("snapshot_and_save", () => SnapshotAndSave(ctx, s));
        yield return new Step("wait_save_over", () =>
        {
            if (!s.SaveOver)
                return StepResult.Continue;
            ClearListener(s);
            ctx.Result("save_ok", true, s.SaveOk, s.SaveOk, ("name", s.SavedAs));
            ctx.True("save_file_exists", MBSaveLoad.IsSaveGameFileExists(s.SaveName), ("save", s.SaveName));
            return s.SaveOk ? StepResult.Done : StepResult.Fail("save failed (SaveLimitReached or write error)");
        }, SaveTimeoutSeconds);

        foreach (Step step in MenuDriver.EndGameAndWaitForMenu(ctx))
            yield return step;
        foreach (Step step in MenuDriver.LoadSavedGame(ctx, s.SaveName))
            yield return step;

        yield return Step.Once("assert", () => Assert(ctx, s));
    }

    public IEnumerable<Step> CreateCleanupSteps(RunContext ctx)
    {
        yield return Step.Once("delete_save", () =>
        {
            State s = _s;
            ClearListener(s);
            string name = s.SaveName.Length > 0 ? s.SaveName : SaveNameFor(ctx);
            bool exists = MBSaveLoad.IsSaveGameFileExists(name);
            bool deleted = exists && MBSaveLoad.DeleteSaveGame(name);
            ctx.Info("save_deleted", deleted, ("save", name), ("existed", exists),
                ("exists_now", MBSaveLoad.IsSaveGameFileExists(name)));
            if (exists && !deleted)
                throw new InvalidOperationException($"could not delete save {name}");
        });
    }

    private static void SnapshotAndSave(RunContext ctx, State s)
    {
        if (!(GameStateManager.Current?.ActiveState is MapState))
            throw new InvalidOperationException("MapState is not active (SaveTick runs from MapState.OnTick)");
        if (PlayerEncounter.Current != null)
            throw new InvalidOperationException("a player encounter is open");
        if (Campaign.Current.SaveHandler.IsSaving)
            throw new InvalidOperationException("a save is already running");
        CampaignBattleDriver.StopTime(ctx);
        ctx.Equal("autosave_disabled", -1, Campaign.Current.SaveHandler.AutoSaveInterval);

        IronfleshVeteranBehavior v = VeteranAccess.Require();
        s.Before = v;
        s.Battles = v.Battles.ToDictionary(p => p.Key, p => p.Value);
        s.Fractions = v.Fractions.ToDictionary(p => p.Key, p => p.Value);
        s.Body = BodyAccess.Copy(BodyAccess.Require());
        Hero? top = Hero.AllAliveHeroes.Where(h => h.IsLord && h != Hero.MainHero)
            .OrderByDescending(VeteranAccess.Count).ThenBy(h => h.StringId, StringComparer.Ordinal).FirstOrDefault();
        if (top != null)
        {
            s.TopLord = top.StringId;
            s.TopCount = VeteranAccess.Count(top);
            s.TopLine = VeteranAccess.BattlesLine(top);
        }
        ctx.Info("snapshot", s.Battles.Count, ("fractions", s.Fractions.Count), ("seeded", v.IsSeeded),
            ("main_hero", VeteranAccess.Count(Hero.MainHero)), ("top_lord", s.TopLord), ("top_count", s.TopCount),
            ("save", s.SaveName));

        // IMbEvent<bool,string>.AddNonSerializedListener; removed with IMbEventBase.ClearListeners (MbEvent.cs:45).
        CampaignEvents.OnSaveOverEvent.AddNonSerializedListener(s.ListenerOwner, (ok, name) =>
        {
            s.SaveOver = true;
            s.SaveOk = ok;
            s.SavedAs = name;
        });
        Campaign.Current.SaveHandler.SaveAs(s.SaveName);
        ctx.Stage("save_requested", ("save", s.SaveName));
    }

    private static void Assert(RunContext ctx, State s)
    {
        IronfleshVeteranBehavior? v = IronfleshVeteranBehavior.Instance;
        if (!ctx.True("behaviour_present", v != null))
            return;
        ctx.True("new_behaviour_instance", !ReferenceEquals(v, s.Before));
        ctx.Result("loaded_slot", s.SaveName, MBSaveLoad.ActiveSaveSlotName, MBSaveLoad.ActiveSaveSlotName == s.SaveName);
        ctx.True("seeded_after_load", v!.IsSeeded);
        ctx.True("provider_set_after_load", AsymHp.BattleCountProvider != null);

        var diffs = new List<string>();
        foreach (var p in s.Battles)
        {
            if (!v.Battles.TryGetValue(p.Key, out int n))
                diffs.Add($"{p.Key}: {p.Value} -> missing");
            else if (n != p.Value)
                diffs.Add($"{p.Key}: {p.Value} -> {n}");
        }
        foreach (var p in v.Battles)
            if (!s.Battles.ContainsKey(p.Key))
                diffs.Add($"{p.Key}: missing -> {p.Value}");
        ctx.Equal("battles_identical", 0, diffs.Count, ("saved", s.Battles.Count), ("loaded", v.Battles.Count),
            ("diffs", diffs.Take(20).ToArray()));

        var fdiffs = new List<string>();
        foreach (var p in s.Fractions)
            if (!v.Fractions.TryGetValue(p.Key, out float f) || Math.Abs(f - p.Value) > 1e-6f)
                fdiffs.Add(p.Key);
        foreach (var p in v.Fractions)
            if (!s.Fractions.ContainsKey(p.Key))
                fdiffs.Add(p.Key);
        ctx.Equal("fractions_identical", 0, fdiffs.Count, ("saved", s.Fractions.Count), ("loaded", v.Fractions.Count));
        BodyAccess.CompareAfterLoad(ctx, s.Body);

        if (s.TopLord == null)
        {
            ctx.True("top_lord_found", false);
            return;
        }
        Hero? top = Hero.AllAliveHeroes.FirstOrDefault(h => h.StringId == s.TopLord);
        if (!ctx.True("top_lord_after_load", top != null, ("hero", s.TopLord)))
            return;
        ctx.Equal("top_lord_provider", s.TopCount, AsymHp.BattleCount(top!), ("hero", s.TopLord));
        float? line = VeteranAccess.BattlesLine(top!);
        bool same = s.TopLine.HasValue == line.HasValue && (!line.HasValue || Math.Abs(line.Value - s.TopLine!.Value) < 1e-4f);
        ctx.Result("top_lord_battles_line", s.TopLine, line, same, ("hero", s.TopLord));
    }

    private static void ClearListener(State s)
    {
        try
        {
            if (Campaign.Current != null)
                CampaignEvents.OnSaveOverEvent.ClearListeners(s.ListenerOwner);
        }
        catch (Exception)
        {
            // CampaignEvents belongs to the ended campaign; nothing left to clear.
        }
    }
}
