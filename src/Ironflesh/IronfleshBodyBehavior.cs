using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;
using Debug = TaleWorlds.Library.Debug;

namespace Ironflesh;

/// <summary>
/// Body-shape snapshot (DESIGN §4.4, PLAN step 6): stores each hero's raw height, build and weight sliders once and
/// feeds AsymHp.BodyTermProvider from those stored values, never from the live Weight/Build (which drift daily,
/// DynamicBodyCampaignBehavior.DailyTick). The ironflesh.json offsets and points are applied at evaluation time
/// (AsymHp.BodyTerm with AsymHp.Body), so the snapshots stay raw. Also holds the saved "creation done" flag that
/// gates the body lock (BodyLockPatch, PLAN step 7). Every campaign handler is guarded.
/// </summary>
public sealed class IronfleshBodyBehavior : CampaignBehaviorBase
{
    internal const string BehaviorId = "Ironflesh_BodyBehavior";
    internal const string HeightKey = "Ironflesh_BodyHeight_v1";
    internal const string BuildKey = "Ironflesh_BodyBuild_v1";
    internal const string WeightKey = "Ironflesh_BodyWeight_v1";
    internal const string CreationDoneKey = "Ironflesh_BodyCreationDone_v1";

    /// <summary>The live behaviour of the current campaign; cleared by AsymHp.ResetState (game start and end).</summary>
    internal static IronfleshBodyBehavior? Instance { get; private set; }

    /// <summary>True once character creation is over in this campaign (saved); the body lock acts only then.</summary>
    internal static bool CreationDone => Instance?._creationDone == true;

    // Saved. Dictionary<string,float> is a registered container (SS/SaveableBasicTypeDefiner.cs:165).
    private Dictionary<string, float> _height = new();
    private Dictionary<string, float> _build = new();
    private Dictionary<string, float> _weight = new();
    private bool _creationDone;

    // Runtime only: heroes waiting for the next hourly flush (HeroCreated, or first seen by the provider).
    private readonly HashSet<string> _pendingIds = new();
    private readonly HashSet<string> _freshIds = new();   // created during play, not saved (see OnHeroCreated)
    private List<Hero> _pendingHeroes = new();
    private int _heightLogged;

    public IronfleshBodyBehavior() : base(BehaviorId)
    {
        Instance = this;
    }

    // ---- test surface (read by the IronfleshTests module) ----

    internal IReadOnlyDictionary<string, float> Heights => _height;
    internal IReadOnlyDictionary<string, float> Builds => _build;
    internal IReadOnlyDictionary<string, float> Weights => _weight;
    internal int PendingCount => _pendingHeroes.Count;
    internal bool IsPending(Hero h) => h?.StringId != null && _pendingIds.Contains(h.StringId);

    /// <summary>The stored raw sliders of a hero (weight 0.5 when missing); false when the hero has no snapshot.</summary>
    internal bool TryGet(Hero h, out float height01, out float build01, out float weight01)
    {
        height01 = build01 = weight01 = AsymHp.BodyNeutral;
        string? id = h?.StringId;
        if (id == null || !_height.TryGetValue(id, out height01) || !_build.TryGetValue(id, out build01))
            return false;
        if (!_weight.TryGetValue(id, out weight01))
            weight01 = AsymHp.BodyNeutral;
        return true;
    }

    internal static void ClearInstance() => Instance = null;

