using System.Globalization;

namespace IronfleshTests.Runner;

/// <summary>
/// job.txt (TESTING §3.3): one <c>key=value</c> per line, written by the runner script. Lines starting with '#'
/// and unknown keys are ignored.
/// </summary>
internal sealed class Job
{
    public const string EnvVar = "IRONFLESH_TEST_JOB";
    public const double DefaultTimeoutSeconds = 900;

    public string Path { get; private set; } = "";
    public string ResultFile { get; private set; } = "";
    public string DoneFile { get; private set; } = "";
    public string Profile { get; private set; } = "default";
    public double TimeoutSeconds { get; private set; } = DefaultTimeoutSeconds;

    /// <summary>Test names to run; empty means every registered test.</summary>
    public List<string> Tests { get; } = new();

    public bool Selects(string testName)
        => Tests.Count == 0 || Tests.Contains(testName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Null when the environment variable is not set: the module then stays idle.</summary>
    public static Job? FromEnvironment()
    {
        string? path = Environment.GetEnvironmentVariable(EnvVar);
        return string.IsNullOrWhiteSpace(path) ? null : Load(path!.Trim().Trim('"'));
    }

    public static Job Load(string path)
    {
        var job = new Job { Path = path };
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || eq <= 0)
                continue;

            string key = line.Substring(0, eq).Trim().ToLowerInvariant();
            string value = line.Substring(eq + 1).Trim();
            switch (key)
            {
                case "result_file": job.ResultFile = value; break;
                case "done_file": job.DoneFile = value; break;
                case "profile": job.Profile = value; break;
                case "timeout_s":
                    job.TimeoutSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
                    break;
                case "tests":
                    foreach (string t in value.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!t.Equals("all", StringComparison.OrdinalIgnoreCase))
                            job.Tests.Add(t.Trim());
                    }
                    break;
            }
        }

        if (job.ResultFile.Length == 0)
            throw new InvalidDataException($"{path}: result_file is missing");
        if (job.DoneFile.Length == 0)
            throw new InvalidDataException($"{path}: done_file is missing");
        if (job.TimeoutSeconds <= 0)
            throw new InvalidDataException($"{path}: timeout_s must be positive");
        return job;
    }
}
