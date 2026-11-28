using System.IO;
using System.Runtime.CompilerServices;
using TaleWorlds.CampaignSystem;
using Xunit;

namespace Ironflesh.Tests;

/// <summary>
/// Body term with ironflesh.json offsets and points (DESIGN §4.4.2, §4.4.7), the managed height decode (§4.4.1),
/// the body-lock key comparison (§4.4.4 #4) and the body behaviour's save keys.
/// </summary>
public class BodyTermConfigTests
{
    private const double Eps = 1e-4;

    private static BodyConfig With(float hOff = 0f, float bOff = 0f, float wOff = 0f,
        float hPts = AsymHp.BodyHeightPts, float bPts = AsymHp.BodyBuildPts, float wPts = AsymHp.BodyWeightPts,
        bool normalise = false)
        => new(hOff, bOff, wOff, hPts, bPts, wPts, normalise);

    private static void Near(double expected, float actual) => Assert.InRange(actual, expected - Eps, expected + Eps);

    [Fact]
    public void Defaults_come_from_the_AsymHp_constants()
    {
        BodyConfig d = BodyConfig.Default;
        Assert.Equal(0f, d.HeightOffset);
        Assert.Equal(0f, d.BuildOffset);
        Assert.Equal(0f, d.WeightOffset);
        Assert.Equal(12f, d.HeightPoints);
        Assert.Equal(10f, d.BuildPoints);
        Assert.Equal(0f, d.WeightPoints);
        Assert.False(d.NormaliseHeightByGender);
        Assert.Equal(BodyConfig.Default, AsymHp.Body);   // no test may leave a changed config behind
    }

    // DESIGN §4.4.2 grid through the config overload with the defaults.
    [Theory]
    [InlineData(0.2f, 0.2f, -6.6)]
    [InlineData(0.2f, 0.5f, -3.6)]
    [InlineData(0.2f, 0.8f, -0.6)]
    [InlineData(0.5f, 0.2f, -3.0)]
    [InlineData(0.5f, 0.5f, 0.0)]
    [InlineData(0.5f, 0.8f, 3.0)]
    [InlineData(0.8f, 0.2f, 0.6)]
    [InlineData(0.8f, 0.5f, 3.6)]
    [InlineData(0.8f, 0.8f, 6.6)]
    [InlineData(0f, 0f, -11.0)]
    [InlineData(1f, 1f, 11.0)]
    public void Default_config_reproduces_the_design_grid(float height, float build, double expected)
    {
        Near(expected, AsymHp.BodyTerm(height, build, 0.9f, BodyConfig.Default, isFemale: false));
        Near(expected, AsymHp.BodyTerm(height, build, 0.1f, BodyConfig.Default, isFemale: true));
    }

    [Fact]
    public void Offset_plus_0_6_on_an_average_slider_reaches_the_maximum()
    {
        Assert.Equal(1f, AsymHp.ApplyOffset(0.5f, 0.6f), 5);
        Near(6.0, AsymHp.BodyTerm(0.5f, 0.5f, 0.5f, With(hOff: 0.6f), false));   // +6 height
        Near(5.0, AsymHp.BodyTerm(0.5f, 0.5f, 0.5f, With(bOff: 0.6f), false));   // +5 build
    }

    [Fact]
    public void Offset_is_clamped_to_the_slider_range()
    {
        Assert.Equal(1f, AsymHp.ApplyOffset(0.8f, 0.6f), 5);
        Assert.Equal(0f, AsymHp.ApplyOffset(0.2f, -0.6f), 5);
        Near(6.0, AsymHp.BodyTerm(0.9f, 0.5f, 0.5f, With(hOff: 1f), false));
        Near(-11.0, AsymHp.BodyTerm(0.7f, 0.9f, 0.5f, With(hOff: -1f, bOff: -1f), false));
    }

    [Fact]
    public void Negative_offset_lowers_the_term()
    {
        Assert.Equal(0.2f, AsymHp.ApplyOffset(0.5f, -0.3f), 5);
        Near(-3.0, AsymHp.BodyTerm(0.5f, 0.5f, 0.5f, With(bOff: -0.3f), false));
        Near(-1.2, AsymHp.BodyTerm(0.5f, 0.5f, 0.5f, With(hOff: -0.1f), false));
    }

