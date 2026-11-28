using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem.ComponentInterfaces;

namespace IronfleshTests.Tests;

/// <summary>
/// Step 2 registration (TESTING §5.1): the active CharacterStatsModel is Ironflesh's decorator, and it wraps the
/// previously registered model (vanilla DefaultCharacterStatsModel in the default profile, DADG's under dadg).
/// </summary>
internal sealed class ModelIsWrapperTest : SingleStepTest
{
    public override string Name => "model_is_wrapper";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        CharacterStatsModel model = GameAccess.Model;
        ctx.Result("active_model", nameof(AsymHpCharacterStatsModel), model.GetType().Name,
            model is AsymHpCharacterStatsModel, ("type", model.GetType().FullName));

        CharacterStatsModel? inner = GameAccess.BaseOf(model);
        ctx.True("base_model_present", inner != null && inner is not AsymHpCharacterStatsModel,
            ("base_type", inner?.GetType().FullName));
        if (ctx.Job.Profile == "default")
        {
            ctx.Result("base_model_vanilla", "DefaultCharacterStatsModel", inner?.GetType().Name,
                inner?.GetType().Name == "DefaultCharacterStatsModel");
        }
    }
}
