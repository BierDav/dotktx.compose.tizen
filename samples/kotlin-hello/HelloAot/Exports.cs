using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using hello;
using static HelloAot.Boundary;

namespace HelloAot;

/// <summary>
/// The C ABI. Strings are UTF-8. Text getters copy into the caller's buffer and return the full length
/// (without the terminator), or -1. Nothing may throw across the boundary: failures return -1 and leave
/// their text in <c>hello_last_error</c>. All calls belong on one thread, as with HelloCounter itself.
/// </summary>
static unsafe class Exports
{
    static ListHost? host;
    static HelloCounter? app;

    [UnmanagedCallersOnly(EntryPoint = "hello_init", CallConvs = [typeof(CallConvCdecl)])]
    public static int Init(byte* runtime)
    {
        var name = Text(runtime);
        return Guard(() =>
        {
            host = new ListHost();
            app = new HelloCounter(host, name);
            app.start();
            return host.Labels.Count;
        });
    }

    /// <summary>1 if the key was used, 0 if not.</summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_key", CallConvs = [typeof(CallConvCdecl)])]
    public static int Key(byte* key)
    {
        var name = Text(key);
        return Guard(() => app!.onKey(name) ? 1 : 0);
    }

    /// <summary>Runs pending work; returns how many frames have been produced so far.</summary>
    [UnmanagedCallersOnly(EntryPoint = "hello_frame", CallConvs = [typeof(CallConvCdecl)])]
    public static int Frame() => Guard(() => { app!.pump(); return (int)app.frameCount(); });

    [UnmanagedCallersOnly(EntryPoint = "hello_count", CallConvs = [typeof(CallConvCdecl)])]
    public static int Count() => app!.currentCount();

    [UnmanagedCallersOnly(EntryPoint = "hello_labels", CallConvs = [typeof(CallConvCdecl)])]
    public static int Labels() => host!.Labels.Count;

    [UnmanagedCallersOnly(EntryPoint = "hello_labels_created", CallConvs = [typeof(CallConvCdecl)])]
    public static int LabelsCreated() => host!.Created;

    [UnmanagedCallersOnly(EntryPoint = "hello_label", CallConvs = [typeof(CallConvCdecl)])]
    public static int Label(int index, byte* buffer, int capacity) =>
        (uint)index < (uint)host!.Labels.Count ? Copy(host.Labels[index].Text, buffer, capacity) : -1;

    [UnmanagedCallersOnly(EntryPoint = "hello_dispose", CallConvs = [typeof(CallConvCdecl)])]
    public static int Dispose() => Guard(() => { app!.dispose(); return host!.Labels.Count; });

    [UnmanagedCallersOnly(EntryPoint = "hello_probes", CallConvs = [typeof(CallConvCdecl)])]
    public static int Probes() => Guard(() => AotProbesKt.probeCount());

    [UnmanagedCallersOnly(EntryPoint = "hello_probe", CallConvs = [typeof(CallConvCdecl)])]
    public static int Probe(int index, byte* buffer, int capacity)
    {
        try { return Copy($"{AotProbesKt.probeName(index)}: {AotProbesKt.runProbe(index)}", buffer, capacity); }
        catch (Exception e) { LastErrorText = e.ToString(); return -1; }
    }
}

sealed class HostLabel { public string Text = ""; }

/// <summary>Keeps the labels as text; the process that loads the library reads them after each call.</summary>
sealed class ListHost : LabelHost
{
    public readonly List<HostLabel> Labels = new();
    public int Created;
    public object createLabel() { Created++; return new HostLabel(); }
    public void setText(object label, string text) => ((HostLabel)label).Text = text;
    public void insert(int index, object label) => Labels.Insert(index, (HostLabel)label);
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
