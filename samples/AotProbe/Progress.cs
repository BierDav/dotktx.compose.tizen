using System;
using System.IO;

namespace AotProbe;

/// <summary>
/// One line on disk that says what is running. A crash can't be caught, but the line is still there at the next start.
/// </summary>
internal sealed class Progress
{
    private readonly string _file;

    /// <summary>What the previous run was doing when it died, or null.</summary>
    public string? DiedAt { get; }

    public Progress(string directory)
    {
        _file = Path.Combine(directory, "progress.txt");
        try { if (File.Exists(_file)) DiedAt = File.ReadAllText(_file); }
        catch (Exception) { }
        if (DiedAt == "") DiedAt = null;
    }

    public void Note(string what)
    {
        try
        {
            using var stream = new FileStream(_file, FileMode.Create, FileAccess.Write);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(what));
            stream.Flush(flushToDisk: true);
        }
        catch (Exception) { }
    }

    public void Clear() => Note("");
}
