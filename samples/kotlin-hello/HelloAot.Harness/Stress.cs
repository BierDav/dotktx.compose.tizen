using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

/// <summary>
/// The .NET of this process and the .NET inside libkotlinhello.so under load at the same time: both collect garbage
/// while threads run managed code on both sides and cross the boundary, and both catch null dereferences. They share
/// the signals for that (SIGSEGV, and the one that suspends threads). With library: false it is the control, the same
/// load on this process's .NET alone. Also compiled into samples/AotProbe.
/// </summary>
sealed class Stress
{
    private readonly TimeSpan _length;
    private readonly bool _library;
    private readonly Stopwatch _time = new();
    private int _hostCollections, _libraryCollections;
    private long _crossings, _nulls;
    private volatile bool _stop;
    private volatile string? _failure;

    public Stress(int seconds, bool library) => (_length, _library) = (TimeSpan.FromSeconds(seconds), library);

    /// <summary>What went wrong, or null.</summary>
    public string? Failure => _failure;
    public int Seconds => (int)_time.Elapsed.TotalSeconds;

    public string Status =>
        $"{Seconds} of {_length.TotalSeconds:0} s, GC here {Volatile.Read(ref _hostCollections)}, " +
        (_library ? $"GC in library {Volatile.Read(ref _libraryCollections)}, calls {Interlocked.Read(ref _crossings)}, " : "") +
        $"null dereferences {Interlocked.Read(ref _nulls)}{(_failure == null ? "" : ", FAILED: " + _failure)}";

    /// <summary>Blocks until the time is over or something failed. <paramref name="everySecond"/> can show the status.</summary>
    public void Run(Action? everySecond = null)
    {
        var shown = 0;
        _time.Start();
        var threads = new List<Thread>
        {
            // Never leaves managed code, so a collection has to interrupt it with the signal.
            Start(() => { long x = 0; while (!_stop) x = x * 31 + 7; GC.KeepAlive(x); }),
            Start(() =>
            {
                var keep = new List<byte[]>();
                for (var i = 0; !_stop; i++)
                {
                    for (var j = 0; j < 50; j++) keep.Add(new byte[2000]);
                    if (i % 8 == 7) keep.Clear();
                    GC.Collect(i % 3);
                    Interlocked.Increment(ref _hostCollections);
                    Thread.Sleep(1);
                }
            }),
            Start(() =>
            {
                while (!_stop)
                {
                    if (_library && Lib.hello_null_deref() != 1) throw new InvalidOperationException("null dereference not caught in the library");
                    if (!HostNullDeref()) throw new InvalidOperationException("null dereference not caught here");
                    Interlocked.Increment(ref _nulls);
                }
            }),
        };
        if (_library)
        {
            threads.Add(Start(CollectInLibrary));
            threads.Add(Start(Cross));
        }
        while (_time.Elapsed < _length && _failure == null)
        {
            Thread.Sleep(20);
            if (Seconds == shown) continue;
            shown = Seconds;
            everySecond?.Invoke();
        }
        _stop = true;
        foreach (var t in threads) t.Join();
        _time.Stop();
        if (_failure == null && (_hostCollections == 0 || _nulls == 0 || _library && (_libraryCollections == 0 || _crossings == 0))) _failure = "one of the threads did nothing";
    }

    // hello_gc starts two threads of its own that never leave the library's managed code.
    private void CollectInLibrary()
    {
        while (!_stop)
        {
            var n = Lib.hello_gc(10);
            if (n < 10) throw new InvalidOperationException($"hello_gc returned {n}");
            Interlocked.Add(ref _libraryCollections, n);
        }
    }

    // Library -> host -> library, with floats, while either side may be collecting.
    private unsafe void Cross()
    {
        while (!_stop)
        {
            // See Program.cs for the arithmetic.
            var mix = Lib.hello_mix(1.5f, 2.25, 3, 0.5f, &Lib.Callback);
            if (Math.Abs(mix - (20.0625 + MathF.Sin(1.5f))) > 1e-5) throw new InvalidOperationException($"hello_mix returned {mix}");
            Interlocked.Increment(ref _crossings);
        }
    }

    private Thread Start(Action body)
    {
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { _failure ??= $"{e.GetType().Name}: {e.Message}"; }
        }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool HostNullDeref()
    {
        try { return ((string)null!).Length < 0; }
        catch (NullReferenceException) { return true; }
    }
}
