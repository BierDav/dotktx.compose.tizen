using System.Collections.Concurrent;
using System.Linq;

/// <summary>How many of skiko's native objects are alive, by class. ../Program.cs makes skiko call this.</summary>
public static class LiveObjects
{
    static readonly ConcurrentDictionary<string, int> Alive = new();
    static long created;

    public static void Add(string name)
    {
        System.Threading.Interlocked.Increment(ref created);
        Alive.AddOrUpdate(name, 1, (_, n) => n + 1);
    }

    public static void Remove(string name) => Alive.AddOrUpdate(name, -1, (_, n) => n - 1);

    public static string Report()
    {
        var alive = Alive.Where(a => a.Value != 0).OrderBy(a => a.Key).ToList();
        return $"{alive.Sum(a => a.Value)} alive of {created} created ({string.Join(", ", alive.Select(a => $"{a.Key} {a.Value}"))})";
    }
}
