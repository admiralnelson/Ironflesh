using System.Globalization;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Siege;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace Ironflesh;

/// <summary>
/// Veteran battle counter (DESIGN §4.3, PLAN step 5): counts the honourable battles each hero fought in, feeds
/// AsymHp.BattleCountProvider (the "Veteran (battles)" HP term), prints the battle difficulty and the post-battle
/// verdict for the player's battles, and writes one tuning-log line per finished MapEvent.
/// The rule itself is the pure <see cref="BattleRule"/>; this class only gathers facts and applies the result.
/// Registered in IronfleshSubModule.OnGameStart. Every campaign handler is guarded: an exception would propagate into
/// the campaign loop.
/// </summary>
public sealed class IronfleshVeteranBehavior : CampaignBehaviorBase
{
    internal const string BehaviorId = "Ironflesh_VeteranBehavior";
    internal const string BattlesKey = "Ironflesh_Battles_v1";
    internal const string FractionKey = "Ironflesh_BattleFrac_v1";
    /// <summary>Sentinel in the battles dictionary: seeding is done. Cannot collide with a Hero.StringId.</summary>
    internal const string SeededKey = "__seeded";
    internal const int RecentCapacity = 32;

    /// <summary>The live behaviour of the current campaign; cleared by AsymHp.ResetState (game start and end).</summary>
    internal static IronfleshVeteranBehavior? Instance { get; private set; }

    // Saved. Dictionary<string,int> and Dictionary<string,float> are registered containers
    // (SS/SaveableBasicTypeDefiner.cs:160,165), so no SaveableTypeDefiner is needed.
    private Dictionary<string, int> _battles = new();
    private Dictionary<string, float> _fraction = new();   // stays empty while GreatOddsWeight == 1

    // Runtime only.
    // Per MapEvent, what each party brought when it joined: its side, its strength and the heroes already wounded.
    // Keyed by party, so a party that leaves and rejoins is overwritten, not counted twice. A party that leaves is
    // not subtracted: the game raises no event for it (MapEvent.RemoveInvolvedPartyInternal, MapEvent.cs:581-606).
    private readonly Dictionary<MapEvent, Dictionary<PartyBase, PartyJoin>> _joins = new();
    private readonly HashSet<MapEvent> _started = new();
    private readonly HashSet<MapEvent> _noInitial = new();              // already running when the game was loaded
    private readonly Dictionary<MapEvent, string> _lastDifficultyLine = new();
    private MapEvent? _mainHeroFoughtIn;
    private readonly RecentBuffer<string> _recentMessages = new(RecentCapacity);
    private readonly RecentBuffer<string> _recentLog = new(RecentCapacity);
    private readonly RecentBuffer<BattleRecord> _recentBattles = new(RecentCapacity);

    // Localisable text ({=!} = no translation id yet, as in AsymHpCharacterStatsModel).
    private const string DifficultyFmt = "{=!}Battle difficulty: {D} ({LABEL})";
    private const string DifficultyNotCountedFmt = "{=!}Battle difficulty: {D} ({LABEL}) (not counted: {REASON})";
    private const string CountedFmt = "{=!}Veteran battle counted: {BEFORE} → {AFTER}";
    private const string NotCountedFmt = "{=!}Battle not counted: {REASON} (difficulty {D}, {LABEL})";
    private static readonly Color DifficultyColor = Color.FromUint(0xFFE0C060);
    private static readonly Color CountedColor = Color.FromUint(0xFF80D080);
    private static readonly Color NotCountedColor = Color.FromUint(0xFFB0B0B0);

    public IronfleshVeteranBehavior() : base(BehaviorId)
    {
        Instance = this;
    }

    // ---- test surface (read by the IronfleshTests module; nothing here changes state) ----

    /// <summary>The last displayed player lines, oldest first.</summary>
    internal IReadOnlyList<string> RecentMessages => _recentMessages.Items;

    /// <summary>Player lines ever displayed; pass an earlier value to <see cref="MessagesSince"/>.</summary>
    internal long MessagesShown => _recentMessages.Total;

