using System.Reflection;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterCreationContent;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace IronfleshTests.Driver;

/// <summary>
/// From "new campaign requested" to "campaign ready" (TESTING §2.5, §3.5): skip the campaign intro video, script
/// character creation, then wait for the ready check. Scripted creation and the video skip are unverified at
/// runtime (TESTING §6); the fallback is a hand-made fixture save.
/// </summary>
internal static class CreationDriver
{
    /// <summary>Module data loading for a new campaign; not measured.</summary>
    public const double LoadTimeoutSeconds = 600;

    public const double CreationTimeoutSeconds = 180;
    public const double ReadyTimeoutSeconds = 300;

    /// <summary>Real seconds between two NextStage calls, so each stage's screen gets a few frames (unverified need).</summary>
    public const double StageGapSeconds = 0.25;

    /// <summary>Seconds after a StopVideo call before trying again.</summary>
    public const double VideoRetrySeconds = 3;

    /// <summary>Preferred culture; the first offered culture is used if it is missing.</summary>
    public const string PreferredCulture = "empire";

    public static IEnumerable<Step> CreateCharacter(RunContext ctx)
    {
        yield return SkipIntroVideo(ctx);
        yield return new Step("wait_character_creation", () =>
            GameStateManager.Current?.ActiveState is CharacterCreationState ? StepResult.Done : StepResult.Continue,
            CreationTimeoutSeconds);
        yield return RunCharacterCreation(ctx);
        yield return WaitReady(ctx);
    }

    /// <summary>
    /// SandBoxGameManager.OnLoadFinished pushes a VideoPlaybackState outside development mode
    /// (SandBoxGameManager.cs:113-131). Its screen (GauntletVideoPlaybackScreen : VideoPlaybackScreen) keeps the
    /// player in the protected field _videoPlayerView; StopVideo() makes IsVideoFinished true, and the screen then
    /// calls VideoPlaybackState.OnVideoFinished once on its next frame (VideoPlaybackScreen.cs:24-41), which runs
    /// LaunchSandboxCharacterCreation. Reflection only, so no reference to TaleWorlds.MountAndBlade.View is needed.
    /// </summary>
    private static Step SkipIntroVideo(RunContext ctx)
    {
        double nextTry = 0;
        int stops = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return new Step("skip_intro_video", () =>
        {
            GameState? state = GameStateManager.Current?.ActiveState;
            if (state is CharacterCreationState)
            {
                ctx.Stage("intro_video_done", ("stop_calls", stops));
                return StepResult.Done;
            }
            if (state is not VideoPlaybackState || clock.Elapsed.TotalSeconds < nextTry)
                return StepResult.Continue;

            object? screen = ScreenManager.TopScreen;
            FieldInfo? field = FindField(screen?.GetType(), "_videoPlayerView");
            object? player = field?.GetValue(screen);
            if (player == null)
                return StepResult.Continue;   // screen not built yet, or the video already finished

            MethodInfo stop = player.GetType().GetMethod("StopVideo", BindingFlags.Public | BindingFlags.Instance, null,
                                  Type.EmptyTypes, null)
                              ?? throw new MissingMethodException(player.GetType().FullName, "StopVideo");
            stop.Invoke(player, null);
            stops++;
            nextTry = clock.Elapsed.TotalSeconds + VideoRetrySeconds;
            ctx.Stage("intro_video_stop", ("screen", screen!.GetType().FullName), ("call", stops));
            return StepResult.Continue;
        }, LoadTimeoutSeconds);
    }

    /// <summary>
    /// CharacterCreationState.OnActivate has already called NextStage once (CharacterCreationManager.cs:132-138).
    /// The culture is set first, because ApplyFinalEffects → ApplyCulture uses it (CharacterCreationContent.cs:131).
    /// Then NextStage per tick (CharacterCreationManager.cs:88-105); the last call runs ApplyFinalEffects and
    /// FinalizeCharacterCreationState → CleanAndPushState(MapState) (CharacterCreationState.cs:48-57). Narrative
    /// menus get no selection, so no narrative option effects are applied (unverified side effects).
    /// </summary>
    private static Step RunCharacterCreation(RunContext ctx)
    {
        bool cultureSet = false;
        int calls = 0;
        double nextCall = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        return new Step("character_creation", () =>
        {
            GameState? state = GameStateManager.Current?.ActiveState;
            if (state is MapState)
            {
                ctx.Stage("character_creation_done", ("next_stage_calls", calls));
                return StepResult.Done;
            }
            if (state is not CharacterCreationState cc)
                return StepResult.Continue;   // between states

            CharacterCreationManager manager = cc.CharacterCreationManager;
            if (!cultureSet)
            {
                CharacterCreationContent content = manager.CharacterCreationContent;
                List<CultureObject> cultures = content.GetCultures().ToList();
                if (cultures.Count == 0)
                    return StepResult.Fail("character creation offers no culture");
                CultureObject culture = cultures.FirstOrDefault(c => c.StringId == PreferredCulture) ?? cultures[0];
                content.SetSelectedCulture(culture, manager);
                cultureSet = true;
                ctx.Stage("culture_selected", ("culture", culture.StringId),
                    ("stages", manager.GetTotalStagesCount()), ("stage_index", manager.GetIndexOfCurrentStage()));
                nextCall = clock.Elapsed.TotalSeconds + StageGapSeconds;
                return StepResult.Continue;
            }

            if (clock.Elapsed.TotalSeconds < nextCall)
                return StepResult.Continue;
            if (calls > manager.GetTotalStagesCount() + 2)
                return StepResult.Fail($"NextStage called {calls} times without reaching MapState");

            string stage = manager.CurrentStage?.GetType().Name ?? "(none)";
            manager.NextStage();
            calls++;
            ctx.Stage("next_stage", ("from", stage), ("call", calls));
            nextCall = clock.Elapsed.TotalSeconds + StageGapSeconds;
            return StepResult.Continue;
        }, CreationTimeoutSeconds);
    }

    /// <summary>
    /// Ready check (TESTING §3.5): MapState active, Campaign.GameStarted (Campaign.cs:128),
    /// MBGameManager.IsLoaded and a main hero. Also used after loading a save.
    /// </summary>
    public static bool IsCampaignReady()
        => GameStateManager.Current?.ActiveState is MapState
           && Campaign.Current is { GameStarted: true }
           && MBGameManager.Current is { IsLoaded: true }
           && Hero.MainHero != null;

    /// <summary>
    /// Waits for <see cref="IsCampaignReady"/> and captures the main hero's HP on the first ready frame for new_hero_hp.
    /// </summary>
    private static Step WaitReady(RunContext ctx)
        => new("wait_campaign_ready", () =>
        {
            if (!IsCampaignReady())
                return StepResult.Continue;

            ctx.MainHeroHpAtReady = Hero.MainHero!.HitPoints;
            ctx.MainHeroMaxHpAtReady = Hero.MainHero.MaxHitPoints;
            ctx.Stage("campaign_ready", ("main_hero", Hero.MainHero.StringId),
                ("hit_points", ctx.MainHeroHpAtReady), ("max_hit_points", ctx.MainHeroMaxHpAtReady));
            return StepResult.Done;
        }, ReadyTimeoutSeconds);

    private static FieldInfo? FindField(Type? type, string name)
    {
        for (; type != null; type = type.BaseType)
        {
            FieldInfo? f = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
                                               | BindingFlags.DeclaredOnly);
            if (f != null)
                return f;
        }
        return null;
    }
}
