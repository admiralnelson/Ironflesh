using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace Ironflesh;

/// <summary>
/// Replaces the flat 100 max HP with the asymmetric formula (DESIGN §4.1-4.3, §5.1 hook 1). It decorates the
/// previously registered model: everything it does not change is forwarded to <c>BaseModel</c>, and vanilla
/// perk bonuses are read from <c>BaseModel</c> so perks added by other mods' models are kept.
/// </summary>
public sealed class AsymHpCharacterStatsModel : CharacterStatsModel
{
    private static readonly TextObject CoreText = new("{=!}Constitution");
    private static readonly TextObject PerkText = new("{=!}Perks (scaled)");
    private static readonly TextObject VetXpText = new("{=!}Veteran (experience)");
    private static readonly TextObject VetBattlesText = new("{=!}Veteran (battles)");

    public override int MaxCharacterTier => BaseModel.MaxCharacterTier;

    public override int GetTier(CharacterObject character) => BaseModel.GetTier(character);

    // 20% of max instead of a flat 20 (DESIGN §5.2 row 2), only once the roster cache is kept in sync; see
    // AsymHp.ScaledWoundedLimit. No recursion: MaxHitpoints never calls this.
    public override int WoundedHitPointLimit(Hero hero)
        => AsymHp.ScaledWoundedLimit
            ? Math.Max(1, MathF.Round(AsymHp.WoundedFrac * hero.MaxHitPoints))
            : BaseModel.WoundedHitPointLimit(hero);

    public override ExplainedNumber MaxHitpoints(CharacterObject character, bool includeDescriptions = false)
    {
        // Perk total of the wrapped model(s). 0 for regular troops, whose personal perks never apply (DESIGN §1.1).
        float perks = BaseModel.MaxHitpoints(character, false).ResultNumber - AsymHp.VanillaBaseHp;

        // A CharacterObject is a hero only once HeroObject is set; during Hero creation (Hero.cs:2021) it still
        // takes the troop path, which is safe.
        Hero? hero = character.HeroObject;
        if (hero == null)
        {
            var troop = new ExplainedNumber(AsymHp.TroopCore(character), includeDescriptions, CoreText);
            if (perks != 0f)
                troop.Add(perks, PerkText);
            troop.LimitMin(1f);
            return troop;
        }

        // Athletics stays out of HP. Clamp at 0 in case a non-vanilla base model never added MightyBlow.
        perks = Math.Max(0f, perks - AsymHp.MightyBlowShare(character));
        var result = new ExplainedNumber(AsymHp.HeroCore(hero), includeDescriptions, CoreText);
        if (perks != 0f)
            result.Add(perks * AsymHp.HeroPerkScale, PerkText);

        // Veteran growth (DESIGN §4.3); no cap.
        float vetXp = AsymHp.VeteranXp(hero.HeroDeveloper?.TotalXp ?? 0);
        if (vetXp > 0f)
            result.Add(vetXp, VetXpText);
        float vetBattles = AsymHp.VeteranBattles(AsymHp.BattleCount(hero));
        if (vetBattles > 0f)
            result.Add(vetBattles, VetBattlesText);

        result.LimitMin(1f);
        return result;
    }
}
