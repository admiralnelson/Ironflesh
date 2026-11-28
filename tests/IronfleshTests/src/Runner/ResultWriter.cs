using System.Diagnostics;
using System.Text;
using Newtonsoft.Json;
using Debug = TaleWorlds.Library.Debug;

namespace IronfleshTests.Runner;

/// <summary>
/// JSON-lines result file (TESTING §3.8). Every line is appended and closed at once, so a crash keeps everything
/// written so far. Each line is mirrored to rgl_log through Debug.Print, but the JSON file is the source of truth
/// (rgl flush timing is unverified).
/// </summary>
internal sealed class ResultWriter
{
    public const string LogPrefix = "[IronfleshTests]";

    private static readonly JsonSerializerSettings Settings = new()
    {
        Formatting = Formatting.None,
        FloatFormatHandling = FloatFormatHandling.String,
        NullValueHandling = NullValueHandling.Include,
    };

    private readonly string _path;
    private readonly Stopwatch _clock;

    public ResultWriter(string path, Stopwatch clock)
    {
        _path = path;
        _clock = clock;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    /// <summary>Writes one line: <c>{"t":..., "event":..., ...fields}</c>.</summary>
    public void Write(string evt, params (string Key, object? Value)[] fields)
    {
        var obj = new Dictionary<string, object?>
        {
            ["t"] = Math.Round(_clock.Elapsed.TotalSeconds, 2),
            ["event"] = evt,
        };
        foreach (var (key, value) in fields)
            obj[key] = value;

        string line = JsonConvert.SerializeObject(obj, Settings);
        try
        {
            File.AppendAllText(_path, line + "\n", new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            Debug.Print($"{LogPrefix} result write failed: {ex.Message}");
        }
        Debug.Print($"{LogPrefix} {line}");
    }

    /// <summary>The done marker (TESTING §3.8): written once, after the summary line.</summary>
    public static void WriteDone(string doneFile, bool pass)
    {
        string? dir = Path.GetDirectoryName(doneFile);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(doneFile, pass ? "PASS" : "FAIL", new UTF8Encoding(false));
    }
}
