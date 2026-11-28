using System.Reflection;
using Ironflesh;
using IronfleshTests.Runner;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace IronfleshTests.Tests;

/// <summary>
/// Body lock (DESIGN §4.4.4 #4, PLAN step 7). Calls the patched sink
/// CharacterObject.UpdatePlayerCharacterBodyProperties directly, as BodyGenerator.SaveCurrentCharacter does
/// (MB/BodyGenerator.cs:49-54), five times:
/// A. same static key, other weight, build, race and gender: all four are kept, max HP unchanged;
/// B. height bits of the key changed: height after the call equals the old height;
/// C. one face deform key changed through the native encoder: the face edit survives and height stays
///    (this is the unverified round trip; a failure here means the fallback kept the old key);
/// D. height, weight, build and a face key changed in one call (same race and gender): height (native and managed
///    decode), weight, build, race, gender and max HP unchanged; the face edit kept when the merge path ran,
///    otherwise the whole static key unchanged; the path is reported (Info "d/path");
/// E. the D request with another race and gender: rejected, the whole old static key, race, gender, weight, build
///    and max HP kept.
/// Before the cases, Harmony.GetPatchInfo on the target must list a prefix owned by BodyLock.HarmonyId; without it
/// the test stops there (an unpatched sink would set a race index that may not exist). DynamicBody's main-hero
/// baseline, which every sink call resets, is restored by reflection with the body.
/// The hero's body is restored at the end. Changes the main hero only, so it runs after the read-only checks.
/// </summary>
internal sealed class BodyLockTest : SingleStepTest
{
    public override string Name => "body_lock";
    public override TestSetup Setup => TestSetup.NewCampaign;

