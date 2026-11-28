using System.Diagnostics;
using Ironflesh;
using IronfleshTests.Driver;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace IronfleshTests.Tests;

/// <summary>
/// A hero created after character creation gets a body snapshot on the next hourly tick (DESIGN §4.4.3, PLAN step 6).
/// The hero is made as CompanionsCampaignBehavior.CreateCompanionAndAddToSettlement does
/// (CampaignBehaviors/CompanionsCampaignBehavior.cs:336-348): HeroCreator.CreateSpecialHero (HeroCreator.cs:186-203,
/// which raises HeroCreated at :323) from the first wanderer template by StringId (IsTemplate, Occupation.Wanderer,
/// not a mariner; :307-313), ChangeState(Active), EnterSettlementAction.ApplyForCharacterOnly into the first town.
/// Right after creation the hero must have no snapshot and be pending. Campaign time then runs in
/// UnstoppableFastForward (Campaign.cs:362-374) until the snapshot appears, at most <see cref="MaxGameHours"/> game
/// hours. Asserts: snapshot present and no longer pending; stored height equals the live height (the static key does
/// not drift); stored build and weight equal the values after creation (DynamicBody re-rolls them inside HeroCreator,
/// DynamicBodyCampaignBehavior.cs:99-106, before our hourly flush; a day boundary may drift them, then Info only);
/// the provider term equals the test's own term; HP within max. The cleanup always stops time, undoes the main
/// party's IgnoreForHours and removes the hero (KillCharacterAction.ApplyByRemove, Actions/KillCharacterAction.cs:168),
/// which also exercises the HeroKilledEvent cleanup.
/// </summary>
internal sealed class BodyNewHeroTest : ITest, ITestCleanup
{
    public const double MaxGameHours = 3;
    public const float MainPartyIgnoreHours = 24f;
    public const double WaitTimeoutSeconds = 60;

    public string Name => "body_new_hero";
    public TestSetup Setup => TestSetup.NewCampaign;
    public double TimeoutSeconds => 120;

    private sealed class State
    {
        public Hero? Hero;
        public double HoursAtCreate;
        public int DayAtCreate;
        public float BuildAtCreate, WeightAtCreate;
        public float SpeedBefore;
        public bool TimeStarted, MainPartyIgnored;
        public int TimeReapplied;
    }

    private State _s = new();

    public IEnumerable<Step> CreateSteps(RunContext ctx)
    {
        var s = _s = new State();
        yield return Step.Once("create_and_start", () => CreateAndStart(ctx, s));
        yield return WaitSnapshot(ctx, s);
        yield return Step.Once("stop_time", () => CampaignBattleDriver.StopTime(ctx));
        yield return Step.Once("assert", () => Assert(ctx, s));
    }

