using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TaleWorlds.ModuleManager;
using Debug = TaleWorlds.Library.Debug;

namespace Ironflesh;

/// <summary>
/// Reads Module/ironflesh.json (next to SubModule.xml, deployed with the module) once at OnSubModuleLoad and
/// installs the result in <see cref="AsymHp.Body"/> (DESIGN §4.4.7). Defaults come from AsymHp. A missing or invalid
/// file, a wrong type or an out-of-range value never throws: the default (or the clamped value) is used and a
/// warning goes to the game log. <see cref="Parse"/> and <see cref="LoadFile"/> have no game dependency, so they run
/// in the offline tests.
/// </summary>
internal static class IronfleshConfig
{
    public const string FileName = "ironflesh.json";
    public const string ModuleId = "Ironflesh";
    private const string LogPrefix = "[Ironflesh] Config: ";

    /// <summary>The file the active settings came from, or null when the defaults are in use.</summary>
    internal static string? LoadedFrom { get; private set; }

    /// <summary>Warnings of the last <see cref="LoadAtStartup"/> (also printed to the game log).</summary>
    internal static IReadOnlyList<string> LastWarnings { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Resolves the module folder, reads the file and sets <see cref="AsymHp.Body"/>. Never throws.
    /// </summary>
    public static void LoadAtStartup()
    {
        var warnings = new List<string>();
        BodyConfig cfg = BodyConfig.Default;
        string? path = null;
        try
        {
            string? dir = ResolveModuleDir();
            if (dir == null)
                warnings.Add("module folder not found; using defaults.");
            else
            {
                path = Path.Combine(dir, FileName);
                cfg = LoadFile(path, warnings);
            }
        }
        catch (Exception e)
        {
            warnings.Add($"unexpected error, using defaults: {e.GetType().Name}: {e.Message}");
            cfg = BodyConfig.Default;
        }

        AsymHp.Body = cfg;
        LoadedFrom = path != null && File.Exists(path) ? path : null;
        LastWarnings = warnings;
        foreach (string w in warnings)
            Debug.Print(LogPrefix + w);
        Debug.Print(LogPrefix + (LoadedFrom ?? "(defaults)") + " -> " + Describe(cfg));
    }

    /// <summary>One line with every body setting, for the log.</summary>
    public static string Describe(in BodyConfig c)
        => string.Format(CultureInfo.InvariantCulture,
            "height offset {0:0.###} points {1:0.###}; build offset {2:0.###} points {3:0.###}; "
            + "weight offset {4:0.###} points {5:0.###}; normaliseHeightByGender {6}",
            c.HeightOffset, c.HeightPoints, c.BuildOffset, c.BuildPoints, c.WeightOffset, c.WeightPoints,
            c.NormaliseHeightByGender);

    /// <summary>Reads and parses a file; a missing or unreadable file gives the defaults and a warning.</summary>
    public static BodyConfig LoadFile(string path, List<string> warnings)
    {
        string text;
        try
        {
            if (!File.Exists(path))
            {
                warnings.Add($"{path} not found; using defaults.");
                return BodyConfig.Default;
            }
            text = File.ReadAllText(path);
        }
        catch (Exception e)
        {
            warnings.Add($"cannot read {path} ({e.GetType().Name}: {e.Message}); using defaults.");
            return BodyConfig.Default;
        }
        return Parse(text, warnings);
    }

    /// <summary>
    /// Parses the JSON text. Expected shape (every field optional; "_"-prefixed keys are comments):
    /// <code>
    /// { "body": { "height": { "offset": 0, "points": 12 }, "build": { "offset": 0, "points": 10 },
    ///             "weight": { "offset": 0, "points": 0 }, "normaliseHeightByGender": false } }
    /// </code>
    /// Offsets are clamped to [BodyOffsetMin, BodyOffsetMax], points to [BodyPointsMin, BodyPointsMax].
    /// </summary>
    public static BodyConfig Parse(string? json, List<string> warnings)
    {
        BodyConfig d = BodyConfig.Default;
        if (string.IsNullOrWhiteSpace(json))
        {
            warnings.Add("file is empty; using defaults.");
            return d;
        }

        JToken root;
        try
        {
            root = JToken.Parse(json!, new JsonLoadSettings { CommentHandling = CommentHandling.Ignore });
        }
        catch (Exception e)
        {
            warnings.Add($"invalid JSON ({e.GetType().Name}: {e.Message}); using defaults.");
            return d;
        }
        if (root is not JObject rootObj)
        {
            warnings.Add("the top level is not a JSON object; using defaults.");
            return d;
        }
        WarnUnknown(rootObj, "", warnings, "body");

        JToken? bodyTok = rootObj["body"];
        if (bodyTok == null || bodyTok.Type == JTokenType.Null)
            return d;
        if (bodyTok is not JObject body)
        {
            warnings.Add("\"body\" is not an object; using defaults.");
            return d;
        }
        WarnUnknown(body, "body.", warnings, "height", "build", "weight", "normaliseHeightByGender");

        (float hOff, float hPts) = ReadSlider(body, "height", d.HeightOffset, d.HeightPoints, warnings);
        (float bOff, float bPts) = ReadSlider(body, "build", d.BuildOffset, d.BuildPoints, warnings);
        (float wOff, float wPts) = ReadSlider(body, "weight", d.WeightOffset, d.WeightPoints, warnings);
        bool normalise = ReadBool(body, "normaliseHeightByGender", "body.", d.NormaliseHeightByGender, warnings);
        return new BodyConfig(hOff, bOff, wOff, hPts, bPts, wPts, normalise);
    }

    private static (float Offset, float Points) ReadSlider(JObject body, string name, float defOffset,
        float defPoints, List<string> warnings)
    {
        JToken? tok = body[name];
        if (tok == null || tok.Type == JTokenType.Null)
            return (defOffset, defPoints);
        if (tok is not JObject o)
        {
            warnings.Add($"\"body.{name}\" is not an object; using its defaults.");
            return (defOffset, defPoints);
        }
        string path = "body." + name + ".";
        WarnUnknown(o, path, warnings, "offset", "points");
        float offset = ReadNumber(o, "offset", path, defOffset, AsymHp.BodyOffsetMin, AsymHp.BodyOffsetMax, warnings);
        float points = ReadNumber(o, "points", path, defPoints, AsymHp.BodyPointsMin, AsymHp.BodyPointsMax, warnings);
        return (offset, points);
    }

    private static float ReadNumber(JObject o, string key, string path, float def, float min, float max,
        List<string> warnings)
    {
        JToken? tok = o[key];
        if (tok == null || tok.Type == JTokenType.Null)
            return def;
        if (tok.Type != JTokenType.Integer && tok.Type != JTokenType.Float)
        {
            warnings.Add($"\"{path}{key}\" is not a number ({tok.Type}); using {Fmt(def)}.");
            return def;
        }
        double v;
        try
        {
            // The explicit conversion also handles integers beyond long, which Newtonsoft stores as BigInteger
            // (not IConvertible, so tok.Value<double>() would throw InvalidCastException).
            v = (double)tok;
        }
        catch (Exception e)
        {
            warnings.Add($"\"{path}{key}\" cannot be read as a number ({e.GetType().Name}); using {Fmt(def)}.");
            return def;
        }
        if (double.IsNaN(v) || double.IsInfinity(v))
        {
            warnings.Add($"\"{path}{key}\" is not a finite number; using {Fmt(def)}.");
            return def;
        }
        if (v < min || v > max)
        {
            float clamped = (float)Math.Max(min, Math.Min(max, v));
            warnings.Add($"\"{path}{key}\" = {Fmt((float)v)} is outside {Fmt(min)}..{Fmt(max)}; clamped to {Fmt(clamped)}.");
            return clamped;
        }
        return (float)v;
    }

    private static bool ReadBool(JObject o, string key, string path, bool def, List<string> warnings)
    {
        JToken? tok = o[key];
        if (tok == null || tok.Type == JTokenType.Null)
            return def;
        if (tok.Type != JTokenType.Boolean)
        {
            warnings.Add($"\"{path}{key}\" is not true or false ({tok.Type}); using {(def ? "true" : "false")}.");
            return def;
        }
        return tok.Value<bool>();
    }

    private static void WarnUnknown(JObject o, string path, List<string> warnings, params string[] known)
    {
        foreach (JProperty p in o.Properties())
            if (!p.Name.StartsWith("_", StringComparison.Ordinal) && Array.IndexOf(known, p.Name) < 0)
                warnings.Add($"unknown key \"{path}{p.Name}\" ignored (keys are case-sensitive).");
    }

    private static string Fmt(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// The module folder: two levels above the Ironflesh assembly (Modules/Ironflesh/bin/Win64_Shipping_Client),
    /// accepted when it holds SubModule.xml; otherwise ModuleHelper.GetModuleFullPath("Ironflesh")
    /// (TaleWorlds.ModuleManager/ModuleHelper.cs:71-74, throws for an unknown id).
    /// </summary>
    internal static string? ResolveModuleDir()
    {
        try
        {
            string loc = typeof(IronfleshConfig).Assembly.Location;
            if (!string.IsNullOrEmpty(loc))
            {
                string? dir = Path.GetDirectoryName(loc);
                string? module = dir == null ? null : Path.GetFullPath(Path.Combine(dir, "..", ".."));
                if (module != null && File.Exists(Path.Combine(module, "SubModule.xml")))
                    return module;
            }
        }
        catch (Exception)
        {
            // fall through to the module manager
        }
        try
        {
            return ModuleManagerPath();
        }
        catch (Exception)
        {
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ModuleManagerPath() => ModuleHelper.GetModuleFullPath(ModuleId);
}