    protected override void Run(RunContext ctx)
    {
        bool patched = ctx.True("harmony_patched", BodyLock.Patched);
        string[]? owners = BodyAccess.BodyLockPrefixOwners();
        bool attached = ctx.True("harmony_patch_info", owners != null && owners.Contains(BodyLock.HarmonyId),
            ("prefix_owners", owners), ("expected_owner", BodyLock.HarmonyId));
        bool creationDone = ctx.True("creation_done", IronfleshBodyBehavior.CreationDone);
        // Without the prefix the cases below would hand the real sink a race index that may not exist, and the
        // OnPlayerBodyPropertiesChanged listeners (including a native key decode) would run with it.
        if (!patched || !attached || !creationDone)
            return;
        Hero h = Hero.MainHero;
        // Every sink call fires OnPlayerBodyPropertiesChanged, which resets DynamicBody's main-hero baseline
        // (DynamicBodyCampaignBehavior.cs:80-113); saved here and restored in finally.
        float? baseBuild = ReadBaseline("_unmodifiedBuild"), baseWeight = ReadBaseline("_unmodifiedWeight");
        CharacterObject c = h.CharacterObject;
        StaticBodyProperties key0 = h.StaticBodyProperties;
        float w0 = h.Weight, b0 = h.Build;
        int race0 = c.Race;
        bool female0 = h.IsFemale;
        int max0 = h.MaxHitPoints;
        float height0 = NativeHeight(h, key0);
        try
        {
            // A: dynamic values, race and gender.
            int applied = BodyLock.Applied;
            float w1 = w0 > 0.5f ? w0 - 0.3f : w0 + 0.3f, b1 = b0 > 0.5f ? b0 - 0.3f : b0 + 0.3f;
            c.UpdatePlayerCharacterBodyProperties(new BodyProperties(new DynamicBodyProperties(h.Age, w1, b1), key0),
                race0 + 1, !female0);
            ctx.True("a/prefix_ran", BodyLock.Applied > applied, ("outcome", BodyLock.LastOutcome));
            ctx.Result("a/weight_kept", w0, h.Weight, h.Weight == w0);
            ctx.Result("a/build_kept", b0, h.Build, h.Build == b0);
            ctx.Equal("a/race_kept", race0, c.Race);
            ctx.True("a/gender_kept", h.IsFemale == female0);
            ctx.Equal("a/max_hp_unchanged", max0, h.MaxHitPoints);

            // B: height bits (KeyPart8 bits 19..24, the managed decode).
            ulong kp8 = key0.KeyPart8;
            ulong bits = (kp8 >> 19) & 63UL;
            ulong other = bits >= 32 ? bits - 24 : bits + 24;
            ulong kp8b = (kp8 & ~(63UL << 19)) | (other << 19);
            var keyB = new StaticBodyProperties(key0.KeyPart1, key0.KeyPart2, key0.KeyPart3, key0.KeyPart4,
                key0.KeyPart5, key0.KeyPart6, key0.KeyPart7, kp8b);
            c.UpdatePlayerCharacterBodyProperties(new BodyProperties(new DynamicBodyProperties(h.Age, w0, b0), keyB),
                race0, female0);
            float heightB = NativeHeight(h, h.StaticBodyProperties);
            ctx.Result("b/height_kept", height0, heightB, Math.Abs(heightB - height0) <= AsymHp.BodyLockTolerance,
                ("outcome", BodyLock.LastOutcome), ("managed_requested", other / 63f),
                ("managed_after", AsymHp.ManagedHeight01(h.StaticBodyProperties.KeyPart8)));
            ctx.Equal("b/max_hp_unchanged", max0, h.MaxHitPoints);
            h.StaticBodyProperties = key0;

            // C: one face key through the native encoder.
            int gender = female0 ? 1 : 0, age = (int)h.Age;
            FaceGenerationParams p = Decode(h, key0);
            int n = Math.Min(p.KeyWeights.Length, MBBodyProperties.GetFaceGenInstancesLength(race0, gender, age));
            int face = -1;
            for (int i = 0; i < n && face < 0; i++)
            {
                DeformKeyData d = MBBodyProperties.GetDeformKeyData(i, race0, gender, age);
                if (d.GroupId > 0 && d.GroupId < 7 && d.Id != "height" && d.Id != "weight" && d.Id != "build")
                    face = i;
            }
            if (!ctx.True("c/face_key_found", face >= 0, ("keys", n)))
                return;
            float before = p.KeyWeights[face];
            float target = before < 0.5f ? before + 0.4f : before - 0.4f;
            p.KeyWeights[face] = target;
            var bp = new BodyProperties(new DynamicBodyProperties(h.Age, w0, b0), key0);
            MBBodyProperties.ProduceNumericKeyWithParams(p, false, false, ref bp);
            c.UpdatePlayerCharacterBodyProperties(bp, race0, female0);
            FaceGenerationParams after = Decode(h, h.StaticBodyProperties);
            ctx.Result("c/face_edit_kept", target, after.KeyWeights[face],
                Math.Abs(after.KeyWeights[face] - target) <= 0.05f, ("key", face), ("before", before),
                ("outcome", BodyLock.LastOutcome));
            ctx.Result("c/height_kept", height0, after.HeightMultiplier,
                Math.Abs(after.HeightMultiplier - height0) <= AsymHp.BodyLockTolerance);
            ctx.Equal("c/max_hp_unchanged", max0, h.MaxHitPoints);
            h.StaticBodyProperties = key0;

            // D: a whole editor save in one call: height, weight, build and a face key changed together (race and
            // gender unchanged; E covers those). Merge path: body kept, face taken. Fallback path: the whole old
            // static key kept (face edit dropped). Either way the body, race, gender and max HP are unchanged.
            FaceGenerationParams pd = Decode(h, key0);
            float faceBefore = pd.KeyWeights[face];
            float faceTarget = faceBefore < 0.5f ? faceBefore + 0.4f : faceBefore - 0.4f;
            pd.KeyWeights[face] = faceTarget;
            pd.HeightMultiplier = height0 < 0.5f ? height0 + 0.4f : height0 - 0.4f;
            float wd = w0 > 0.5f ? w0 - 0.3f : w0 + 0.3f, bd = b0 > 0.5f ? b0 - 0.3f : b0 + 0.3f;
            var bpd = new BodyProperties(new DynamicBodyProperties(h.Age, wd, bd), key0);
            MBBodyProperties.ProduceNumericKeyWithParams(pd, false, false, ref bpd);
            FaceGenerationParams sent = Decode(h, bpd.StaticProperties);
            ctx.Info("d/request", BodyLock.LastOutcome, ("height_sent", sent.HeightMultiplier),
                ("face_sent", sent.KeyWeights[face]), ("weight_sent", wd), ("build_sent", bd));
            applied = BodyLock.Applied;
            c.UpdatePlayerCharacterBodyProperties(new BodyProperties(new DynamicBodyProperties(h.Age, wd, bd),
                bpd.StaticProperties), race0, female0);
            string outcome = BodyLock.LastOutcome ?? "";
            bool merged = outcome.StartsWith("merged", StringComparison.Ordinal);
            ctx.True("d/prefix_ran", BodyLock.Applied > applied, ("outcome", outcome));
            FaceGenerationParams afterD = Decode(h, h.StaticBodyProperties);
            ctx.Result("d/height_kept_native", height0, afterD.HeightMultiplier,
                Math.Abs(afterD.HeightMultiplier - height0) <= AsymHp.BodyLockTolerance);
            float managed0 = AsymHp.ManagedHeight01(key0.KeyPart8), managedD = AsymHp.ManagedHeight01(h.StaticBodyProperties.KeyPart8);
            ctx.Result("d/height_kept_managed", managed0, managedD, Math.Abs(managedD - managed0) <= AsymHp.BodyLockTolerance);
            ctx.Result("d/weight_kept", w0, h.Weight, h.Weight == w0);
            ctx.Result("d/build_kept", b0, h.Build, h.Build == b0);
            ctx.Equal("d/race_kept", race0, c.Race);
            ctx.True("d/gender_kept", h.IsFemale == female0);
            ctx.Equal("d/max_hp_unchanged", max0, h.MaxHitPoints);
            ctx.Info("d/path", merged ? "merge" : "fallback", ("outcome", outcome));
            if (merged)
                ctx.Result("d/face_edit_kept", faceTarget, afterD.KeyWeights[face],
                    Math.Abs(afterD.KeyWeights[face] - faceTarget) <= 0.05f, ("key", face), ("before", faceBefore));
            else
                ctx.True("d/static_key_unchanged", h.StaticBodyProperties == key0, ("outcome", outcome));
            h.StaticBodyProperties = key0;

            // E: the same body and face edit with another race and gender (a Ctrl+V paste can carry the gender):
            // the whole old static key is kept, since the new key's indices belong to another race or gender.
            applied = BodyLock.Applied;
            c.UpdatePlayerCharacterBodyProperties(new BodyProperties(new DynamicBodyProperties(h.Age, wd, bd),
                bpd.StaticProperties), race0 + 1, !female0);
            string outcomeE = BodyLock.LastOutcome ?? "";
            ctx.True("e/prefix_ran", BodyLock.Applied > applied, ("outcome", outcomeE));
            ctx.True("e/identity_change_rejected", outcomeE.StartsWith("race or gender change rejected",
                StringComparison.Ordinal), ("outcome", outcomeE));
            ctx.True("e/static_key_unchanged", h.StaticBodyProperties == key0, ("outcome", outcomeE));
            ctx.Equal("e/race_kept", race0, c.Race);
            ctx.True("e/gender_kept", h.IsFemale == female0);
            ctx.Result("e/weight_kept", w0, h.Weight, h.Weight == w0);
            ctx.Result("e/build_kept", b0, h.Build, h.Build == b0);
            ctx.Equal("e/max_hp_unchanged", max0, h.MaxHitPoints);
        }
        finally
        {
            h.StaticBodyProperties = key0;
            h.Weight = w0;
            h.Build = b0;
            c.Race = race0;
            h.IsFemale = female0;
            WriteBaseline("_unmodifiedBuild", baseBuild);
            WriteBaseline("_unmodifiedWeight", baseWeight);
        }
    }