    public IEnumerable<Step> CreateCleanupSteps(RunContext ctx)
    {
        yield return Step.Once("cleanup", () =>
        {
            State s = _s;
            if (Campaign.Current == null)
                return;
            if (s.TimeStarted)
                Campaign.Current.SpeedUpMultiplier = s.SpeedBefore;
            CampaignBattleDriver.StopTime(ctx);
            if (s.MainPartyIgnored && MobileParty.MainParty != null)
                MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.Now);   // MobileParty.cs:2643
            Hero? h = s.Hero;
            if (h != null && h.IsAlive)
            {
                string id = h.StringId;
                KillCharacterAction.ApplyByRemove(h);
                IronfleshBodyBehavior? b = IronfleshBodyBehavior.Instance;
                ctx.Info("cleanup_hero_removed", !h.IsAlive, ("hero", id),
                    ("body_entries_left", b != null && (b.Heights.ContainsKey(id) || b.Builds.ContainsKey(id)
                                                        || b.Weights.ContainsKey(id))));
            }
        });
    }

    private static void CreateAndStart(RunContext ctx, State s)
    {
        if (!(GameStateManager.Current?.ActiveState is MapState))
            throw new InvalidOperationException("MapState is not active");
        if (PlayerEncounter.Current != null || MobileParty.MainParty.MapEvent != null)
            throw new InvalidOperationException("the player is in an encounter or map event");
        CampaignBattleDriver.StopTime(ctx);
        IronfleshBodyBehavior b = BodyAccess.Require();
        ctx.True("creation_done", IronfleshBodyBehavior.CreationDone);

        CharacterObject template = MBObjectManager.Instance.GetObjectTypeList<CharacterObject>()
                                       .Where(c => c != null && c.IsTemplate && c.Occupation == Occupation.Wanderer && !c.IsMariner)
                                       .OrderBy(c => c.StringId, StringComparer.Ordinal).FirstOrDefault()
                                   ?? throw new InvalidOperationException("no wanderer template found");
        Settlement town = Town.AllTowns.Where(t => t?.Settlement != null)
                              .OrderBy(t => t.Settlement.StringId, StringComparer.Ordinal).First().Settlement;
        int age = Campaign.Current.Models.AgeModel.HeroComesOfAge + 5;
        Hero h = HeroCreator.CreateSpecialHero(template, town, null, null, age);
        s.Hero = h;
        h.ChangeState(Hero.CharacterStates.Active);
        EnterSettlementAction.ApplyForCharacterOnly(h, town);

        s.HoursAtCreate = CampaignTime.Now.ToHours;
        s.DayAtCreate = (int)CampaignTime.Now.ToDays;
        s.BuildAtCreate = h.Build;
        s.WeightAtCreate = h.Weight;
        ctx.Info("hero_created", h.StringId, ("template", template.StringId), ("town", town.StringId),
            ("female", h.IsFemale), ("build", h.Build), ("weight", h.Weight), ("campaign_time", CampaignTime.Now.ToString()));
        ctx.True("no_snapshot_at_creation", !b.Heights.ContainsKey(h.StringId), ("hero", h.StringId));
        // HeroCreated queues the hero (IronfleshBodyBehavior.OnHeroCreated).
        ctx.True("pending_at_creation", b.IsPending(h), ("pending_count", b.PendingCount));

        MobileParty.MainParty.IgnoreForHours(MainPartyIgnoreHours);   // MobileParty.cs:2638-2641
        s.MainPartyIgnored = true;
        s.SpeedBefore = Campaign.Current.SpeedUpMultiplier;
        s.TimeStarted = true;
        Campaign.Current.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
    }

    private static Step WaitSnapshot(RunContext ctx, State s)
    {
        Stopwatch? clock = null;
        return new Step("wait_snapshot", () =>
        {
            clock ??= Stopwatch.StartNew();
            IronfleshBodyBehavior b = BodyAccess.Require();
            Hero h = s.Hero!;
            double hours = CampaignTime.Now.ToHours - s.HoursAtCreate;
            if (b.Heights.ContainsKey(h.StringId))
            {
                ctx.Info("snapshot_after", Math.Round(hours, 3), ("real_s", Math.Round(clock.Elapsed.TotalSeconds, 2)),
                    ("time_reapplied", s.TimeReapplied));
                return StepResult.Done;
            }
            if (PlayerEncounter.Current != null)
                return StepResult.Fail("a player encounter started while time was running");
            if (hours > MaxGameHours)
                return StepResult.Fail($"no snapshot after {hours:0.00} game hours (pending={b.IsPending(h)})");
            if (Campaign.Current.TimeControlMode != CampaignTimeControlMode.UnstoppableFastForward
                && !Campaign.Current.TimeControlModeLock)
            {
                Campaign.Current.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
                s.TimeReapplied++;
            }
            if (clock.Elapsed.TotalSeconds > WaitTimeoutSeconds - 5)
                return StepResult.Fail($"no snapshot after {Math.Round(clock.Elapsed.TotalSeconds)} real s, "
                                       + $"{hours:0.00} game hours, time={Campaign.Current.TimeControlMode}");
            return StepResult.Continue;
        }, WaitTimeoutSeconds);
    }

    private static void Assert(RunContext ctx, State s)
    {
        IronfleshBodyBehavior b = BodyAccess.Require();
        Hero h = s.Hero!;
        if (!ctx.True("snapshot_present", b.TryGet(h, out float height, out float build, out float weight)
                                          && b.Weights.ContainsKey(h.StringId), ("hero", h.StringId)))
            return;
        ctx.True("not_pending", !b.IsPending(h));
        float live = BodyReader.ReadHeight01(h, out float native, out float managed, out string source);
        ctx.Result("height_matches_live", live, height, Math.Abs(live - height) < 1e-4f, ("native", native),
            ("managed", managed), ("source", source));

        bool sameDay = (int)CampaignTime.Now.ToDays == s.DayAtCreate;
        bool buildOk = Math.Abs(build - AsymHp.SanitiseSlider(s.BuildAtCreate)) < 1e-4f;
        bool weightOk = Math.Abs(weight - AsymHp.SanitiseSlider(s.WeightAtCreate)) < 1e-4f;
        if (sameDay)
        {
            ctx.Result("build_matches_creation", s.BuildAtCreate, build, buildOk);
            ctx.Result("weight_matches_creation", s.WeightAtCreate, weight, weightOk);
        }
        else
        {
            ctx.Info("build_weight_after_day_boundary", buildOk && weightOk, ("build_created", s.BuildAtCreate),
                ("build_stored", build), ("weight_created", s.WeightAtCreate), ("weight_stored", weight),
                ("note", "a daily tick ran before the hourly flush; DynamicBody may have drifted the live values"));
        }

        float adapter = AsymHp.BodyTerm(h);
        float? own = BodyAccess.IndependentTerm(height, build, weight, AsymHp.Body);
        ctx.Result("provider_term", own ?? adapter, adapter, own == null || Math.Abs(own.Value - adapter) <= 1e-4f,
            ("term", BodyAccess.Term(h)));
        ctx.True("hp_within_max", h.HitPoints <= h.MaxHitPoints, ("hp", h.HitPoints), ("max", h.MaxHitPoints));
        // A hero created during play starts at full HP once snapshotted (IronfleshBodyBehavior.OnHeroCreated/Snapshot;
        // run 20261128-112629 showed 46/63 before this fix).
        ctx.Equal("starts_full", h.MaxHitPoints, h.HitPoints);
    }
}