    public override void RegisterEvents()
    {
        Instance = this;
        AsymHp.BodyTermProvider = GetBodyTerm;

        CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationIsOver);
        CampaignEvents.HeroCreated.AddNonSerializedListener(this, OnHeroCreated);
        CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
        CampaignEvents.OnGameLoadedEvent.AddNonSerializedListener(this, OnGameLoaded);
        CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
        CampaignEvents.OnPlayerBodyPropertiesChangedEvent.AddNonSerializedListener(this, OnPlayerBodyChanged);
    }

    public override void SyncData(IDataStore dataStore)
    {
        // A missing key leaves the field unchanged (CampaignBehaviorDataStore.cs:32-36).
        dataStore.SyncData(HeightKey, ref _height);
        dataStore.SyncData(BuildKey, ref _build);
        dataStore.SyncData(WeightKey, ref _weight);
        dataStore.SyncData(CreationDoneKey, ref _creationDone);
        _height ??= new Dictionary<string, float>();
        _build ??= new Dictionary<string, float>();
        _weight ??= new Dictionary<string, float>();
    }

    // ---- provider ----

    /// <summary>
    /// The body-term provider. Runs inside MaxHitpoints (inside the HitPoints setter), so only dictionary lookups:
    /// a hero without a snapshot gets 0 and is queued for the next hourly flush (DESIGN §4.4.3).
    /// </summary>
    private float GetBodyTerm(Hero h)
    {
        if (h == null)
            return 0f;
        if (TryGet(h, out float height, out float build, out float weight))
            return AsymHp.BodyTerm(height, build, weight, AsymHp.Body, h.IsFemale);
        Enqueue(h);
        return 0f;
    }

    private void Enqueue(Hero h)
    {
        string? id = h?.StringId;
        // Also re-queue a partial snapshot (a build entry missing from a damaged save): TryGet needs both.
        if (id != null && (!_height.ContainsKey(id) || !_build.ContainsKey(id)) && _pendingIds.Add(id))
            _pendingHeroes.Add(h!);
    }

    // ---- handlers ----

    /// <summary>
    /// i == 9 is the last call of FinalizeCharacterCreationState (CharacterCreationState.cs:48-57): every stage the
    /// player could step back to is over, and DynamicBody's i == 1 baseline and advanced start (i == 8) ran. MbEvent
    /// listeners run newest first (CS/MbEvent.cs:24-43) and this behaviour registers after AsymHpCampaignBehavior
    /// (IronfleshSubModule), so this handler runs before that behaviour's i == 9 refill. The main hero is refilled
    /// here right after the snapshot anyway, so the result does not depend on that order.
    /// </summary>
    private void OnCharacterCreationIsOver(int index)
    {
        if (index != 9)
            return;
        Guard(nameof(OnCharacterCreationIsOver), () =>
        {
            int n = SnapshotAllMissing(mainHeroFromBaseline: false);
            _creationDone = true;
            _pendingHeroes.Clear();
            _pendingIds.Clear();
            Hero? main = Hero.MainHero;
            if (main != null && main.IsAlive)
                main.HitPoints = main.MaxHitPoints;
            AsymHpCampaignBehavior.ClampAllHeroes();
            AsymHpCampaignBehavior.ResyncAllRosters(nameof(IronfleshBodyBehavior) + "." + nameof(OnCharacterCreationIsOver));
            Debug.Print($"[Ironflesh] Body snapshot after character creation: {n} heroes. {DescribeMain()}");
        });
    }

    /// <summary>
    /// Raised inside HeroCreator (HeroCreator.cs:323) before DynamicBody re-rolls Weight and Build for heroes not
    /// born naturally (DynamicBodyCampaignBehavior.cs:99-106; that listener runs after ours), so only queue here.
    /// </summary>
    private void OnHeroCreated(Hero hero, bool isBornNaturally) => Guard(nameof(OnHeroCreated), () =>
    {
        if (_creationDone && hero?.StringId != null)
            _freshIds.Add(hero.StringId);   // start at full HP once snapshotted (see Snapshot)
        Enqueue(hero!);
    });

    private void OnHourlyTick() => Guard(nameof(OnHourlyTick), () =>
    {
        if (!_creationDone || _pendingHeroes.Count == 0)
            return;
        // Swap first: the clamp and resync below read MaxHitPoints, which can queue heroes again.
        List<Hero> batch = _pendingHeroes;
        _pendingHeroes = new List<Hero>();
        _pendingIds.Clear();
        int n = 0;
        foreach (Hero h in batch)
        {
            if (h == null || !h.IsAlive || !Snapshot(h, fromBaseline: false))
                continue;
            n++;
            AsymHpCampaignBehavior.ClampHero(h);
            AsymHpCampaignBehavior.ResyncHero(h);
        }
        if (n > 0)
            Debug.Print($"[Ironflesh] Body snapshot: {n} new heroes.");
    });

    /// <summary>
    /// After SyncData (CS/Campaign.cs:1321-1324) and before OnSessionStart, which clamps and resyncs everything
    /// (AsymHpCampaignBehavior.OnSessionLaunched). Backfills heroes without a snapshot (an existing save without
    /// Ironflesh data, or heroes created while it was off); the main hero's build and weight come from DynamicBody's
    /// unmodified baseline when it has one.
    /// </summary>
    private void OnGameLoaded(CampaignGameStarter starter) => Guard(nameof(OnGameLoaded), () =>
    {
        _creationDone = true;
        int n = SnapshotAllMissing(mainHeroFromBaseline: true);
        if (n > 0)
            Debug.Print($"[Ironflesh] Body snapshot backfill on load: {n} heroes. {DescribeMain()}");
    });

    /// <summary>Same reason as the Veteran cleanup: StringIds of dead heroes can be reused (DESIGN §4.3.5, §4.4.3).</summary>
    private void OnHeroKilled(Hero victim, Hero killer, KillCharacterAction.KillCharacterActionDetail detail,
        bool showNotification) => Guard(nameof(OnHeroKilled), () =>
    {
        string? id = victim?.StringId;
        if (id == null)
            return;
        _height.Remove(id);
        _build.Remove(id);
        _weight.Remove(id);
        _freshIds.Remove(id);
        if (_pendingIds.Remove(id))
            _pendingHeroes.RemoveAll(h => h == victim);
    });

    /// <summary>Log only: the main hero's live height after an editor save, next to the stored snapshot.</summary>
    private void OnPlayerBodyChanged() => Guard(nameof(OnPlayerBodyChanged), () =>
    {
        Hero? main = Hero.MainHero;
        if (main == null || !_creationDone)
            return;
        BodyReader.ReadHeight01(main, out float native, out float managed, out string source);
        Debug.Print(string.Format(CultureInfo.InvariantCulture,
            "[Ironflesh] Player body changed: live height native {0:0.000} managed {1:0.000} ({2}), weight {3:0.000}, "
            + "build {4:0.000}; HP uses the snapshot. {5}",
            native, managed, source, main.Weight, main.Build, DescribeMain()));
    });

    // ---- snapshot ----

    private int SnapshotAllMissing(bool mainHeroFromBaseline)
    {
        int n = 0;
        foreach (Hero h in Hero.AllAliveHeroes.ToList())
            if (Snapshot(h, mainHeroFromBaseline && h == Hero.MainHero))
                n++;
        foreach (Hero h in Hero.DeadOrDisabledHeroes.ToList())
            if (h != null && h.IsAlive && Snapshot(h, mainHeroFromBaseline && h == Hero.MainHero))
                n++;
        return n;
    }

    /// <summary>
    /// Fills every dictionary that has no entry for the hero; true when anything was written. A hero at full HP
    /// before the write is refilled to the new max afterwards: vanilla fills HP while the body term is still 0
    /// (Hero.SetCharacterObject, Hero.cs:2021), and the clamps only lower HP, so a positive term would otherwise
    /// leave him below max until he heals. Reading MaxHitPoints before the write queues the hero through the
    /// provider; the next flush finds the snapshot and skips him.
    /// </summary>
    private bool Snapshot(Hero h, bool fromBaseline)
    {
        string? id = h?.StringId;
        if (h == null || id == null)
            return false;
        // A hero created during play starts at the troop-path max (Hero.cs:2021, before HeroObject is set), which is
        // below his hero max; he counts as full so he starts at full HP once the snapshot exists.
        bool fresh = _freshIds.Remove(id);
        bool wasFull = fresh || (h.IsAlive && h.HitPoints >= h.MaxHitPoints);
        bool wrote = WriteSnapshot(h, id, fromBaseline);
        if (wrote)
        {
            // Reading MaxHitPoints above went through the provider, which re-queued the hero; he is done now.
            if (_pendingIds.Remove(id))
                _pendingHeroes.RemoveAll(x => x == h);
            if (wasFull && h.IsAlive)
            {
                int max = h.MaxHitPoints;
                if (h.HitPoints < max)
                    h.HitPoints = max;
            }
        }
        return wrote;
    }

    private bool WriteSnapshot(Hero h, string id, bool fromBaseline)
    {
        bool wrote = false;
        if (!_height.ContainsKey(id))
        {
            float height = BodyReader.ReadHeight01(h, out float native, out float managed, out string source);
            _height[id] = height;
            wrote = true;
            if (_heightLogged < AsymHp.HeightLogSample)
            {
                _heightLogged++;
                Debug.Print(string.Format(CultureInfo.InvariantCulture,
                    "[Ironflesh] Height {0} ({1}): native {2:0.000} managed {3:0.000} -> {4:0.000} [{5}]",
                    id, h.IsFemale ? "f" : "m", native, managed, height, source));
            }
        }
        if (!_build.ContainsKey(id))
        {
            float build = h.Build;
            if (fromBaseline && TryReadBaseline("_unmodifiedBuild", out float b))
                build = b;
            _build[id] = AsymHp.SanitiseSlider(build);
            wrote = true;
        }
        if (!_weight.ContainsKey(id))
        {
            float weight = h.Weight;
            if (fromBaseline && TryReadBaseline("_unmodifiedWeight", out float w))
                weight = w;
            _weight[id] = AsymHp.SanitiseSlider(weight);
            wrote = true;
        }
        return wrote;
    }

    /// <summary>
    /// DynamicBody's private main-hero baseline (DynamicBodyCampaignBehavior.cs:27-29, saved :131-132; -1 = unset),
    /// reset at every editor save, creation and heir change (:80-113). Reflection; false when absent or unset.
    /// </summary>
    private static bool TryReadBaseline(string field, out float value)
    {
        value = 0f;
        try
        {
            var dyn = Campaign.Current?.GetCampaignBehavior<DynamicBodyCampaignBehavior>();
            FieldInfo? f = typeof(DynamicBodyCampaignBehavior).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            if (dyn == null || f == null || f.GetValue(dyn) is not float v || v < 0f || float.IsNaN(v))
                return false;
            value = v;
            return true;
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] DynamicBody baseline {field} unreadable: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    private string DescribeMain()
    {
        Hero? main = Hero.MainHero;
        if (main == null || !TryGet(main, out float h, out float b, out float w))
            return "Main hero: no snapshot.";
        return string.Format(CultureInfo.InvariantCulture,
            "Main hero: height {0:0.000} build {1:0.000} weight {2:0.000} -> body {3:+0.00;-0.00;0}, HP {4}/{5}.",
            h, b, w, AsymHp.BodyTerm(h, b, w, AsymHp.Body, main.IsFemale), main.HitPoints, main.MaxHitPoints);
    }

    private static void Guard(string handler, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] {nameof(IronfleshBodyBehavior)}.{handler}: {e}");
        }
    }
}

