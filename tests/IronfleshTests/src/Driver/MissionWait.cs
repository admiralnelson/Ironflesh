using System.Diagnostics;
using IronfleshTests.Runner;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Driver;

/// <summary>Shared wait for a test that opened a mission with an armed <see cref="AgentProbe"/>.</summary>
internal static class MissionWait
{
    /// <summary>The wait fails itself this long before its step timeout, so the fail line says what was missing.</summary>
    public const double ReportMarginSeconds = 5;

    /// <summary>
    /// Done when a mission is open, the probe is attached and at least one human spawned. Shortly before
    /// <paramref name="timeoutSeconds"/> it fails with the last seen state (mission, active game state, probe
    /// armed/attached, humans), instead of the runner's bare "step timeout".
    /// </summary>
    public static Step ForMission(RunContext ctx, string name, double timeoutSeconds)
    {
        Stopwatch? clock = null;
        bool missionSeen = false;
        return new Step(name, () =>
        {
            clock ??= Stopwatch.StartNew();
            Mission? mission = Mission.Current;
            if (mission != null && !missionSeen)
            {
                missionSeen = true;
                ctx.Info(name + "/mission_seen", Math.Round(clock.Elapsed.TotalSeconds, 2),
                    ("scene", mission.SceneName), ("probe_attached", ctx.Probe != null));
            }
            if (mission != null && ctx.Probe != null && ctx.Probe.Humans > 0)
                return StepResult.Done;
            if (clock.Elapsed.TotalSeconds > timeoutSeconds - ReportMarginSeconds)
            {
                return StepResult.Fail($"no spawned human after {Math.Round(clock.Elapsed.TotalSeconds)}s: "
                                       + $"mission={(mission != null)}, state={GameStateManager.Current?.ActiveState?.GetType().Name ?? "null"}, "
                                       + $"probe_armed={ctx.ProbeArmed}, probe_attached={ctx.Probe != null}, "
                                       + $"agents={ctx.Probe?.Agents.Count ?? 0}, humans={ctx.Probe?.Humans ?? 0}");
            }
            return StepResult.Continue;
        }, timeoutSeconds);
    }
}
