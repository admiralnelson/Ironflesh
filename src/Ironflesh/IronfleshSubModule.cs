using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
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
        AsymHp.ResetProviders();   // never let a previous campaign's behaviours answer for this one
        if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter starter)
        {
            starter.AddModel<CharacterStatsModel>(new AsymHpCharacterStatsModel());
            // Step 4: AddBehavior(new AsymHpCampaignBehavior()).
            // Step 5: AddBehavior(new IronfleshVeteranBehavior()) — sets AsymHp.BattleCountProvider.
            // Step 6: AddBehavior(new IronfleshBodyBehavior()) — sets AsymHp.BodyTermProvider.
        }
    }

    public override void OnGameEnd(Game game)
    {
        base.OnGameEnd(game);
        AsymHp.ResetProviders();
    }

    public override void OnMissionBehaviorInitialize(Mission mission)
    {
        base.OnMissionBehaviorInitialize(mission);
        // Step 3: mission.AddMissionBehavior(new AsymHpMissionLogic()).
    }
}