    internal IReadOnlyList<string> MessagesSince(long shownBefore) => _recentMessages.Since(shownBefore);

    /// <summary>The last tuning-log lines, oldest first.</summary>
    internal IReadOnlyList<string> RecentLog => _recentLog.Items;

    /// <summary>MapEvents evaluated so far; pass an earlier value to <see cref="BattlesSince"/>.</summary>
    internal long BattlesEvaluated => _recentBattles.Total;

    /// <summary>Facts, outcomes and credits of the MapEvents that ended since then (the last 32 at most).</summary>
    internal IReadOnlyList<BattleRecord> BattlesSince(long evaluatedBefore) => _recentBattles.Since(evaluatedBefore);

    /// <summary>Read-only view of the saved counter, sentinel included.</summary>
    internal IReadOnlyDictionary<string, int> Battles => _battles;

    /// <summary>Read-only view of the saved fractional credit (empty while GreatOddsWeight == 1).</summary>
    internal IReadOnlyDictionary<string, float> Fractions => _fraction;

    /// <summary>The captured initial strengths F0 of a running MapEvent per side; false when there is no capture.</summary>
    internal bool TryGetInitial(MapEvent mapEvent, out float defender, out float attacker)
    {
        defender = attacker = 0f;
        if (mapEvent == null || !TryGetInitial(mapEvent, out float[] s))
            return false;
        defender = s[(int)BattleSideEnum.Defender];
        attacker = s[(int)BattleSideEnum.Attacker];
        return true;
    }

    /// <summary>F0 per side, indexed by (int)BattleSideEnum: the sum of the recorded join strengths.</summary>
    private bool TryGetInitial(MapEvent me, out float[] sides)
    {
        sides = new float[2];
        if (_noInitial.Contains(me) || !_joins.TryGetValue(me, out Dictionary<PartyBase, PartyJoin> joins))
            return false;
        foreach (PartyJoin j in joins.Values)
            sides[(int)j.Side] += j.Strength;
        return true;
    }

    internal bool IsSeeded => _battles.ContainsKey(SeededKey);

    internal static void ClearInstance() => Instance = null;

