using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Debug = TaleWorlds.Library.Debug;

namespace Ironflesh;

/// <summary>
/// Body lock (DESIGN §4.4.4 #4, PLAN step 7): a Harmony prefix on the single sink of every player body edit,
/// <c>CharacterObject.UpdatePlayerCharacterBodyProperties(BodyProperties properties, int race, bool isFemale)</c>
/// (CS/CharacterObject.cs:399-409, override of Core/BasicCharacterObject.cs:208). Callers reach it through the
/// base virtual (BodyGenerator.SaveCurrentCharacter, MB/BodyGenerator.cs:49-54), so the override is patched.
/// After character creation it keeps the hero's race, gender, Weight and Build, and keeps the height and body
/// deform keys of the old static key while taking face and hair from the new one. A request that changes race or
/// gender keeps the whole old static key (its face indices belong to another race or gender). When a face or hair
/// edit is dropped, the player sees a message. The Body tab is not hidden.
/// </summary>
[HarmonyPatch(typeof(CharacterObject), nameof(CharacterObject.UpdatePlayerCharacterBodyProperties),
    new[] { typeof(BodyProperties), typeof(int), typeof(bool) })]
internal static class BodyLockPatch
{
    /// <summary>Never throws: an exception here would escape into the face generator screen.</summary>
    [HarmonyPrefix]
    private static void Prefix(CharacterObject __instance, ref BodyProperties properties, ref int race,
        ref bool isFemale)
    {
        try
        {
            if (!IronfleshBodyBehavior.CreationDone || __instance == null || !__instance.IsPlayerCharacter
                || !__instance.IsHero || __instance.HeroObject == null)
                return;
            Hero h = __instance.HeroObject;
            int keepRace = __instance.Race;
            bool keepFemale = h.IsFemale;
            StaticBodyProperties oldKey = h.StaticBodyProperties;
            StaticBodyProperties newKey = properties.StaticProperties;
            bool identityChanged = race != keepRace || isFemale != keepFemale;
            StaticBodyProperties key;
            string outcome;
            if (identityChanged)
            {
                // The new key's face and hair indices belong to another race or gender (a Ctrl+V paste carries the
                // gender, FaceGenVM.SetBodyProperties; a debug editor or a multi-race mod can change both). Decoded
                // with the kept race and gender, the body comparison would be meaningless, so keep the old key.
                key = oldKey;
                outcome = oldKey == newKey
                    ? "race or gender change rejected; static key unchanged"
                    : "race or gender change rejected; kept the old static key (face edit dropped)";
            }
            else
                key = BodyLock.KeepBodyKeys(h, oldKey, newKey, out outcome);
            BodyLock.Record(outcome, identityChanged || properties.Weight != h.Weight || properties.Build != h.Build,
                faceEditDropped: key == oldKey && newKey != oldKey);
            properties = new BodyProperties(new DynamicBodyProperties(properties.Age, h.Weight, h.Build), key);
            race = keepRace;
            isFemale = keepFemale;
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] BodyLockPatch.Prefix: {e}");
        }
    }
}

/// <summary>Key merge of the body lock and its Harmony bootstrap.</summary>
internal static class BodyLock
{
    internal const string HarmonyId = "Ironflesh";

    /// <summary>True when PatchAll ran without an exception and the prefix is attached.</summary>
    internal static bool Patched { get; private set; }

    /// <summary>Times the prefix acted, and its last outcome (test surface).</summary>
    internal static int Applied { get; private set; }
    internal static string? LastOutcome { get; private set; }