    [Fact]
    public void Weight_counts_only_with_points()
    {
        Near(0.0, AsymHp.BodyTerm(0.5f, 0.5f, 1f, With(wOff: 0.4f), false));     // 0 points: off
        Near(2.0, AsymHp.BodyTerm(0.5f, 0.5f, 0.75f, With(wPts: 8f), false));    // 8 × 0.25
        Near(4.0, AsymHp.BodyTerm(0.5f, 0.5f, 0.75f, With(wPts: 8f, wOff: 0.6f), false)); // clamp 1.0 → 8 × 0.5
    }

    [Fact]
    public void Points_override_the_weights()
    {
        Near(10.0, AsymHp.BodyTerm(1f, 0.5f, 0.5f, With(hPts: 20f), false));
        Near(0.0, AsymHp.BodyTerm(1f, 0f, 0.5f, With(hPts: 0f, bPts: 0f), false));
    }

    [Fact]
    public void Broken_sliders_read_as_average()
    {
        Near(0.0, AsymHp.BodyTerm(float.NaN, float.PositiveInfinity, float.NaN, BodyConfig.Default, false));
        Near(6.0, AsymHp.BodyTerm(3f, 0.5f, 0.5f, BodyConfig.Default, false));   // raw values above 1 clamp
        Assert.Equal(0.5f, AsymHp.ApplyOffset(0.5f, float.NaN), 5);
    }

    [Fact]
    public void Gender_normalisation_centres_on_the_median_and_is_off_by_default()
    {
        float median = AsymHp.HeightMedianMale;
        Near(0.0, AsymHp.BodyTerm(median, 0.5f, 0.5f, With(normalise: true), false));
        Near(0.0, AsymHp.BodyTerm(AsymHp.HeightMedianFemale, 0.5f, 0.5f, With(normalise: true), true));
        Near(12f * (median - 0.5f), AsymHp.BodyTerm(median, 0.5f, 0.5f, BodyConfig.Default, false));
        Assert.Equal(0.6f, AsymHp.NormaliseHeight(0.5f, 0.4f), 5);
        Assert.Equal(1f, AsymHp.NormaliseHeight(0.95f, 0.3f), 5);
    }

    [Fact]
    public void Managed_height_reads_six_bits_from_bit_19_of_KeyPart8()
    {
        Assert.Equal(0.5f, AsymHp.ManagedHeight01(0UL));                      // unknown key
        Assert.Equal(1f, AsymHp.ManagedHeight01(63UL << 19), 5);
        Assert.Equal(30f / 63f, AsymHp.ManagedHeight01(30UL << 19), 5);
        Assert.Equal(0f, AsymHp.ManagedHeight01(1UL), 5);                     // nonzero, height bits 0
        ulong noise = (30UL << 19) | 0x7FFFFUL | (0xFFUL << 25) | (0xFFUL << 40);   // bits around 19..24
        Assert.Equal(30f / 63f, AsymHp.ManagedHeight01(noise), 5);
    }

    [Fact]
    public void Body_keys_differ_only_beyond_the_tolerance_and_only_on_body_keys()
    {
        float[] a = { 0.1f, 0.5f, 0.9f };
        float[] faceEdit = { 0.1f, 0.2f, 0.9f };
        float[] bodyEdit = { 0.4f, 0.5f, 0.9f };
        bool[] mask = { true, false, true };
        Assert.False(AsymHp.BodyKeysDiffer(0.5f, 0.5f, a, a, mask));
        Assert.False(AsymHp.BodyKeysDiffer(0.5f, 0.5f, a, faceEdit, mask));
        Assert.True(AsymHp.BodyKeysDiffer(0.5f, 0.5f, a, bodyEdit, mask));
        Assert.True(AsymHp.BodyKeysDiffer(0.5f, 0.6f, a, a, mask));                         // height
        Assert.False(AsymHp.BodyKeysDiffer(0.5f, 0.5f + 1f / 63f, a, a, mask));            // one 6-bit step
        Assert.True(AsymHp.BodyKeysDiffer(0.5f, 0.5f, a, new[] { 0.1f, 0.5f }, mask));     // missing body key
    }
}