    public override void RegisterEvents()
    {
        // On loads RegisterEvents runs right after LoadBehaviorData (CS/Campaign.cs:1321-1324); on new games from
        // OnNewGameCreatedInternal (:1505). OnGameStart's ResetState ran before both.
        Instance = this;
        AsymHp.BattleCountProvider = GetBattles;

        CampaignEvents.OnPartyAddedToMapEventEvent.AddNonSerializedListener(this, OnPartyAdded);
        CampaignEvents.MapEventStarted.AddNonSerializedListener(this, OnMapEventStarted);
        CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
        CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
        CampaignEvents.OnNewGameCreatedPartialFollowUpEndEvent.AddNonSerializedListener(this, OnNewGameCreated);
        CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnGameLoaded);
        CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationIsOver);
        CampaignEvents.HeroCreated.AddNonSerializedListener(this, OnHeroCreated);
        CampaignEvents.HeroComesOfAgeEvent.AddNonSerializedListener(this, OnHeroComesOfAge);
    }

    public override void SyncData(IDataStore dataStore)
    {
        // A missing key leaves the field unchanged (CampaignBehaviorDataStore.cs:32-36).
        dataStore.SyncData(BattlesKey, ref _battles);
        dataStore.SyncData(FractionKey, ref _fraction);
        _battles ??= new Dictionary<string, int>();
        _fraction ??= new Dictionary<string, float>();
    }

    // ---- provider and mission mark ----

    /// <summary>
    /// The battle-count provider. Runs inside MaxHitpoints, so a pure dictionary lookup (see AsymHp.Game.cs).
    /// </summary>
    private int GetBattles(Hero h)
    {
        string? id = h?.StringId;
        return id != null && _battles.TryGetValue(id, out int n) ? n : 0;
    }

    /// <summary>
    /// Called by AsymHpMissionLogic.OnAgentBuild when an agent is built for the main hero in a campaign mission
    /// (DESIGN §4.3.2 "Main hero"). <paramref name="mapEvent"/> is MapEvent.PlayerMapEvent.
    /// </summary>
    internal static void MarkMainHeroFought(MapEvent? mapEvent)
    {
        IronfleshVeteranBehavior? inst = Instance;
        if (inst != null && mapEvent != null)
            inst._mainHeroFoughtIn = mapEvent;
    }

    // ---- initial strengths and the difficulty line ----

    /// <summary>
    /// Raised at the end of MapEvent.AddInvolvedPartyInternal (MapEvent.cs:562), after party.MapEventSide is set
    /// (PartyBase.cs:258-264), for the initial parties before MapEventStarted and for every late joiner.
    /// </summary>
    private void OnPartyAdded(PartyBase party) => Guard(nameof(OnPartyAdded), () =>
    {
        MapEvent? me = party?.MapEvent;
        if (party == null || me == null)
            return;
        BattleSideEnum side = party.Side;
        if (side != BattleSideEnum.Defender && side != BattleSideEnum.Attacker)
            return;
        if (!_joins.TryGetValue(me, out Dictionary<PartyBase, PartyJoin> joins))
            _joins[me] = joins = new Dictionary<PartyBase, PartyJoin>();
        // Strength: the call vanilla makes for StrengthOfSide (MapEvent.cs:1602). Wounded heroes: the ones the
        // MapEventParty constructor, just before this event, put in the FlattenedTroopRoster as
        // RosterTroopState.Wounded (MapEventParty.cs:251-255); they never spawn
        // (DefaultTroopSupplierProbabilityModel.cs:113-122). Recorded here because MapEventParty.Update rebuilds that
        // roster from Hero.IsWounded every round (MapEventSide.cs:664-668), which would also mark a hero who fought an
        // earlier round and ended it hurt.
        var wounded = new HashSet<Hero>();
        TroopRoster? members = party.MemberRoster;
        if (members != null)
            for (int i = 0; i < members.Count; i++)
            {
                Hero? h = members.GetCharacterAtIndex(i)?.HeroObject;
                if (h != null && h.IsWounded)
                    wounded.Add(h);
            }
        joins[party] = new PartyJoin(side, party.GetCustomStrength(side, me.SimulationContext), wounded);
        if (_started.Contains(me) && me.IsPlayerMapEvent)
            PrintDifficulty(me);   // the player's late join, or a reinforcement of the player's battle
    });

    /// <summary>Raised at the end of MapEvent.Initialize (MapEvent.cs:703), after the initial parties joined.</summary>
    private void OnMapEventStarted(MapEvent mapEvent, PartyBase attackerParty, PartyBase defenderParty)
        => Guard(nameof(OnMapEventStarted), () =>
        {
            if (mapEvent == null)
                return;
            _started.Add(mapEvent);
            if (mapEvent.IsPlayerMapEvent)
                PrintDifficulty(mapEvent);
        });

    private void PrintDifficulty(MapEvent me)
    {
        BattleSideEnum side = me.PlayerSide;
        if (side != BattleSideEnum.Defender && side != BattleSideEnum.Attacker)
            return;
        BattleOutcome pre = BattleRule.Evaluate(Facts(me, side), initialOnly: true);
        TextObject text = new TextObject(pre.Counted ? DifficultyFmt : DifficultyNotCountedFmt)
            .SetTextVariable("D", FormatD(pre.D))
            .SetTextVariable("LABEL", LabelText(pre.D));
        if (!pre.Counted)
            text.SetTextVariable("REASON", ReasonText(pre.Verdict));
        string line = text.ToString();
        if (_lastDifficultyLine.TryGetValue(me, out string last) && last == line)
            return;   // an army joins party by party; print each distinct line once
        _lastDifficultyLine[me] = line;
        Show(line, DifficultyColor);
    }

    // ---- facts, rule and credit ----

    private BattleFacts Facts(MapEvent me, BattleSideEnum side)
    {
        bool hasInitial = TryGetInitial(me, out float[] init);
        MapEventSide own = me.GetMapEventSide(side);
        bool siegeAssault = me.IsSiegeAssault;
        return new BattleFacts
        {
            IsRaid = me.IsRaid,
            IsAttacker = side == BattleSideEnum.Attacker,
            IsErrand = me.IsForcingVolunteers || me.IsForcingSupplies,
            HasWinner = me.HasWinner,
            IsSiegeAssault = siegeAssault,
            TotalCasualtyStrength = me.AttackerSide.CasualtyStrength + me.DefenderSide.CasualtyStrength,
            OwnCasualtyStrength = own.CasualtyStrength,
            HasInitial = hasInitial,
            OwnInitial = hasInitial ? init[(int)side] : 0f,
            EnemyInitial = hasInitial ? init[1 - (int)side] : 0f,
            FallbackRatio = own.StrengthRatio,
            SiegeDays = siegeAssault ? SiegeDays(me) : -1f,
        };
    }

    /// <summary>
    /// SiegeEvent.SiegeStartTime (saved, CS/Siege/SiegeEvent.cs:649) through the event settlement
    /// (Settlement.SiegeEvent, Settlement.cs:103). Still attached at MapEventEnded: the assault component ends the
    /// siege only in OnBeforeMapEventFinalize (MapEvent.cs:1476-1477). Null-checked anyway.
    /// </summary>
    private static float SiegeDays(MapEvent me)
    {
        SiegeEvent? siege = me.MapEventSettlement?.SiegeEvent;
        return siege != null ? siege.SiegeStartTime.ElapsedDaysUntilNow : -1f;
    }

    /// <summary>
    /// Raised once per MapEvent from FinalizeEventAux (MapEvent.cs:1476), after results are committed and before
    /// the sides are cleared, so the party lists are intact and battle-killed heroes are only death-marked.
    /// </summary>
    private void OnMapEventEnded(MapEvent mapEvent)
    {
        if (mapEvent == null)
            return;
        try
        {
            EvaluateEnded(mapEvent);
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] {nameof(OnMapEventEnded)}: {e}");
        }
        finally
        {
            _joins.Remove(mapEvent);
            _started.Remove(mapEvent);
            _noInitial.Remove(mapEvent);
            _lastDifficultyLine.Remove(mapEvent);
            if (_mainHeroFoughtIn == mapEvent)
                _mainHeroFoughtIn = null;
        }
    }

    private void EvaluateEnded(MapEvent me)
    {
        bool mainFought = _mainHeroFoughtIn == me;
        bool player = me.IsPlayerMapEvent;
        BattleSideEnum playerSide = player ? me.PlayerSide : BattleSideEnum.None;
        Hero? main = MainHeroOrNull();
        int before = main != null ? GetBattles(main) : 0;

        var log = new StringBuilder();
        log.Append("[Ironflesh] Veteran battle: type=").Append(me.EventType)
           .Append(" settlement=").Append(me.MapEventSettlement?.StringId ?? "-")
           .Append(" player=").Append(player ? playerSide.ToString() : "no")
           .Append(" winner=").Append(me.WinningSide)
           .Append(" initial=").Append(_joins.ContainsKey(me) && !_noInitial.Contains(me) ?"captured" : "fallback");
        AppendSiege(log, me);

        var record = new BattleRecord(me, me.EventType.ToString(), player, playerSide, mainFought);
        BattleOutcome? playerOutcome = null;   // stays null when PlayerSide is neither Defender nor Attacker
        bool mainCredited = false;
        var credited = new List<Hero>();
        foreach (BattleSideEnum side in new[] { BattleSideEnum.Defender, BattleSideEnum.Attacker })
        {
            BattleFacts f = Facts(me, side);
            BattleOutcome o = BattleRule.Evaluate(f);
            record.Facts[(int)side] = f;
            record.Outcomes[(int)side] = o;
            int heroes = 0;
            if (o.Counted)
                heroes = CreditSide(me, me.GetMapEventSide(side), new CreditContext(side, mainFought, o.Weight, credited, record),
                    ref mainCredited);
            if (side == playerSide)
                playerOutcome = o;
            AppendSide(log, side, f, o, me.GetMapEventSide(side).StrengthRatio, heroes);
        }
        if (player)
            log.Append(" mainFought=").Append(mainFought);
        AddLog(log.ToString());
        record.MainCredited = mainCredited;
        _recentBattles.Add(record);

        if (playerOutcome.HasValue)
            ReportPlayer(playerOutcome.Value, mainCredited, before, main != null ? GetBattles(main) : 0);

        // A higher battle count raises max HP and with it the scaled wounded limit (DESIGN §5.2 row 2). The rosters
        // the HitPoints setter notifies (Hero.cs:392-398), each recounted once however many credited heroes it holds.
        var parties = new HashSet<PartyBase>();
        foreach (Hero h in credited)
        {
            if (h.PartyBelongedTo?.Party is PartyBase p)
                parties.Add(p);
            if (h.PartyBelongedToAsPrisoner is PartyBase q)
                parties.Add(q);
        }
        AsymHpCampaignBehavior.ResyncParties(parties);
    }

    /// <summary>
    /// Credits the heroes who fought on a counted side (DESIGN §4.3.2 "Which heroes"): the union of
    /// MapEventParty.Troops (MapEventParty.cs:105) and WoundedInBattle (:67) over MapEventSide.Parties
    /// (MapEventSide.cs:96). Returns the number of heroes credited.
    /// </summary>
    private int CreditSide(MapEvent me, MapEventSide side, CreditContext c, ref bool mainCredited)
    {
        _joins.TryGetValue(me, out Dictionary<PartyBase, PartyJoin>? joins);
        var done = new HashSet<Hero>();
        int n = 0;
        foreach (MapEventParty mep in side.Parties.ToList())
        {
            // Knocked out in this battle (MapEventParty.OnTroopWounded, MapEventParty.cs:277-282): fought.
            TroopRoster? wounded = mep.WoundedInBattle;
            if (wounded != null)
                for (int i = 0; i < wounded.Count; i++)
                    n += Consider(wounded.GetCharacterAtIndex(i)?.HeroObject, false, c, done, ref mainCredited);
            FlattenedTroopRoster? troops = mep.Troops;
            if (troops == null)
                continue;
            PartyJoin? join = null;
            if (mep.Party != null)
                joins?.TryGetValue(mep.Party, out join);
            foreach (FlattenedTroopRosterElement e in troops)
            {
                Hero? h = e.Troop?.HeroObject;
                // Wounded before the battle. Without a join record (the party joined before the game was loaded) the
                // roster state is the best signal left (RosterTroopState.Wounded, FlattenedTroopRoster.cs:106-108).
                bool woundedBefore = h != null
                    && (join != null ? join.WoundedAtJoin.Contains(h) : e.State == RosterTroopState.Wounded);
                n += Consider(h, woundedBefore, c, done, ref mainCredited);
            }
        }
        return n;
    }

    /// <summary>What CreditSide passes down for one counted side.</summary>
    private readonly record struct CreditContext(BattleSideEnum Side, bool MainFought, float Weight,
        List<Hero> Credited, BattleRecord Record);

    private int Consider(Hero? h, bool woundedBefore, in CreditContext c, HashSet<Hero> done, ref bool mainCredited)
    {
        bool mainFought = c.MainFought;
        if (h == null || !done.Add(h) || !h.IsAlive)
            return 0;
        if (h.DeathMark == KillCharacterAction.KillCharacterActionDetail.DiedInBattle)
            return 0;   // dies right after the event (MapEventSide.cs:406-413); its entry goes on HeroKilledEvent
        bool isMain = h == MainHeroOrNull();
        if (isMain)
        {
            if (!mainFought)
                return 0;   // never fights in autoresolve (MapEventSide.cs:690-697) yet is in Troops
        }
        else if (woundedBefore)
        {
            // Wounded when its party joined: never fights (DefaultTroopSupplierProbabilityModel.cs:113-122). Not
            // Hero.IsWounded at the end: a hero who fought and left the mission at low HP keeps that HP
            // (PartyGroupAgentOrigin.cs:125-129) without being added to WoundedInBattle.
            return 0;
        }
        int before = GetBattles(h);
        AddCredit(h, c.Weight);
        c.Credited.Add(h);
        c.Record.Credited.Add(new HeroCredit(h.StringId, c.Side, before, GetBattles(h)));
        if (isMain)
            mainCredited = true;
        return 1;
    }

    /// <summary>Adds the weight; whole battles go to the counter, the remainder to the fraction dictionary.</summary>
    private void AddCredit(Hero h, float weight)
    {
        string id = h.StringId;
        float total = weight + (_fraction.TryGetValue(id, out float f) ? f : 0f);
        int whole = (int)total;
        _battles.TryGetValue(id, out int n);
        _battles[id] = n + whole;
        float rest = total - whole;
        if (rest > 1e-4f)
            _fraction[id] = rest;
        else
            _fraction.Remove(id);
    }

    private void ReportPlayer(BattleOutcome o, bool mainCredited, int before, int after)
    {
        if (o.Counted && mainCredited)
        {
            Show(new TextObject(CountedFmt)
                .SetTextVariable("BEFORE", before)
                .SetTextVariable("AFTER", after)
                .ToString(), CountedColor);
            return;
        }
        BattleVerdict v = o.Counted ? BattleVerdict.NotInBattle : o.Verdict;
        Show(new TextObject(NotCountedFmt)
            .SetTextVariable("REASON", ReasonText(v))
            .SetTextVariable("D", FormatD(o.D))
            .SetTextVariable("LABEL", LabelText(o.D))
            .ToString(), NotCountedColor);
    }

    // ---- tuning log ----

    private static void AppendSiege(StringBuilder log, MapEvent me)
    {
        Settlement? settlement = me.MapEventSettlement;
        SiegeEvent? siege = settlement?.SiegeEvent;
        if (siege == null)
            return;
        // Cumulative siege kill counters (BesiegerCamp.cs:43, Settlement.cs:316): logged only, not used (§4.3.2).
        log.Append(" siegeDays=").Append(F(siege.SiegeStartTime.ElapsedDaysUntilNow))
           .Append(" siegeKills=").Append(siege.BesiegerCamp?.NumberOfTroopsKilledOnSide ?? 0)
           .Append('/').Append(settlement!.NumberOfTroopsKilledOnSide);
    }

    private static void AppendSide(StringBuilder log, BattleSideEnum side, in BattleFacts f, in BattleOutcome o,
        float strengthRatio, int heroes)
    {
        log.Append(" | ").Append(side)
           .Append(" F0=").Append(F(f.OwnInitial))
           .Append(" E0=").Append(F(f.EnemyInitial))
           .Append(" D=").Append(F(o.D))
           .Append(" SR=").Append(F(strengthRatio))
           .Append(" cas=").Append(F(f.OwnCasualtyStrength))
           .Append(" -> ").Append(BattleRule.Reason(o.Verdict));
        if (o.HardSiege)
            log.Append(" (hard siege)");
        if (o.Counted)
            log.Append(" heroes=").Append(heroes).Append(" w=").Append(F(o.Weight));
    }

    private static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private void AddLog(string line)
    {
        Debug.Print(line);
        _recentLog.Add(line);
    }

    private void Show(string text, Color color)
    {
        _recentMessages.Add(text);
        // No-op without UI (InformationManager.cs:53-55).
        InformationManager.DisplayMessage(new InformationMessage(text, color));
    }

    private static string FormatD(float d) => d.ToString("0.0", CultureInfo.InvariantCulture);

    private static TextObject LabelText(float d) => new("{=!}" + AsymHp.DifficultyLabel(d));

    private static TextObject ReasonText(BattleVerdict v) => new("{=!}" + BattleRule.Reason(v));

    // ---- seeding and cleanup ----

    /// <summary>
    /// Required cleanup: StringIds of unregistered dead heroes can be reused after save and load
    /// (CS/CampaignObjectManager.cs:134-145). Fires before UnregisterDeadHero (DESIGN §4.3.5).
    /// </summary>
    private void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail,
        bool showNotification) => Guard(nameof(OnHeroKilled), () =>
    {
        string? id = victim?.StringId;
        if (id == null)
            return;
        _battles.Remove(id);
        _fraction.Remove(id);
    });

    /// <summary>
    /// After InitializeMainParty (Campaign.cs:1554-1559); then OnSessionStart (:1561). XML lords never raise
    /// HeroCreated, so every living hero is seeded here.
    /// </summary>
    private void OnNewGameCreated(CampaignGameStarter starter)
        => Guard(nameof(OnNewGameCreated), () => SeedAll(newGame: true));

    /// <summary>
    /// After LoadBehaviorData (Campaign.cs:1321-1324) and before OnSessionStart (:1541-1542): seeds a save without
    /// Ironflesh data, including the main hero's statistics seed, and marks battles already running.
    /// </summary>
    private void OnGameLoaded(CampaignGameStarter starter) => Guard(nameof(OnGameLoaded), () =>
    {
        MarkRunningEvents(atLoad: true);
        SeedAll(newGame: false);
    });

    /// <summary>
    /// Safety net: both paths above run before OnSessionStart, so normally nothing is left to do. If seeding happens
    /// here, the step-4 wounded-cache sweep (which runs earlier in this same event) is repeated.
    /// </summary>
    private void OnSessionLaunched(CampaignGameStarter starter) => Guard(nameof(OnSessionLaunched), () =>
    {
        MarkRunningEvents(atLoad: false);
        if (SeedAll(newGame: false))
            AsymHpCampaignBehavior.ResyncAllRosters(
                nameof(IronfleshVeteranBehavior) + "." + nameof(OnSessionLaunched));
    });

    /// <summary>Main hero = 0 at i == 0, before the full-HP refill at i == 9 (AsymHpCampaignBehavior).</summary>
    private void OnCharacterCreationIsOver(int index)
    {
        if (index != 0)
            return;
        Guard(nameof(OnCharacterCreationIsOver), () => SetAndResync(MainHeroOrNull(), 0));
    }

    /// <summary>Raised only from HeroCreator.InitializeHeroFromSettings (HeroCreator.cs:323), age and occupation set.</summary>
    private void OnHeroCreated(Hero hero, bool isBornNaturally)
        => Guard(nameof(OnHeroCreated), () => SetAndResync(hero, AgeSeedOf(hero)));

    private void OnHeroComesOfAge(Hero hero) => Guard(nameof(OnHeroComesOfAge), () => SetAndResync(hero, 0));

    /// <summary>
    /// Seeds every living hero by age once per campaign (sentinel SeededKey), and on an existing save the main hero
    /// from the game statistics. Returns true when it seeded.
    /// </summary>
    internal bool SeedAll(bool newGame)
    {
        if (_battles.ContainsKey(SeededKey))
            return false;
        int seeded = 0;
        foreach (Hero h in Hero.AllAliveHeroes.ToList())
            seeded += SeedIfMissing(h);
        foreach (Hero h in Hero.DeadOrDisabledHeroes.ToList())
            if (h.IsAlive)
                seeded += SeedIfMissing(h);
        Hero? main = MainHeroOrNull();
        string mainNote = "age seed (reset to 0 at character creation)";
        if (!newGame && main != null)
        {
            _battles[main.StringId] = MainHeroSeedFromStatistics(main, out mainNote);
        }
        _battles[SeededKey] = 1;
        AddLog($"[Ironflesh] Veteran seeding ({(newGame ? "new game" : "existing save")}): {seeded} heroes by age; "
               + $"main hero {(main != null ? GetBattles(main) : 0)} from {mainNote}.");
        return true;
    }

    private int SeedIfMissing(Hero? h)
    {
        if (h?.StringId == null || _battles.ContainsKey(h.StringId))
            return 0;
        _battles[h.StringId] = AgeSeedOf(h);
        return 1;
    }

    private static int AgeSeedOf(Hero? h)
        => h == null ? 0 : AsymHp.AgeSeed(h.Age, AsymHp.SeedOccupation(h.IsLord, h.IsWanderer));

    /// <summary>
    /// IStatisticsCampaignBehavior (CS/CampaignBehaviors/IStatisticsCampaignBehavior.cs:3, getters :27,:29,:53),
    /// implemented by SandBox's StatisticsCampaignBehavior. Read here, in OnGameLoaded, after every behaviour has
    /// loaded its data; never in our own SyncData.
    /// </summary>
    private static int MainHeroSeedFromStatistics(Hero main, out string note)
    {
        IStatisticsCampaignBehavior? st = Campaign.Current?.GetCampaignBehavior<IStatisticsCampaignBehavior>();
        int won = 0, lost = 0, raided = 0;
        if (st != null)
        {
            won = st.GetNumberOfBattlesWon();
            lost = st.GetNumberOfBattlesLost();
            raided = st.GetNumberOfVillagesRaided();
        }
        bool veteran = AsymHp.PlayerLooksVeteran(Clan.PlayerClan?.Tier ?? 0, main.Level);
        int seed = AsymHp.MainHeroSeed(st != null, won, lost, raided, veteran, main.Age);
        note = st == null
            ? "age seed (no statistics behaviour)"
            : won + lost == 0 && veteran
                ? "age seed (statistics empty, player not new)"
                : $"statistics (won {won} + lost {lost} - raided {raided})";
        return seed;
    }

    /// <summary>
    /// MapEvents already running at load have no trustworthy initial strength: they use the StrengthRatio fallback.
    /// At load every running event is marked, even one with a partial capture from load-time join calls; the
    /// session-launch safety net only marks events without any capture.
    /// </summary>
    private void MarkRunningEvents(bool atLoad)
    {
        MapEventManager? manager = Campaign.Current?.MapEventManager;
        if (manager == null)
            return;
        foreach (MapEvent me in manager.MapEvents.ToList())
        {
            if (me == null || (!atLoad && _joins.ContainsKey(me)))
                continue;
            // Join records stay (their wounded heroes are still right); only their strengths are not used for F0/E0.
            _noInitial.Add(me);
            _started.Add(me);
        }
    }

    private void SetAndResync(Hero? h, int n)
    {
        if (h?.StringId == null)
            return;
        _battles[h.StringId] = n;
        _fraction.Remove(h.StringId);
        AsymHpCampaignBehavior.ResyncHero(h);
    }

    /// <summary>Hero.MainHero dereferences CharacterObject.PlayerCharacter (Hero.cs:801), which can be null.</summary>
    private static Hero? MainHeroOrNull() => Game.Current == null ? null : CharacterObject.PlayerCharacter?.HeroObject;

    private static void Guard(string handler, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] {nameof(IronfleshVeteranBehavior)}.{handler}: {e}");
        }
    }
}

