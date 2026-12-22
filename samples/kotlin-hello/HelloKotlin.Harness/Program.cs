using System.Runtime.InteropServices;
using hello;

var runtime = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}";
Console.WriteLine($"harness on {runtime}");
var host = new ListHost();
var app = new HelloCounter(host, runtime);
app.start();
var failures = 0;

void Expect(string step, params string[] expected)
{
    var actual = host.Labels.Select(l => l.Text).ToArray();
    Console.WriteLine($"[{step}] count={app.currentCount()} frames={app.frameCount()}");
    foreach (var t in actual) Console.WriteLine($"    {t}");
    var want = expected.Append($"runtime: {runtime}").ToArray();
    if (!actual.SequenceEqual(want))
    {
        failures++;
        Console.WriteLine($"    FAIL: expected [{string.Join(" | ", want)}]");
    }
}

const string Title = "Hello from Kotlin on .NET (DotKt + Compose runtime)";
const string Help = "Up/Right +1, Down/Left -1, OK resets";
Expect("start", Title, "count = 0", "even", Help);
var created = host.Created;
foreach (var k in new[] { "Up", "Up", "Right" }) app.onKey(k);
Expect("after 3x up", Title, "count = 3", "odd", Help);
if (host.Created != created) { failures++; Console.WriteLine("    FAIL: labels were recreated instead of updated"); }
foreach (var k in new[] { "Down", "Down", "Left", "Left", "Down" }) app.onKey(k);
Expect("after 5x down", Title, "count = -2", "even", "below zero", Help);
Console.WriteLine($"unknown key handled: {app.onKey("XF86Back")}");
app.onKey("Return");
Expect("after OK", Title, "count = 0", "even", Help);
app.dispose();
Console.WriteLine($"disposed, labels left: {host.Labels.Count}");
// The same probes run in the NativeAOT library (../HelloAot); the file is what it is compared with.
var probes = Enumerable.Range(0, AotProbesKt.probeCount()).Select(i => $"{AotProbesKt.probeName(i)}: {AotProbesKt.runProbe(i)}").ToArray();
foreach (var p in probes)
{
    Console.WriteLine($"probe {p}");
    if (p.Contains("THROWN")) failures++;
}
if (args.Length > 0) File.WriteAllLines(args[0], probes);
Console.WriteLine(failures == 0 ? "OK" : $"FAILED ({failures})");
return failures == 0 ? 0 : 1;

sealed class Label { public string Text = ""; }

sealed class ListHost : LabelHost
{
    public readonly List<Label> Labels = new();
    public int Created;
    public object createLabel() { Created++; return new Label(); }
    public void setText(object label, string text) => ((Label)label).Text = text;
    public void insert(int index, object label) => Labels.Insert(index, (Label)label);
    public void remove(int index, int count) => Labels.RemoveRange(index, count);
    public void move(int from, int to, int count)
    {
        var dest = from > to ? to : to - count;
        var moved = Labels.GetRange(from, count);
        Labels.RemoveRange(from, count);
        Labels.InsertRange(dest, moved);
    }
    public void clear() => Labels.Clear();
}