/// <summary>The body behaviour's save keys and static instance (shares static state with the Veteran tests).</summary>
[Collection(StaticStateCollection.Name)]
public class BodyBehaviorTests
{
    [Fact]
    public void Body_behaviour_saves_three_dictionaries_and_the_creation_flag()
    {
        try
        {
            var save = new FakeStore(saving: true);
            new IronfleshBodyBehavior().SyncData(save);
            Assert.Equal(
                new[] { "Ironflesh_BodyBuild_v1", "Ironflesh_BodyCreationDone_v1", "Ironflesh_BodyHeight_v1", "Ironflesh_BodyWeight_v1" },
                save.Records.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.IsType<Dictionary<string, float>>(save.Records["Ironflesh_BodyHeight_v1"]);
            Assert.IsType<bool>(save.Records["Ironflesh_BodyCreationDone_v1"]);

            var load = new FakeStore(saving: false);
            load.Records["Ironflesh_BodyHeight_v1"] = new Dictionary<string, float> { ["lord_1_1"] = 0.8f };
            load.Records["Ironflesh_BodyBuild_v1"] = null;   // a null record is replaced
            load.Records["Ironflesh_BodyCreationDone_v1"] = true;
            var b = new IronfleshBodyBehavior();
            b.SyncData(load);
            Assert.Equal(0.8f, b.Heights["lord_1_1"]);
            Assert.Empty(b.Builds);
            Assert.Empty(b.Weights);
            Assert.True(IronfleshBodyBehavior.CreationDone);
            AsymHp.ResetState();
            Assert.False(IronfleshBodyBehavior.CreationDone);
            Assert.Null(IronfleshBodyBehavior.Instance);
        }
        finally
        {
            AsymHp.ResetState();
        }
    }

    /// <summary>In-memory IDataStore with the vanilla semantics (CampaignBehaviorDataStore.cs:26-37).</summary>
    private sealed class FakeStore(bool saving) : IDataStore
    {
        public readonly Dictionary<string, object?> Records = new();
        public bool IsSaving => saving;
        public bool IsLoading => !saving;

        public bool SyncData<T>(string key, ref T data)
        {
            if (saving)
            {
                Records.Add(key, data);
                return true;
            }
            if (!Records.TryGetValue(key, out object? v))
                return false;
            data = (T)v!;
            return true;
        }
    }
}

/// <summary>ironflesh.json parsing and validation (DESIGN §4.4.7).</summary>
public class ConfigParseTests
{
    private static BodyConfig Parse(string json, out List<string> warnings)
    {
        warnings = new List<string>();
        return IronfleshConfig.Parse(json, warnings);
    }

    private static string RepoRoot([CallerFilePath] string here = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>
    /// The repo's Module/ironflesh.json is the user's editable copy (README), so only check that it parses cleanly;
    /// its values are not pinned.
    /// </summary>
    [Fact]
    public void Shipped_file_parses_without_warnings()
    {
        string path = Path.Combine(RepoRoot(), "Module", IronfleshConfig.FileName);
        var warnings = new List<string>();
        IronfleshConfig.LoadFile(path, warnings);
        Assert.Empty(warnings);
    }

    /// <summary>The defaults written out as the shipped example lists them (inline, not the file on disk).</summary>
    [Fact]
    public void Defaults_match_the_documented_example()
    {
        BodyConfig c = Parse(@"{ ""body"": {
            ""height"": { ""offset"": 0.0, ""points"": 12.0 },
            ""build"":  { ""offset"": 0.0, ""points"": 10.0 },
            ""weight"": { ""offset"": 0.0, ""points"": 0.0 },
            ""normaliseHeightByGender"": false } }", out var w);
        Assert.Empty(w);
        Assert.Equal(BodyConfig.Default, c);
    }

    [Fact]
    public void Valid_file_sets_every_value()
    {
        BodyConfig c = Parse(@"{ ""body"": {
            ""height"": { ""offset"": 0.6, ""points"": 14 },
            ""build"":  { ""offset"": -0.25, ""points"": 8.5 },
            ""weight"": { ""offset"": 0.1, ""points"": 4 },
            ""normaliseHeightByGender"": true } }", out var w);
        Assert.Empty(w);
        Assert.Equal(new BodyConfig(0.6f, -0.25f, 0.1f, 14f, 8.5f, 4f, true), c);
    }