/// <summary>What one party brought to a MapEvent when it (last) joined. Runtime only, never saved.</summary>
internal sealed record PartyJoin(BattleSideEnum Side, float Strength, HashSet<Hero> WoundedAtJoin);

/// <summary>One hero's credit in one MapEvent: the counter before and after (test surface).</summary>
internal readonly record struct HeroCredit(string HeroId, BattleSideEnum Side, int Before, int After);

/// <summary>
/// What the Veteran behaviour decided for one finished MapEvent (test surface; runtime only, never saved): the
/// facts and outcome of each side, indexed by (int)BattleSideEnum, and every hero it credited. It holds the MapEvent
/// so a test can find the record of the battle it started.
/// </summary>
internal sealed class BattleRecord
{
    public BattleRecord(MapEvent mapEvent, string eventType, bool isPlayerEvent, BattleSideEnum playerSide,
        bool mainFought)
    {
        MapEvent = mapEvent;
        EventType = eventType;
        IsPlayerEvent = isPlayerEvent;
        PlayerSide = playerSide;
        MainFought = mainFought;
    }

    public MapEvent MapEvent { get; }
    public string EventType { get; }
    public bool IsPlayerEvent { get; }
    public BattleSideEnum PlayerSide { get; }
    /// <summary>An agent was built for the main hero in this MapEvent's mission.</summary>
    public bool MainFought { get; }
    public bool MainCredited { get; internal set; }
    public BattleFacts[] Facts { get; } = new BattleFacts[2];
    public BattleOutcome[] Outcomes { get; } = new BattleOutcome[2];
    public List<HeroCredit> Credited { get; } = new();
}
