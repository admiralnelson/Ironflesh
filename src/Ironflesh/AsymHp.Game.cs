using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Core;

namespace Ironflesh;

/// <summary>
/// Game-state half of <see cref="AsymHp"/>: adapters that read characters and heroes and call the pure formulas in
/// AsymHp.Math.cs, plus the providers. These need <c>Game.Current</c> (DefaultSkills, DefaultCharacterAttributes) or
/// <c>Campaign.Current</c>, so they are tested in game only (TESTING §1, layer 2). No caching, no side effects.
/// </summary>
internal static partial class AsymHp
{
    // Providers run inside MaxHitpoints, which runs inside the Hero.HitPoints setter (Hero.cs:389-392). They must
    // be a pure dictionary lookup: never read HitPoints, MaxHitPoints, IsWounded or WoundedHealthLimit, and never
    // write HitPoints, or they recurse. They are reset in IronfleshSubModule.OnGameStart/OnGameEnd so a provider
    // from a previous campaign never answers for a newly loaded one.

    /// <summary>Battle counter for a hero (DESIGN §4.3). Set by the Veteran behaviour (PLAN step 5).</summary>
    internal static Func<Hero, int>? BattleCountProvider = null;

    /// <summary>Snapshotted body term for a hero (DESIGN §4.4). Set by the body behaviour (PLAN step 6).</summary>
    internal static Func<Hero, float>? BodyTermProvider = null;

    internal static void ResetProviders()
    {
        BattleCountProvider = null;
        BodyTermProvider = null;
    }

    /// <summary>
    /// Resets every piece of static per-game state: the providers, the Veteran and body behaviour instances, the
    /// native-height failure flag and the wounded-limit flag, which only the campaign behaviour may turn on once its
    /// roster resync works (AsymHpCampaignBehavior). The body config (AsymHp.Body) is per process and is kept.
    /// </summary>
    internal static void ResetState()
    {
        ResetProviders();
        ScaledWoundedLimit = false;
        IronfleshVeteranBehavior.ClearInstance();   // its mission mark must never reach another campaign
        IronfleshBodyBehavior.ClearInstance();      // its creation flag gates the body lock (BodyLockPatch)
        BodyReader.NativeFailed = false;
    }

    public static int BestMelee(BasicCharacterObject c)
        => Math.Max(c.GetSkillValue(DefaultSkills.OneHanded),
           Math.Max(c.GetSkillValue(DefaultSkills.TwoHanded),
                    c.GetSkillValue(DefaultSkills.Polearm)));

    /// <summary>
    /// "TroopHP" of DESIGN §4.1. Uses only the BasicCharacterObject API, so custom battle can call it too.
    /// </summary>
    public static float TroopCore(BasicCharacterObject c) => TroopCore(c.Level, BestMelee(c));

    /// <summary>
    /// Hero constitution before perks and veteran terms (DESIGN §4.2). For a hero, CharacterObject.Level returns
    /// HeroObject.Level (CS/CharacterObject.cs:196-203). Social is read only when Presence is on.
    /// </summary>
    public static float HeroCore(Hero h)
    {
        CharacterObject c = h.CharacterObject;
        bool presence = PresenceEnabled;
        return HeroCore(
            c.Level,
            h.GetAttributeValue(DefaultCharacterAttributes.Vigor),
            h.GetAttributeValue(DefaultCharacterAttributes.Endurance),
            BestMelee(c),
            c.GetSkillValue(DefaultSkills.Leadership),
            BodyTerm(h),
            presence ? h.GetAttributeValue(DefaultCharacterAttributes.Social) : 0,
            presence);
    }

    public static float BodyTerm(Hero h) => BodyTermProvider?.Invoke(h) ?? 0f;

    public static int BattleCount(Hero h) => BattleCountProvider?.Invoke(h) ?? 0;

    /// <summary>
    /// The Athletics MightyBlow epic-perk share of vanilla max HP, which Ironflesh removes because Athletics
    /// plays no part in HP (DESIGN §4.2). Computed with the same vanilla helper and arguments as
    /// DefaultCharacterStatsModel.MaxHitpoints (CS/GameComponents/DefaultCharacterStatsModel.cs:39), on a probe
    /// value. Exact because MightyBlow's secondary effect is a flat Add (DefaultPerks.cs:2113); a factor-type
    /// effect would scale with the real base instead of the probe.
    /// </summary>
    public static float MightyBlowShare(CharacterObject c)
    {
        var probe = new ExplainedNumber(VanillaBaseHp);
        PerkHelper.AddEpicPerkBonusForCharacter(DefaultPerks.Athletics.MightyBlow, c, DefaultSkills.Athletics,
            isPrimaryBonus: false, ref probe,
            Campaign.Current.Models.CharacterDevelopmentModel.MaxSkillRequiredForEpicPerkBonus);
        return probe.ResultNumber - VanillaBaseHp;
    }
}