/// <summary>
/// Reads a hero's height slider (DESIGN §4.4.1): native FaceGenerationParams.HeightMultiplier through
/// MBBodyProperties.GetParamsFromKey (MB/MBBodyProperties.cs:22-25, set up as BodyGenerator.InitBodyGenerator does,
/// MB/BodyGenerator.cs:30-39), with the managed key decode as the fallback; KeyPart8 == 0 reads 0.5.
/// </summary>
internal static class BodyReader
{
    /// <summary>Set after the first native failure; the rest of the session uses the managed decode.</summary>
    internal static bool NativeFailed;

    public static float ReadHeight01(Hero h, out float native, out float managed, out string source)
    {
        ulong kp8 = h.StaticBodyProperties.KeyPart8;
        managed = AsymHp.ManagedHeight01(kp8);
        native = float.NaN;
        if (kp8 == 0UL)
        {
            source = "zero key";
            return AsymHp.BodyNeutral;
        }
        if (!NativeFailed)
        {
            try
            {
                native = NativeHeight(h);
            }
            catch (Exception e)
            {
                NativeFailed = true;
                Debug.Print($"[Ironflesh] Native height decode failed, using the managed decode: {e.GetType().Name}: {e.Message}");
            }
        }
        if (!float.IsNaN(native) && !float.IsInfinity(native))
        {
            source = "native";
            return AsymHp.SanitiseSlider(native);
        }
        source = "managed";
        return managed;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float NativeHeight(Hero h)
    {
        FaceGenerationParams p = FaceGenerationParams.Create();
        p.CurrentRace = h.CharacterObject.Race;
        p.CurrentGender = h.IsFemale ? 1 : 0;
        p.CurrentAge = h.Age;
        MBBodyProperties.GetParamsFromKey(ref p, h.BodyProperties, false, false);
        return p.HeightMultiplier;
    }
}
