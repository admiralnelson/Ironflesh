using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace Ironflesh;

/// <summary>
/// Module entry point. Models are registered in <see cref="OnGameStart"/>, which runs after every module's
/// InitializeGameStarter, so Ironflesh wraps whatever model DADG (or anything else) registered last
/// (DESIGN §5.1). Behaviours added here are picked up afterwards (CS/Campaign.cs:1294,1318).
/// </summary>
public sealed class IronfleshSubModule : MBSubModuleBase
{
    /// <summary>
    /// Once per process: read Module/ironflesh.json (DESIGN §4.4.7) and attach the Harmony body lock (§4.4.4 #4).
    /// Both log and never throw.
    /// </summary>
    protected override void OnSubModuleLoad()
    {
        base.OnSubModuleLoad();
        IronfleshConfig.LoadAtStartup();
        BodyLock.Install();
    }

    protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
    {
        base.OnGameStart(game, gameStarterObject);
        AsymHp.ResetState();   // never let a previous campaign's behaviours or flags answer for this one
        if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter starter)
        {
            starter.AddModel<CharacterStatsModel>(new AsymHpCharacterStatsModel());
            starter.AddBehavior(new AsymHpCampaignBehavior());
            starter.AddBehavior(new IronfleshVeteranBehavior());   // sets AsymHp.BattleCountProvider (DESIGN §4.3)
            starter.AddBehavior(new IronfleshBodyBehavior());      // sets AsymHp.BodyTermProvider (DESIGN §4.4)
        }
    }

    public override void OnGameEnd(Game game)
    {
        base.OnGameEnd(game);
        AsymHp.ResetState();
    }

    /// <summary>
    /// Mission.AfterStart calls this after OnBeforeMissionBehaviorInitialize and before EarlyStart/AfterStart and
    /// before any agent is created (MB/Mission.cs:3369-3383), so OnAgentBuild fires for every agent.
    /// </summary>
    public override void OnMissionBehaviorInitialize(Mission mission)
    {
        base.OnMissionBehaviorInitialize(mission);
        mission.AddMissionBehavior(new AsymHpMissionLogic());
    }
}
