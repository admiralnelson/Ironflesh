using System.Diagnostics;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using Debug = TaleWorlds.Library.Debug;

namespace Ironflesh;

/// <summary>
/// Campaign-side fixes for HP values the model alone cannot correct (DESIGN §5.1 hook 3, §5.2 rows 2, 4, 5;
/// PLAN step 4). Registered in IronfleshSubModule.OnGameStart. Stores no save data. Every handler is guarded: an
/// exception would otherwise propagate into the campaign loop (likely sources: the reflection call, Hero.MaxHitPoints
/// through another mod's model, TroopCore on an unusual character).
/// </summary>
public sealed class AsymHpCampaignBehavior : CampaignBehaviorBase
{
    public override void RegisterEvents()
    {
        CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
        CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
        CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
        CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        CampaignEvents.HeroGainedSkill.AddNonSerializedListener(this, OnHeroGainedSkill);
        CampaignEvents.HeroLevelledUp.AddNonSerializedListener(this, OnHeroLevelledUp);
        CampaignEvents.PerkOpenedEvent.AddNonSerializedListener(this, OnPerkOpened);
        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationIsOver);
    }

    public override void SyncData(IDataStore dataStore)
    {
        // Nothing saved: everything here is recomputed from heroes and rosters.
    }

    private void OnSessionLaunched(CampaignGameStarter starter)
    {
        Guard(nameof(OnSessionLaunched), () => ClampAllHeroes());

        // The scaled wounded limit (DESIGN §5.2 row 2) is safe only while the roster caches can be recounted. Turn
        // it on first, then recount every roster so the caches built at load time (vanilla limit 20,
        // TroopRoster.CalculateCachedStatsOnLoad, TroopRoster.cs:138-144) match the new limit.
        if (WoundedCacheResync.Available)
        {
            AsymHp.ScaledWoundedLimit = true;
            GuardResync(nameof(OnSessionLaunched), () =>
            {
                var clock = Stopwatch.StartNew();
                int fixedRosters = WoundedCacheResync.ResyncAll();
                Debug.Print($"[Ironflesh] Scaled wounded limit on; roster resync fixed {fixedRosters} rosters in "
                            + $"{clock.Elapsed.TotalMilliseconds:F1} ms.");
            });
        }
        else
        {
            AsymHp.ScaledWoundedLimit = false;
        }
    }

    private void OnDailyTick() => Guard(nameof(OnDailyTick), () => ClampAllHeroes());

    private void OnHourlyTick()
    {
        // Safety net. The handlers below close the stale windows at their known sources; max HP can also move with
        // attribute points (no campaign event) and through other mods' models.
        if (AsymHp.ScaledWoundedLimit)
            GuardResync(nameof(OnHourlyTick), () => WoundedCacheResync.ResyncAll());
    }

    /// <summary>
    /// Recount every party of a battle as it starts. OnMapEventStarted fires at the end of MapEvent.Initialize, after
    /// the attacker, defender and settlement parties have joined their sides (MapEvent.cs:690-703). The battle's
    /// healthy-hero count and the post-battle party-destruction check read the cache (MapEventSide.cs:248, 414), so it
    /// must be right before the battle, not only after it.
    /// </summary>
    private void OnMapEventStarted(MapEvent mapEvent, PartyBase attackerParty, PartyBase defenderParty)
        => ResyncMapEvent(nameof(OnMapEventStarted), mapEvent);

    /// <summary>
    /// Battle HP writes go through the setter, so the cache follows them; this pass is a cheap extra check of the
    /// parties that just fought (MapEventEnded fires before the sides are cleared, MapEvent.cs:1476).
    /// </summary>
    private void OnMapEventEnded(MapEvent mapEvent) => ResyncMapEvent(nameof(OnMapEventEnded), mapEvent);

    private static void ResyncMapEvent(string handler, MapEvent? mapEvent)
    {
        if (!AsymHp.ScaledWoundedLimit || mapEvent == null)
            return;
        GuardResync(handler, () =>
        {
            foreach (PartyBase party in mapEvent.InvolvedParties.ToList())
                WoundedCacheResync.ResyncParty(party);
        });
    }

    // Max HP, and with it the 20% wounded limit, moves with skills, level and perks without an HP write, so
    // TroopRoster's incremental count (TroopRoster.cs:299-302, 632-636) would drift and could even go negative.
    // HeroGainedSkill fires after SetSkillValue (HeroDeveloper.cs:228-230), HeroLevelledUp after the level change
    // (:315), PerkOpenedEvent after the perk is set (Hero.cs:1328-1332).
    private void OnHeroGainedSkill(Hero hero, SkillObject skill, int change, bool shouldNotify) => ResyncHero(hero);

    private void OnHeroLevelledUp(Hero hero, bool shouldNotify) => ResyncHero(hero);

    private void OnPerkOpened(Hero hero, PerkObject perk) => ResyncHero(hero);

    /// <summary>
    /// Recounts every roster after a bulk max-HP change made outside this behaviour (the Veteran seeding at session
    /// launch). No-op while the scaled limit is off. Guarded.
    /// </summary>
    internal static void ResyncAllRosters(string handler)
    {
        if (AsymHp.ScaledWoundedLimit)
            GuardResync(handler, () => WoundedCacheResync.ResyncAll());
    }

    /// <summary>
    /// Recounts the given rosters once each, after the max HP of heroes in them moved (the Veteran credit of a whole
    /// MapEvent). No-op while the scaled limit is off. Guarded.
    /// </summary>
    internal static void ResyncParties(IEnumerable<PartyBase> parties)
    {
        if (!AsymHp.ScaledWoundedLimit)
            return;
        GuardResync(nameof(ResyncParties), () =>
        {
            foreach (PartyBase party in parties)
                WoundedCacheResync.ResyncParty(party);
        });
    }

    /// <summary>Recounts a hero's party and prison rosters after its max HP moved. Also used by the Veteran behaviour.</summary>
    internal static void ResyncHero(Hero? hero)
    {
        if (!AsymHp.ScaledWoundedLimit || hero == null)
            return;
        // The only rosters the HitPoints setter notifies (Hero.cs:392-398).
        GuardResync(nameof(ResyncHero), () =>
        {
            WoundedCacheResync.ResyncParty(hero.PartyBelongedTo?.Party);
            WoundedCacheResync.ResyncParty(hero.PartyBelongedToAsPrisoner);
        });
    }

    /// <summary>
    /// Full HP for the main hero after character creation (DESIGN §5.2 row 4). SetMainHeroInitialStats writes 100
    /// (CharacterCreationContent.cs:138-148), which the setter clamps to the max of that moment, before skills and
    /// attributes are final. The event fires for i = 0..9 at the very end of FinalizeCharacterCreationState
    /// (CharacterCreationState.cs:48-57, CampaignEvents.cs:1465-1470); vanilla listeners act at i == 1 and i == 8
    /// (advanced start), so i == 9 is the last point. Since PLAN step 6 IronfleshBodyBehavior, which registers later
    /// and so runs first (CS/MbEvent.cs:24-43), takes the body snapshot and refills the main hero itself; this refill
    /// is then a no-op, kept so the HP fix does not depend on the body behaviour.
    /// </summary>
    private void OnCharacterCreationIsOver(int index)
    {
        if (index != 9)
            return;
        Guard(nameof(OnCharacterCreationIsOver), () =>
        {
            Hero? main = Hero.MainHero;
            if (main != null && main.IsAlive)
                main.HitPoints = main.MaxHitPoints;
        });
    }

    private static void Guard(string handler, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] {handler}: {e}");
        }
    }

    /// <summary>
    /// Like Guard, but a failed resync turns the scaled wounded limit off for the rest of the session and recounts
    /// once more under the vanilla limit, so the caches match the limit now in force and the failure does not repeat
    /// every hour. The next session launch tries again.
    /// </summary>
    private static void GuardResync(string handler, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] {handler}: roster resync failed; scaled wounded limit off for this session. {e}");
            AsymHp.ScaledWoundedLimit = false;
            try
            {
                WoundedCacheResync.ResyncAll();
            }
            catch (Exception e2)
            {
                Debug.Print($"[Ironflesh] {handler}: vanilla-limit recount also failed. {e2}");
            }
        }
    }

    /// <summary>
    /// HitPoints = Min(HitPoints, MaxHitPoints) for every living hero (DESIGN §5.2 row 5). The Hero.HitPoints setter
    /// clamps only on a write and returns early when the value is unchanged (Hero.cs:377-392), so writing the same
    /// value would not clamp; writing MaxHitPoints only when HP is above it does, and lowers HP to a value above the
    /// wounded limit, so OnHeroWounded never fires from here. Callers guard it.
    /// </summary>
    internal static int ClampAllHeroes()
    {
        int clamped = 0;
        foreach (Hero hero in Hero.AllAliveHeroes.ToList())
            clamped += ClampHero(hero);
        foreach (Hero hero in Hero.DeadOrDisabledHeroes.ToList())
            if (hero.IsAlive)
                clamped += ClampHero(hero);
        if (clamped > 0)
            Debug.Print($"[Ironflesh] Clamped HP of {clamped} heroes to their max HP.");
        return clamped;
    }

    /// <summary>HitPoints = Min(HitPoints, MaxHitPoints) for one hero; 1 when it wrote. Callers guard it.</summary>
    internal static int ClampHero(Hero? hero)
    {
        if (hero?.CharacterObject == null)
            return 0;
        int max = hero.MaxHitPoints;
        if (hero.HitPoints <= max)
            return 0;
        hero.HitPoints = max;
        return 1;
    }
}

