using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Driver;

/// <summary>One agent seen by <see cref="AgentProbe"/>.</summary>
internal sealed class ProbedAgent
{
    public Agent Agent = null!;
    public BasicCharacterObject? Character;
    public bool IsHuman;
    public bool IsMount;
    public bool IsHero;
    /// <summary>agent.HasMount when it was built: the condition Sandbox uses for the foot-only perks.</summary>
    public bool HasMount;
    public BattleSideEnum Side;
    /// <summary>agent.Origin.BattleCombatant: the PartyBase in a campaign battle, a CustomBattleCombatant otherwise.</summary>
    public IBattleCombatant? Combatant;

    /// <summary>Values in the probe's own OnAgentBuild, i.e. before any behaviour added later (AsymHpMissionLogic).</summary>
    public float BuildBaseHealthLimit, BuildHealthLimit, BuildHealth;

    /// <summary>Values read on the next probe flush, after every OnAgentBuild of that agent has run.</summary>
    public bool Read;
    public float BaseHealthLimit, HealthLimit, Health;
}

/// <summary>
/// Test MissionLogic that records every agent (TESTING §3.3, §3.5). IronfleshTestsSubModule adds it from
/// OnBeforeMissionBehaviorInitialize, so it gets OnBehaviorInitialize, but it sits in MissionBehaviors before
/// AsymHpMissionLogic, which Ironflesh adds later in OnMissionBehaviorInitialize (MB/Mission.cs:3369-3383). Its own
/// OnAgentBuild therefore sees the values before Ironflesh (Mission.cs:3834-3843 calls OnAgentBuild in list order),
/// and the final values are read on the next flush: from OnMissionTick, or from the test step, whichever comes first.
/// All OnAgentBuild calls for an agent run synchronously inside SpawnAgent, so a flush never sees a half-built agent.
/// </summary>
internal sealed class AgentProbe : MissionLogic
{
    private readonly List<ProbedAgent> _agents = new();
    private readonly List<ProbedAgent> _pending = new();

    public IReadOnlyList<ProbedAgent> Agents => _agents;

    public int Humans => _agents.Count(a => a.IsHuman);

    public override void OnAgentBuild(Agent agent, Banner banner)
    {
        base.OnAgentBuild(agent, banner);
        if (agent == null)
            return;
        var p = new ProbedAgent
        {
            Agent = agent,
            Character = agent.Character,
            IsHuman = agent.IsHuman,
            IsMount = agent.IsMount,
            IsHero = agent.IsHero,
            HasMount = agent.HasMount,
            Combatant = agent.Origin?.BattleCombatant,
            Side = agent.Team?.Side ?? BattleSideEnum.None,
            BuildBaseHealthLimit = agent.BaseHealthLimit,
            BuildHealthLimit = agent.HealthLimit,
            BuildHealth = agent.Health,
        };
        _agents.Add(p);
        _pending.Add(p);
    }

    public override void OnMissionTick(float dt)
    {
        base.OnMissionTick(dt);
        Flush();
    }

    /// <summary>Reads the final values of every agent built since the last flush.</summary>
    public void Flush()
    {
        foreach (ProbedAgent p in _pending)
        {
            p.BaseHealthLimit = p.Agent.BaseHealthLimit;
            p.HealthLimit = p.Agent.HealthLimit;
            p.Health = p.Agent.Health;
            p.Read = true;
        }
        _pending.Clear();
    }
}
