using System.Reflection;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>Small readers shared by the tests. They recompute from game data and never call Ironflesh adapters.</summary>
internal static class GameAccess
{
    public static CharacterStatsModel Model => Campaign.Current.Models.CharacterStatsModel;

    /// <summary>
    /// MBGameModel&lt;T&gt;.BaseModel is protected (TaleWorlds.Core/MBGameModel.cs:5), so read it by reflection.
    /// </summary>
    public static CharacterStatsModel? BaseOf(CharacterStatsModel model)
    {
        PropertyInfo? p = typeof(MBGameModel<CharacterStatsModel>).GetProperty("BaseModel",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        return p?.GetValue(model) as CharacterStatsModel;
    }

    /// <summary>The model Ironflesh wraps; throws when the registered model is not a wrapper with a base.</summary>
    public static CharacterStatsModel RequireBase()
        => BaseOf(Model) ?? throw new InvalidOperationException(
            $"CharacterStatsModel {Model.GetType().FullName} has no BaseModel");

    /// <summary>Best of One-handed, Two-handed and Polearm (DESIGN §4.1), read independently of AsymHp.BestMelee.</summary>
    public static int BestMelee(BasicCharacterObject c)
        => Math.Max(c.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded), c.GetSkillValue(DefaultSkills.Polearm)));

    public static int BestMelee(Hero h)
        => Math.Max(h.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(h.GetSkillValue(DefaultSkills.TwoHanded), h.GetSkillValue(DefaultSkills.Polearm)));

    /// <summary>The wrapped model's perk total, as AsymHpCharacterStatsModel reads it (result minus vanilla 100).</summary>
    public static float BasePerkTotal(CharacterObject c)
        => RequireBase().MaxHitpoints(c, false).ResultNumber - Ironflesh.AsymHp.VanillaBaseHp;

    /// <summary>
    /// The Athletics MightyBlow epic-perk share of vanilla max HP, recomputed here with the exact call of
    /// DefaultCharacterStatsModel.MaxHitpoints (CS/GameComponents/DefaultCharacterStatsModel.cs:39) on a probe
    /// value of 100, so a bug in Ironflesh's own AsymHp.MightyBlowShare adapter is caught rather than mirrored.
    /// </summary>
    public static float MightyBlowShare(CharacterObject c)
    {
        var probe = new ExplainedNumber(100f);
        PerkHelper.AddEpicPerkBonusForCharacter(DefaultPerks.Athletics.MightyBlow, c, DefaultSkills.Athletics,
            isPrimaryBonus: false, ref probe,
            Campaign.Current.Models.CharacterDevelopmentModel.MaxSkillRequiredForEpicPerkBonus);
        return probe.ResultNumber - 100f;
    }

    /// <summary>
    /// Adds a term the way ExplainedNumber.Add does: values within 1e-5 of zero are dropped
    /// (TaleWorlds.Core/ExplainedNumber.cs:199, MBMath.ApproximatelyEqualsTo with epsilon 1e-5).
    /// </summary>
    public static float AddLikeExplainedNumber(float sum, float value)
        => Math.Abs(value) <= 1e-5f ? sum : sum + value;
}
