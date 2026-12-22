using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace TvProbe;

internal enum Verdict { Info, Good, Bad }

internal sealed record Line(string Name, string Value, Verdict Verdict);

/// <summary>
/// The results. Every check runs inside <see cref="Run"/>, which turns an exception into a result. A check that
/// could take the whole process down leaves a note on disk first, so the next start skips it and says so, until a
/// run got to the end (<see cref="Finished"/>).
/// </summary>
internal sealed class Report
{
    private readonly object _gate = new();
    private readonly List<Line> _lines = new();
    private readonly string _notesDir;
    private readonly HashSet<string> _crashed = new();

    /// <summary>Gets every new line, for dlog or the console.</summary>
    public Action<Line>? Log { get; init; }

    public Report(string notesDir)
    {
        _notesDir = notesDir;
        try
        {
            if (File.Exists(CrashList)) foreach (var l in File.ReadAllLines(CrashList)) _crashed.Add(l);
            if (File.Exists(RunningNote))
            {
                _crashed.Add(File.ReadAllText(RunningNote));
                File.WriteAllLines(CrashList, _crashed);
                File.Delete(RunningNote);
            }
        }
        catch (Exception)
        {
            // Without a writable directory a crashing check would crash again; everything else still works.
        }
    }

    private string RunningNote => Path.Combine(_notesDir, "running-check.txt");
    private string CrashList => Path.Combine(_notesDir, "crashed-checks.txt");

    public IReadOnlyList<Line> Lines { get { lock (_gate) return _lines.ToArray(); } }

    public void Set(string name, string value, Verdict verdict = Verdict.Info)
    {
        var line = new Line(name, string.IsNullOrWhiteSpace(value) ? "(empty)" : value.Trim(), verdict);
        lock (_gate)
        {
            var at = _lines.FindIndex(l => l.Name == name);
            if (at >= 0 && _lines[at] == line) return;
            if (at >= 0) _lines[at] = line; else _lines.Add(line);
        }
        try { Log?.Invoke(line); } catch (Exception) { }
    }

    /// <summary>Runs a check that can fail only with an exception.</summary>
    public void Run(string name, Func<(string, Verdict)> check)
    {
        try
        {
            var (value, verdict) = Call(check);
            Set(name, value, verdict);
        }
        catch (Exception e)
        {
            Set(name, "failed: " + Describe(e), Verdict.Bad);
        }
    }

    public void Run(string name, Func<string> check) => Run(name, () => (check(), Verdict.Info));

    /// <summary>Runs a check that might crash the process (native code), at most once if it does.</summary>
    public void RunRisky(string name, Func<(string, Verdict)> check)
    {
        if (_crashed.Contains(name))
        {
            Set(name, "CRASHED the app last time, skipped now", Verdict.Bad);
            return;
        }
        BeginRisky(name);
        Run(name, check);
        EndRisky();
    }

    public bool Crashed(string name) => _crashed.Contains(name);
    public void BeginRisky(string name) { try { File.WriteAllText(RunningNote, name); } catch (Exception) { } }
    public void EndRisky() { try { File.Delete(RunningNote); } catch (Exception) { } }

    /// <summary>Every check has run: the next start tries the crashing ones again.</summary>
    public void Finished() { try { File.Delete(CrashList); } catch (Exception) { } }

    // Not inlined: a missing type or method then surfaces here, inside the caller's try.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string, Verdict) Call(Func<(string, Verdict)> check) => check();

    public static string Describe(Exception e)
    {
        while (e is System.Reflection.TargetInvocationException or TypeInitializationException && e.InnerException != null) e = e.InnerException;
        return e.GetType().Name + ": " + string.Join(" ", e.Message.Split('\n').Select(l => l.Trim()));
    }
}