/// <summary>
/// Recounts TroopRoster's cached wounded-hero total (DESIGN §5.2 row 2). The cache (_totalWoundedHeroes,
/// TroopRoster.cs:29) changes only when an HP write crosses the wounded limit (:632-636, Hero.cs:392-399), but a
/// limit of 20% of max HP also moves when max HP changes. The private InitializeCachedData (:146-173) recounts all
/// four cached totals from the roster data and has no other side effect (it also sets the write-only _isInitialized
/// flag). It is called through a delegate created once by reflection; if that fails, Available is false and the
/// scaled limit stays off.
/// </summary>
internal static class WoundedCacheResync
{
    private static readonly Action<TroopRoster>? Recount = CreateRecount();

    public static bool Available => Recount != null;

    private static Action<TroopRoster>? CreateRecount()
    {
        try
        {
            MethodInfo? method = typeof(TroopRoster).GetMethod("InitializeCachedData",
                BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method == null || method.ReturnType != typeof(void))
            {
                Debug.Print("[Ironflesh] TroopRoster.InitializeCachedData not found; the scaled wounded limit stays off.");
                return null;
            }
            return (Action<TroopRoster>)Delegate.CreateDelegate(typeof(Action<TroopRoster>), method);
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] Roster resync unavailable ({e.GetType().Name}: {e.Message}); "
                        + "the scaled wounded limit stays off.");
            return null;
        }
    }

    /// <summary>
    /// Recounts the member and prison rosters of every mobile party and settlement. Returns how many changed. May
    /// throw (reflection target, game collections); callers guard it.
    /// </summary>
    public static int ResyncAll()
    {
        if (Recount == null)
            return 0;
        int changed = 0;
        // Garrisons, militia, caravans and lord parties are all MobileParties; a settlement's own PartyBase holds
        // its prisoners (Hero.PartyBelongedToAsPrisoner is a PartyBase).
        foreach (MobileParty mobile in MobileParty.All)
            changed += ResyncParty(mobile?.Party);
        foreach (Settlement settlement in Settlement.All)
            changed += ResyncParty(settlement?.Party);
        return changed;
    }

    public static int ResyncParty(PartyBase? party)
    {
        if (party == null)
            return 0;
        return Resync(party.MemberRoster) + Resync(party.PrisonRoster);
    }

    private static int Resync(TroopRoster? roster)
    {
        // Rosters without heroes need no work: TotalHeroes is maintained on every add/remove (TroopRoster.cs:299-300).
        if (Recount == null || roster == null || (roster.TotalHeroes == 0 && roster.TotalWoundedHeroes == 0))
            return 0;
        // InitializeCachedData rewrites all four totals, so compare all four (public getters, TroopRoster.cs:51-57):
        // a drift in any of them must bump the version, not only the wounded-hero count.
        int regulars = roster.TotalRegulars;
        int woundedRegulars = roster.TotalWoundedRegulars;
        int heroes = roster.TotalHeroes;
        int woundedHeroes = roster.TotalWoundedHeroes;
        Recount(roster);
        if (roster.TotalRegulars == regulars && roster.TotalWoundedRegulars == woundedRegulars
            && roster.TotalHeroes == heroes && roster.TotalWoundedHeroes == woundedHeroes)
            return 0;
        // Same bookkeeping as OnHeroHealthStatusChanged (TroopRoster.cs:632-642), so version-keyed caches refresh.
        roster.UpdateVersion();
        return 1;
    }
}
