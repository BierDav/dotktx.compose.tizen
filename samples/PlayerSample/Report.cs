using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuayPlayerSample;

internal enum Verdict { Info, Good, Bad }

internal sealed record Line(string Name, string Value, Verdict Verdict);

/// <summary>
/// What the checks found, in order. The running check's name stands in a file, so that one which takes the whole app down
/// is skipped the next time and says so.
/// </summary>
internal sealed class Report
{
    private readonly List<Line> _lines = new();
    private readonly HashSet<string> _crashed = new();
    private readonly string _running, _crashes;

    public Report(string directory)
    {
        _running = Path.Combine(directory, "running-check.txt");
        _crashes = Path.Combine(directory, "crashed-checks.txt");
        if (File.Exists(_running)) File.AppendAllText(_crashes, File.ReadAllText(_running) + "\n");
        File.Delete(_running);
        if (File.Exists(_crashes)) _crashed.UnionWith(File.ReadAllLines(_crashes));
    }

    public event Action<Line>? Added;

    public IReadOnlyList<Line> Lines { get { lock (_lines) return _lines.ToArray(); } }

    public void Add(string name, string value, Verdict verdict = Verdict.Info)
    {
        var line = new Line(name, value.ReplaceLineEndings(" "), verdict);
        lock (_lines) _lines.Add(line);
        Added?.Invoke(line);
    }

    /// <summary>False if this check took the app down before.</summary>
    public bool Begin(string name)
    {
        if (_crashed.Contains(name))
        {
            Add(name, "CRASHED the app last time, skipped now", Verdict.Bad);
            return false;
        }
        File.WriteAllText(_running, name);
        return true;
    }

    public void End() => File.Delete(_running);

    /// <summary>All checks have run: the next start tries the crashing ones again.</summary>
    public void Finished() => File.Delete(_crashes);
}