    [Fact]
    public void Missing_keys_keep_their_defaults()
    {
        BodyConfig c = Parse(@"{ ""body"": { ""build"": { ""offset"": 0.6 } } }", out var w);
        Assert.Empty(w);
        Assert.Equal(BodyConfig.Default with { BuildOffset = 0.6f }, c);
        Assert.Equal(BodyConfig.Default, Parse("{}", out var w2));
        Assert.Empty(w2);
        Assert.Equal(BodyConfig.Default, Parse(@"{ ""body"": null }", out _));
    }

    [Fact]
    public void Missing_file_gives_defaults_and_a_warning()
    {
        var warnings = new List<string>();
        string path = Path.Combine(Path.GetTempPath(), "ironflesh-missing-" + Guid.NewGuid().ToString("N") + ".json");
        Assert.Equal(BodyConfig.Default, IronfleshConfig.LoadFile(path, warnings));
        Assert.Single(warnings);
        Assert.Contains("not found", warnings[0]);
    }

    [Fact]
    public void File_on_disk_is_read()
    {
        string path = Path.Combine(Path.GetTempPath(), "ironflesh-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, @"{ ""body"": { ""height"": { ""offset"": 0.6 } } }");
            var warnings = new List<string>();
            Assert.Equal(0.6f, IronfleshConfig.LoadFile(path, warnings).HeightOffset);
            Assert.Empty(warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ \"body\": { \"height\": { \"offset\": 0.6 } ")]
    [InlineData("{ body: [1, 2 }")]
    [InlineData("not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("42")]
    public void Invalid_json_gives_defaults_and_a_warning(string json)
    {
        Assert.Equal(BodyConfig.Default, Parse(json, out var w));
        Assert.Single(w);
    }

    [Fact]
    public void Out_of_range_values_are_clamped_and_logged()
    {
        BodyConfig c = Parse(@"{ ""body"": {
            ""height"": { ""offset"": 1.5, ""points"": -3 },
            ""build"":  { ""offset"": -2, ""points"": 80 },
            ""weight"": { ""offset"": 1, ""points"": 50 } } }", out var w);
        Assert.Equal(new BodyConfig(1f, -1f, 1f, 0f, 50f, 50f, false), c);
        Assert.Equal(4, w.Count);
        Assert.All(w, s => Assert.Contains("clamped", s));
    }

    [Fact]
    public void Integers_beyond_long_are_clamped_not_thrown()
    {
        // Newtonsoft stores these as BigInteger, which tok.Value<double>() cannot convert.
        BodyConfig c = Parse(@"{ ""body"": {
            ""height"": { ""offset"": 100000000000000000000000, ""points"": -100000000000000000000000 } } }",
            out var w);
        Assert.Equal(BodyConfig.Default with { HeightOffset = 1f, HeightPoints = 0f }, c);
        Assert.Equal(2, w.Count);
        Assert.All(w, s => Assert.Contains("clamped", s));
    }

    [Fact]
    public void Wrong_types_keep_the_default_and_are_logged()
    {
        BodyConfig c = Parse(@"{ ""body"": {
            ""height"": { ""offset"": ""0.6"", ""points"": true },
            ""build"": 5,
            ""normaliseHeightByGender"": ""yes"" } }", out var w);
        Assert.Equal(BodyConfig.Default, c);
        Assert.Equal(4, w.Count);
        Assert.Equal(BodyConfig.Default, Parse(@"{ ""body"": [] }", out var w2));
        Assert.Single(w2);
    }

    [Fact]
    public void Comments_and_underscore_keys_are_allowed_unknown_keys_warn()
    {
        BodyConfig c = Parse(@"{
            // a line comment
            ""_comment"": [""x""],
            ""body"": { ""_note"": 1, ""height"": { ""offset"": 0.2, ""_why"": ""taller"" } /* block */ },
            ""Body"": {},
            ""extra"": 1 }", out var w);
        Assert.Equal(0.2f, c.HeightOffset);
        Assert.Equal(2, w.Count);
        Assert.All(w, s => Assert.Contains("unknown key", s));
    }

    [Fact]
    public void Describe_lists_every_value()
    {
        string s = IronfleshConfig.Describe(new BodyConfig(0.6f, 0f, 0f, 12f, 10f, 0f, false));
        Assert.Contains("height offset 0.6 points 12", s);
        Assert.Contains("build offset 0 points 10", s);
        Assert.Contains("weight offset 0 points 0", s);
    }
}
