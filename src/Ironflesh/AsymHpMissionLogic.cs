using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace Ironflesh;

/// <summary>
/// Agent HP post-processing (DESIGN §5.1 hook 2, PLAN step 3). Added to every mission in
/// IronfleshSubModule.OnMissionBehaviorInitialize, which Mission.AfterStart calls before any agent exists
/// (MB/Mission.cs:3369-3383). OnAgentBuild runs after BuildAgent, so after AgentStatCalculateModel.InitializeAgentStats
/// (MB/Mission.cs:3830-3843); it is also called for the mount (:3830-3833), which IsHuman filters out.
/// </summary>
public sealed class AsymHpMissionLogic : MissionLogic
{
    /// <summary>Full name of the vanilla custom-battle game type (TaleWorlds.MountAndBlade.CustomBattle.dll,
    /// CustomGame.cs:11-13). Matched by name so the mod needs no reference to that assembly.</summary>
    internal const string CustomGameTypeName = "TaleWorlds.MountAndBlade.CustomBattle.CustomGame";

    private enum Mode { Unknown, Campaign, CustomBattle, None }

    private Mode _mode = Mode.Unknown;

    public override void OnAgentBuild(Agent agent, Banner banner)
    {
        base.OnAgentBuild(agent, banner);
        if (agent == null || !agent.IsHuman || agent.Character == null)
            return;

        try
        {
            if (_mode == Mode.Unknown)
                _mode = DetectMode(Game.Current?.GameType);
            if (_mode == Mode.Campaign)
                OnCampaignAgentBuild(agent);
            else if (_mode == Mode.CustomBattle)
                OnNonCampaignAgentBuild(agent);
        }
        catch (Exception e)
        {
            // A throw here would escape into Mission.SpawnAgent; the agent keeps the HP it was built with.
            Debug.Print($"[Ironflesh] OnAgentBuild: {e}");
        }
    }

    /// <summary>
    /// True for the vanilla custom battle (CustomGame or a subclass of it). Every other non-campaign game type is
    /// left alone: multiplayer, EditorGame, and game types added by other mods (the four vanilla GameType subclasses
    /// are Campaign, CustomGame, EditorGame and MultiplayerGame).
    /// </summary>
    internal static bool IsCustomBattle(GameType? gameType)
    {
        for (Type? t = gameType?.GetType(); t != null && t != typeof(object); t = t.BaseType)
            if (t.FullName == CustomGameTypeName)
                return true;
        return false;
    }

    private static Mode DetectMode(GameType? gameType)
    {
        if (gameType is Campaign)
            return Mode.Campaign;
        if (!GameNetwork.IsMultiplayer && IsCustomBattle(gameType))
            return Mode.CustomBattle;
        return Mode.None;
    }

    /// <summary>
    /// Custom battle (IsCustomBattle). Health comes from BasicCharacterObject
    /// (race monster hit_points, 100 for humans; Core/BasicCharacterObject.cs:236-239) through the Agent.Character
    /// setter (MB/Agent.cs:1268-1283), and CustomBattleAgentStatCalculateModel never writes health (DESIGN §1.1), so
    /// the troop formula is applied here to every human, generals included.
    /// </summary>
    private static void OnNonCampaignAgentBuild(Agent agent)
    {
        float hp = MathF.Round(AsymHp.TroopCore(agent.Character));
        agent.BaseHealthLimit = hp;
        agent.HealthLimit = hp;
        agent.Health = hp;
    }

    private static void OnCampaignAgentBuild(Agent agent)
    {
        // Veteran battles (DESIGN §4.3.2 "Main hero", PLAN step 5): the main hero earns a battle only if an agent was
        // built for him in this MapEvent; autoresolve lists him in the troops without him fighting. The current
        // battle is MapEvent.PlayerMapEvent = MobileParty.MainParty?.MapEvent (MapEvent.cs:102); null in town,
        // arena and other non-battle missions, which MarkMainHeroFought ignores. Must run before the IsHero return.
        if (agent.IsHero && agent.Character == CharacterObject.PlayerCharacter)
            IronfleshVeteranBehavior.MarkMainHeroFought(MapEvent.PlayerMapEvent);

        // Heroes are already consistent: their agent max HP is Character.MaxHitPoints() (Sandbox
        // GetEffectiveMaxHealth, SandboxAgentStatCalculateModel.cs:600-675; heroes skip the write at :81-82), i.e. our
        // CharacterStatsModel, the same source the write-back clamps to (DESIGN §1.5).
        if (agent.IsHero)
            return;

        // Troops: Sandbox set HealthLimit = BaseHealthLimit + flat party-leader perks and Health = HealthLimit
        // (SandboxAgentStatCalculateModel.cs:81-82). BaseHealthLimit is CharacterObject.MaxHitPoints(), i.e.
        // TroopCore, from the Agent.Character setter (MB/Agent.cs:1268-1283).
        float baseHp = agent.BaseHealthLimit;
        float limit = agent.HealthLimit;
        if (limit <= baseHp)
            return;

        float scaled = ScaledTroopHealthLimit(baseHp, limit);
        bool wasFull = agent.Health >= limit;
        agent.HealthLimit = scaled;
        // Keep a full agent full; never raise an agent that an earlier behaviour deliberately left below full.
        agent.Health = wasFull ? scaled : Math.Min(agent.Health, scaled);
    }

    /// <summary>
    /// The HealthLimit written for a campaign troop agent: AsymHp.ScalePartyPerkBonus, rounded so Health (which the
    /// setter ceils, MB/Agent.cs:1333-1340) never exceeds HealthLimit. A limit at or below the base is returned
    /// unchanged. Internal so the in-game harness can check it against the pure formula (party_perk_scaling).
    /// </summary>
    internal static float ScaledTroopHealthLimit(float baseHp, float healthLimit)
        => healthLimit <= baseHp ? healthLimit : MathF.Round(AsymHp.ScalePartyPerkBonus(baseHp, healthLimit));
}