    internal static void Record(string outcome, bool dynamicOrIdentityReverted, bool faceEditDropped)
    {
        Applied++;
        LastOutcome = outcome;
        Debug.Print($"[Ironflesh] Body lock: {outcome}"
                    + (dynamicOrIdentityReverted ? "; weight, build, race or gender kept." : "."));
        if (!faceEditDropped)
            return;
        try
        {
            // No-op without UI (InformationManager.cs:53-55).
            InformationManager.DisplayMessage(new InformationMessage(
                "Ironflesh: body shape, race and gender are locked after character creation. "
                + "Face and hair changes in this edit could not be kept separately and were discarded.", Colors.Red));
        }
        catch (Exception e)
        {
            Debug.Print($"[Ironflesh] Body lock message failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Patches the assembly; called from OnSubModuleLoad. Never throws (a missing Bannerlord.Harmony shows up as a
    /// FileNotFoundException from the NoInlining helper and is logged).
    /// </summary>
    internal static void Install()
    {
        try
        {
            PatchAll();
            Patched = IsAttached();
            Debug.Print(Patched
                ? "[Ironflesh] Harmony: body lock attached to CharacterObject.UpdatePlayerCharacterBodyProperties."
                : "[Ironflesh] Harmony: PatchAll ran but the body lock prefix is not attached.");
        }
        catch (Exception e)
        {
            Patched = false;
            Debug.Print($"[Ironflesh] Harmony patching failed; the body lock is off: {e}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PatchAll() => new Harmony(HarmonyId).PatchAll(typeof(BodyLock).Assembly);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAttached()
    {
        var target = AccessTools.Method(typeof(CharacterObject), nameof(CharacterObject.UpdatePlayerCharacterBodyProperties),
            new[] { typeof(BodyProperties), typeof(int), typeof(bool) });
        if (target == null)
            return false;
        Patches? info = Harmony.GetPatchInfo(target);
        return info != null && info.Prefixes.Any(p => p.owner == HarmonyId);
    }

    /// <summary>
    /// The static key to save: face and hair from <paramref name="newKey"/>, height and body deform keys
    /// (GroupId 0, the Body tab, FaceGenVM.cs:17-28,1531-1532; plus the "height", "weight" and "build" keys the
    /// editor hides, :1508-1522) from <paramref name="oldKey"/>, re-encoded with ProduceNumericKeyWithParams
    /// (MB/MBBodyProperties.cs:37-40). The merge is decoded again and checked; if the round trip moves a body key,
    /// or any native call fails, the old key is kept whenever the edit touched height or body (or that cannot be
    /// told), so only a pure face/hair edit can pass unmerged.
    /// </summary>
    internal static StaticBodyProperties KeepBodyKeys(Hero h, StaticBodyProperties oldKey, StaticBodyProperties newKey,
        out string outcome)
    {
        if (oldKey == newKey)
        {
            outcome = "static key unchanged";
            return newKey;
        }

        int race = h.CharacterObject.Race;
        int gender = h.IsFemale ? 1 : 0;
        float age = h.Age;
        var dyn = new DynamicBodyProperties(age, h.Weight, h.Build);
        bool? bodyChanged = null;
        try
        {
            FaceGenerationParams pOld = Decode(oldKey, dyn, race, gender, age);
            FaceGenerationParams pNew = Decode(newKey, dyn, race, gender, age);
            bool[] isBody = BodyKeyMask(race, gender, (int)age, Math.Min(pOld.KeyWeights.Length, pNew.KeyWeights.Length));
            bodyChanged = AsymHp.BodyKeysDiffer(pOld.HeightMultiplier, pNew.HeightMultiplier, pOld.KeyWeights,
                pNew.KeyWeights, isBody);
            if (bodyChanged == false)
            {
                outcome = "face/hair edit, body keys unchanged";
                return newKey;
            }

            pNew.HeightMultiplier = pOld.HeightMultiplier;
            for (int i = 0; i < isBody.Length; i++)
                if (isBody[i])
                    pNew.KeyWeights[i] = pOld.KeyWeights[i];
            pNew.CurrentRace = race;
            pNew.CurrentGender = gender;
            pNew.CurrentAge = age;

            var bp = new BodyProperties(dyn, newKey);
            MBBodyProperties.ProduceNumericKeyWithParams(pNew, false, false, ref bp);
            StaticBodyProperties merged = bp.StaticProperties;

            FaceGenerationParams pCheck = Decode(merged, dyn, race, gender, age);
            if (AsymHp.BodyKeysDiffer(pOld.HeightMultiplier, pCheck.HeightMultiplier, pOld.KeyWeights,
                    pCheck.KeyWeights, isBody))
            {
                outcome = "merge round trip moved a body key; kept the old static key (face edit dropped)";
                return oldKey;
            }
            outcome = "merged: height and body kept, face and hair taken";
            return merged;
        }
        catch (Exception e)
        {
            if (bodyChanged == false)
            {
                outcome = $"merge failed ({e.GetType().Name}) but body keys unchanged; new key taken";
                return newKey;
            }
            outcome = $"merge failed ({e.GetType().Name}: {e.Message}); kept the old static key";
            return oldKey;
        }
    }

    private static FaceGenerationParams Decode(StaticBodyProperties key, DynamicBodyProperties dyn, int race,
        int gender, float age)
    {
        FaceGenerationParams p = FaceGenerationParams.Create();
        p.CurrentRace = race;
        p.CurrentGender = gender;
        p.CurrentAge = age;
        MBBodyProperties.GetParamsFromKey(ref p, new BodyProperties(dyn, key), false, false);
        return p;
    }

    /// <summary>Which deform keys are body keys, as FaceGenVM.Refresh enumerates them (FaceGenVM.cs:1501-1533).</summary>
    private static bool[] BodyKeyMask(int race, int gender, int age, int keyCount)
    {
        int n = Math.Min(keyCount, MBBodyProperties.GetFaceGenInstancesLength(race, gender, age));
        var mask = new bool[Math.Max(0, n)];
        for (int i = 0; i < mask.Length; i++)
        {
            DeformKeyData d = MBBodyProperties.GetDeformKeyData(i, race, gender, age);
            mask[i] = d.GroupId == 0 || d.Id == "height" || d.Id == "weight" || d.Id == "build";
        }
        return mask;
    }
}