    /// <summary>DynamicBody's private main-hero baseline field (DynamicBodyCampaignBehavior.cs:27-29), or null.</summary>
    private static float? ReadBaseline(string field)
    {
        try
        {
            var dyn = Campaign.Current?.GetCampaignBehavior<DynamicBodyCampaignBehavior>();
            FieldInfo? f = typeof(DynamicBodyCampaignBehavior).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            return dyn != null && f?.GetValue(dyn) is float v ? v : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void WriteBaseline(string field, float? value)
    {
        if (value == null)
            return;
        try
        {
            var dyn = Campaign.Current?.GetCampaignBehavior<DynamicBodyCampaignBehavior>();
            FieldInfo? f = typeof(DynamicBodyCampaignBehavior).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            if (dyn != null && f != null)
                f.SetValue(dyn, value.Value);
        }
        catch (Exception)
        {
            // the baseline only steers DynamicBody's daily drift; a failed restore is harmless for later tests
        }
    }

    private static FaceGenerationParams Decode(Hero h, StaticBodyProperties key)
    {
        FaceGenerationParams p = FaceGenerationParams.Create();
        p.CurrentRace = h.CharacterObject.Race;
        p.CurrentGender = h.IsFemale ? 1 : 0;
        p.CurrentAge = h.Age;
        MBBodyProperties.GetParamsFromKey(ref p, new BodyProperties(new DynamicBodyProperties(h.Age, h.Weight, h.Build), key),
            false, false);
        return p;
    }

    private static float NativeHeight(Hero h, StaticBodyProperties key) => Decode(h, key).HeightMultiplier;
}
