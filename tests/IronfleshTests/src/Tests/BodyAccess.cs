using Ironflesh;
using IronfleshTests.Runner;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;

namespace IronfleshTests.Tests;

/// <summary>Readers shared by the body_* tests, hero_hp_fresh and the save round trip (TESTING §5.2 Step 6-7).</summary>
internal static class BodyAccess
{
    public static IronfleshBodyBehavior Require()
        => IronfleshBodyBehavior.Instance ?? throw new InvalidOperationException("IronfleshBodyBehavior.Instance is null");

    /// <summary>The body term from the behaviour's stored raw sliders and the active config; 0 without a snapshot.</summary>
    public static float Term(Hero h)
    {
        IronfleshBodyBehavior? b = IronfleshBodyBehavior.Instance;
        if (b == null || !b.TryGet(h, out float height, out float build, out float weight))
            return 0f;
        return AsymHp.BodyTerm(height, build, weight, AsymHp.Body, h.IsFemale);
    }

    /// <summary>
    /// The body term recomputed by the test itself (DESIGN §4.4.2, §4.4.7), without AsymHp.BodyTerm:
    /// points × (clamp(raw + offset, 0, 1) − 0.5) per slider. Null when gender normalisation is on (not mirrored).
    /// </summary>
    public static float? IndependentTerm(float height01, float build01, float weight01, BodyConfig c)
    {
        if (c.NormaliseHeightByGender)
            return null;
        static float Eff(float raw, float off) => Math.Max(0f, Math.Min(1f, raw + off));
        return c.HeightPoints * (Eff(height01, c.HeightOffset) - 0.5f)
               + c.BuildPoints * (Eff(build01, c.BuildOffset) - 0.5f)
               + c.WeightPoints * (Eff(weight01, c.WeightOffset) - 0.5f);
    }

    /// <summary>
    /// A lord that KillCharacterAction.ApplyByMurder kills at once (Actions/KillCharacterAction.cs:32-58): not the
    /// player, not a clan leader, not a player companion, not a child, not in a map event or siege. First by
    /// StringId, preferring one who leads no party, among those matching <paramref name="extra"/>.
    /// </summary>
    public static Hero? PickKillableLord(Func<Hero, bool> extra)
        => Hero.AllAliveHeroes
            .Where(h => h != null && h.IsLord && !h.IsChild && h != Hero.MainHero && !h.IsPlayerCompanion
                        && h.Clan != null && h.Clan != Clan.PlayerClan && h.Clan.Leader != h
                        && (h.PartyBelongedTo == null
                            || (h.PartyBelongedTo.MapEvent == null && h.PartyBelongedTo.SiegeEvent == null))
                        && extra(h))
            .OrderBy(h => h.PartyBelongedTo?.LeaderHero == h ? 1 : 0)
            .ThenBy(h => h.StringId, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// The Harmony owners of the prefixes on CharacterObject.UpdatePlayerCharacterBodyProperties(BodyProperties,
    /// int, bool) (CS/CharacterObject.cs:399-409), read with Harmony.GetPatchInfo; null when the method is not
    /// patched. NoInlining: 0Harmony is touched only here (it is loaded because Ironflesh requires Bannerlord.Harmony).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string[]? BodyLockPrefixOwners()
    {
        MethodInfo target = typeof(CharacterObject).GetMethod(nameof(CharacterObject.UpdatePlayerCharacterBodyProperties),
                                BindingFlags.Instance | BindingFlags.Public, null,
                                new[] { typeof(BodyProperties), typeof(int), typeof(bool) }, null)
                            ?? throw new MissingMethodException(nameof(CharacterObject),
                                nameof(CharacterObject.UpdatePlayerCharacterBodyProperties));
        Patches? info = Harmony.GetPatchInfo(target);
        return info?.Prefixes.Select(p => p.owner).ToArray();
    }

    /// <summary>Copies of the three saved dictionaries: height, build, weight.</summary>
    public static Dictionary<string, float>[] Copy(IronfleshBodyBehavior b) => new[]
    {
        b.Heights.ToDictionary(p => p.Key, p => p.Value),
        b.Builds.ToDictionary(p => p.Key, p => p.Value),
        b.Weights.ToDictionary(p => p.Key, p => p.Value),
    };

    /// <summary>After a save and load: the three dictionaries are identical and the creation flag is set.</summary>
    public static void CompareAfterLoad(RunContext ctx, Dictionary<string, float>[] saved)
    {
        IronfleshBodyBehavior? b = IronfleshBodyBehavior.Instance;
        if (!ctx.True("body/behaviour_present", b != null))
            return;
        ctx.True("body/creation_done_after_load", IronfleshBodyBehavior.CreationDone);
        ctx.True("body/provider_set_after_load", AsymHp.BodyTermProvider != null);
        Dictionary<string, float>[] now = Copy(b!);
        string[] names = { "height", "build", "weight" };
        for (int k = 0; k < names.Length && k < saved.Length; k++)
        {
            var diffs = new List<string>();
            foreach (var p in saved[k])
                if (!now[k].TryGetValue(p.Key, out float v) || Math.Abs(v - p.Value) > 1e-6f)
                    diffs.Add(p.Key);
            // New keys are allowed: heroes still pending at save time are backfilled by OnGameLoaded.
            string[] added = now[k].Keys.Where(id => !saved[k].ContainsKey(id)).ToArray();
            ctx.Equal($"body/{names[k]}_identical", 0, diffs.Count, ("saved", saved[k].Count),
                ("loaded", now[k].Count), ("diffs", diffs.Take(20).ToArray()));
            ctx.Info($"body/{names[k]}_backfilled_on_load", added.Length, ("ids", added.Take(20).ToArray()));
        }
    }
}
