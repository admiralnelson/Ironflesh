using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace Ironflesh;

/// <summary>
/// Module entry point. Models are registered in <see cref="OnGameStart"/>, which runs after every module's
/// InitializeGameStarter, so Ironflesh wraps whatever model DADG (or anything else) registered last
/// (DESIGN §5.1).
/// </summary>
public sealed class IronfleshSubModule : MBSubModuleBase
{
    protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
    {
        base.OnGameStart(game, gameStarterObject);
        // Step 2: AddModel<CharacterStatsModel>(new IronfleshCharacterStatsModel()) for campaigns.
        // Step 4: AddBehavior(new IronfleshCampaignBehavior()).
    }

    public override void OnMissionBehaviorInitialize(Mission mission)
    {
        base.OnMissionBehaviorInitialize(mission);
        // Step 3: mission.AddMissionBehavior(new IronfleshMissionLogic()).
    }
}
