using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;

// The scene's player commands against PlayerService with its fake backend. CI runs it on x86-64 and on Tizen 9.0's own
// armel .NET 6. The parts are independent and run at the same time.
var failures = 0;
void Check(string part, string what, bool ok, string details = "")
{
    if (!ok) Interlocked.Increment(ref failures);
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {part}: {what}{(ok ? "" : "  " + details)}");
}

const string Url = "https://example.org/master.m3u8";

var parts = new Dictionary<string, Action<Session>>
{
    ["basics"] = t =>
    {
        t.Do(PlayerCommandType.Play); // nothing is open: nothing happens
        t.Bridge.Execute(new PlayerCommand(PlayerCommandType.SetVolume, null, 0, 0, -1, 0.5f, false));
        t.Bridge.Execute(new PlayerCommand(PlayerCommandType.SetRate, null, 0, 0, -1, 1.5f, false));
        t.Open(1, Url, 60_000, headers: "cookie: a=b; c=d\nUser-Agent: Quay: TV");
        t.Expect("opens and plays from the start position", s => s is { RequestId: 1, Phase: ScenePlayerPhase.Ready, PlayWhenReady: true, PositionMs: >= 60_000 });
        t.Check("no ready state before the start position", t.States.Where(s => s.Phase == ScenePlayerPhase.Ready).All(s => s.PositionMs >= 60_000));
        t.Expect("volume and rate given before apply", s => s is { Volume: 0.5f, Rate: 1.5f });
        t.Check("headers", t.Backends[0].Headers is { Count: 2 } h && h["Cookie"] == "a=b; c=d" && h["user-agent"] == "Quay: TV");
        t.Check("tracks arrive", t.Last.AudioTracks.Select(a => a.Language).SequenceEqual(new[] { "en", "de" }) && t.Last.SelectedSubtitle == -1);
        t.Check("duration, size and buffered range", t.Last is { DurationMs: 120_000, VideoWidth: 3840, VideoHeight: 2160, IsLive: false } && t.Last.BufferedEndMs > t.Last.PositionMs);
        var before = t.Last.PositionMs;
        t.Expect("the position advances", s => s.PositionMs > before);
        t.Do(PlayerCommandType.SelectAudio, track: 1);
        t.Do(PlayerCommandType.SelectSubtitle, track: 0);
        t.Expect("selects tracks and shows the cue", s => s is { SelectedAudio: 1, SelectedSubtitle: 0, Cue: "[en] Hello\nfrom the fake player" });
        t.Expect("the cue goes when its time is over", s => s.Cue == null);
        t.Do(PlayerCommandType.Pause);
        t.Check("pauses", !t.Last.PlayWhenReady && t.Last.CommandId == t.CommandId);
        t.Do(PlayerCommandType.Seek, 90_000);
        t.Check("is buffering at the target while it seeks", t.Last is { PositionMs: 90_000, Buffering: true } && t.Last.SeekId < t.CommandId);
        t.Expect("seeks", s => s is { PositionMs: 90_000, Buffering: false } && s.SeekId == t.CommandId);
        t.Backends[0].SeekDelay = TimeSpan.FromMilliseconds(300);
        for (var i = 0; i < 3; i++)
        {
            t.Do(PlayerCommandType.Seek, 70_000);
            Thread.Sleep(40);
        }
        t.Expect("seeks there once, however often it is asked", s => s is { PositionMs: 70_000, Buffering: false } && s.SeekId == t.CommandId);
        t.Check("one seek", t.Backends[0].Calls.Count(c => c == "seek 70000") == 1);
    },
    ["several streams"] = t =>
    {
        t.Open(1, Url);
        t.Expect("opens", s => s is { RequestId: 1, Phase: ScenePlayerPhase.Ready });
        t.Open(2, Url);
        t.Expect("another stream replaces the first", s => s is { RequestId: 2, Phase: ScenePlayerPhase.Ready });
        t.Check("the first is released", t.Backends[0].Calls[^1] == "dispose");
        t.Backends[0].RaiseFailed(MediaErrorKind.Network, "late news of the first stream");
        t.Check("the first stream is silent now", t.Last is { RequestId: 2, Error: null });
        t.Bridge.Execute(new PlayerCommand(PlayerCommandType.Pause, null, 0, 1, -1, 0, false, 9));
        t.Bridge.Execute(new PlayerCommand(PlayerCommandType.Close, null, 0, 1, -1, 0, false, 10));
        Thread.Sleep(50);
        t.Check("commands for the first stream do nothing", t.Last is { RequestId: 2, PlayWhenReady: true } && t.Backends[1].Calls[^1] != "dispose");
        t.Bridge.Execute(new PlayerCommand(PlayerCommandType.Pause, null, 0, 0, -1, 0, false));
        t.Check("a version 1 scene's command reaches the open one", !t.Last.PlayWhenReady);
        t.Do(PlayerCommandType.Close);
        var count = t.States.Length;
        Thread.Sleep(600);
        t.Check("nothing arrives after close", t.States.Length == count);
    },
    ["errors"] = t =>
    {
        t.Open(1, Url);
        t.Expect("opens", s => s.Phase == ScenePlayerPhase.Ready);
        t.Backends[0].RaiseFailed(MediaErrorKind.Network, "no network");
        t.Check("a failure arrives", t.Last is { Phase: ScenePlayerPhase.Failed, Error: "no network", ErrorKind: SceneErrorKind.Network, PlayWhenReady: false });
        t.Do(PlayerCommandType.ClearError);
        t.Check("clears the error", t.Last is { Phase: ScenePlayerPhase.Idle, Error: null, ErrorKind: SceneErrorKind.None });
        t.Open(2, null);
        t.Expect("no URL fails instead of throwing", s => s is { RequestId: 2, Phase: ScenePlayerPhase.Failed, Error: not null, ErrorKind: SceneErrorKind.Source });
        t.Open(3, Url, headers: "Authorization: Bearer x");
        t.Expect("a header the TV cannot send fails", s => s is { RequestId: 3, Phase: ScenePlayerPhase.Failed } && s.Error!.Contains("Authorization"));
        t.Open(4, Url + "?error=codec");
        t.Expect("a codec the TV lacks", s => s is { RequestId: 4, Phase: ScenePlayerPhase.Failed, ErrorKind: SceneErrorKind.Codec });
        t.Open(5, Url + "?noRate");
        t.Expect("opens", s => s is { RequestId: 5, Phase: ScenePlayerPhase.Ready });
        t.Do(PlayerCommandType.SetRate, value: 2);
        t.Check("a refused speed is a warning, not a failure", t.Last is { Phase: ScenePlayerPhase.Ready, Rate: 1 } && t.Last.CommandId == t.CommandId && t.Warnings.Any(w => w.Contains("speed")));
    },
    ["stall"] = t => Stall(t, "stall"),
    ["stall without an event"] = t => Stall(t, "silentStall"),
    ["end"] = t =>
    {
        t.Open(1, Url + "?duration=1000");
        t.Expect("ends", s => s is { Phase: ScenePlayerPhase.Ended, PlayWhenReady: false, PositionMs: 1000 });
        t.Do(PlayerCommandType.Seek, 200);
        t.Do(PlayerCommandType.Play);
        t.Check("a seek takes it back", t.Last is { Phase: ScenePlayerPhase.Ready, PlayWhenReady: true });
        t.Backends[0].RaiseCompleted(); // late: the seek still runs
        t.Check("a late end does nothing", t.Last.Phase == ScenePlayerPhase.Ready);
        t.Expect("and it plays to the end again", s => s.Phase == ScenePlayerPhase.Ended);
    },
    ["live"] = t =>
    {
        t.Open(1, Url + "?live=30000");
        t.Expect("a live stream has a window that grows", s => s is { IsLive: true, DurationMs: 0, SeekableStartMs: 0, SeekableEndMs: > 31_000 });
        t.Do(PlayerCommandType.Seek, 20_000);
        t.Expect("seeks in it", s => s.SeekId == t.CommandId && s.PositionMs is >= 20_000 and < 25_000);
    },
    ["while opening"] = t =>
    {
        t.Open(1, Url, 5_000, play: false);
        t.Do(PlayerCommandType.Seek, 40_000);
        t.Do(PlayerCommandType.Play);
        t.Expect("a seek and a play given while it opens count", s => s is { Phase: ScenePlayerPhase.Ready, PlayWhenReady: true, PositionMs: >= 40_000 } && s.SeekId == t.CommandId - 1);
        t.Check("it never went to the start position", !t.Backends[0].Calls.Contains("seek 5000"));
        t.Expect("it plays", s => s.PositionMs > 40_300);
    },
    ["many commands"] = t =>
    {
        t.Open(1, Url);
        t.Expect("opens", s => s.Phase == ScenePlayerPhase.Ready);
        for (var i = 1; i <= 200; i++)
        {
            t.Do(PlayerCommandType.Seek, i * 100);
            if (i % 10 == 0) Thread.Sleep(7);
        }
        t.Do(PlayerCommandType.Pause);
        t.Expect("the last seek wins", s => s is { PositionMs: 20_000, Buffering: false, PlayWhenReady: false } && s.SeekId == t.CommandId - 1);
        t.Check("the others were left out", t.Backends[0].Calls.Count(c => c.StartsWith("seek")) < 60);
        // Position ticks, commands and the backend's events come from three threads.
        for (var i = 0; i < 300; i++) t.Do(i % 2 == 0 ? PlayerCommandType.Play : PlayerCommandType.Pause);
        Thread.Sleep(100);
        t.Check("the last state is the last command's", t.Last is { PlayWhenReady: false } && t.Last.CommandId == t.CommandId);
        t.Check("states came in order", t.States.Zip(t.States.Skip(1)).All(p => p.Second.CommandId >= p.First.CommandId));
    },
};

void Stall(Session t, string kind)
{
    t.Open(1, $"{Url}?{kind}=500");
    t.Expect("plays", s => s is { Phase: ScenePlayerPhase.Ready, Buffering: false, PositionMs: > 0 });
    t.Expect("stalls", s => s is { Buffering: true, PlayWhenReady: true });
    t.Expect("and goes on", s => s is { Buffering: false, PositionMs: > 700 });
}

// The rectangle the picture takes on the plane, which stretches what it gets.
Check("placement", "letterbox", PlayerService.Picture(0, 0, 1920, 1080, 3840, 1600, false) == (0, 140, 1920, 800));
Check("placement", "pillarbox", PlayerService.Picture(100, 50, 800, 400, 1440, 1080, false) == (233, 50, 533, 400));
Check("placement", "crop", PlayerService.Picture(0, 0, 1920, 1080, 3840, 1600, true) == (-336, 0, 2592, 1080));
Check("placement", "same shape", PlayerService.Picture(10, 20, 1280, 720, 3840, 2160, true) == (10, 20, 1280, 720));
Check("placement", "size unknown", PlayerService.Picture(1, 2, 3, 4, 0, 0, false) == (1, 2, 3, 4));

var threads = parts.Select(part => new Thread(() =>
{
    using var session = new Session((what, ok, details) => Check(part.Key, what, ok, details));
    try { part.Value(session); }
    catch (Exception e) { Check(part.Key, "no exception", false, e.ToString()); }
})).ToList();
threads.ForEach(t => t.Start());
threads.ForEach(t => t.Join());

Console.WriteLine(failures == 0 ? "player bridge test passed" : $"{failures} checks failed");
return failures == 0 ? 0 : 1;

internal sealed class Session : IDisposable
{
    private readonly Action<string, bool, string> _check;
    private readonly List<ScenePlayerState> _states = new();
    private int _requestId;

    // Slower under QEMU.
    private static readonly int Patience = Environment.GetEnvironmentVariable("TEST_PATIENCE_MS") is { } ms ? int.Parse(ms) : 5000;

    public Session(Action<string, bool, string> check)
    {
        _check = check;
        Bridge = new PlayerBridge(() => { var b = new FakeMediaBackend(); Backends.Add(b); return b; }, w => { lock (Warnings) Warnings.Add(w); });
        Bridge.StateChanged += s => { lock (_states) _states.Add(s); };
    }

    public PlayerBridge Bridge { get; }
    public List<FakeMediaBackend> Backends { get; } = new();
    public List<string> Warnings { get; } = new();
    public long CommandId { get; private set; }
    public ScenePlayerState[] States { get { lock (_states) return _states.ToArray(); } }
    public ScenePlayerState Last { get { lock (_states) return _states[^1]; } }

    public void Open(int id, string? url, long position = 0, bool play = true, string? headers = null)
    {
        (_requestId, CommandId) = (id, 1);
        Bridge.Execute(new PlayerCommand(PlayerCommandType.Open, url, position, id, -1, 0, play, 1, headers));
    }

    public void Do(PlayerCommandType type, long position = 0, int track = -1, float value = 0) =>
        Bridge.Execute(new PlayerCommand(type, null, position, _requestId, track, value, false, ++CommandId));

    public void Check(string what, bool ok) => _check(what, ok, ok ? "" : States.LastOrDefault()?.ToString() ?? "no state");

    /// <summary>Waits for a state like that, from the newest one on.</summary>
    public void Expect(string what, Func<ScenePlayerState, bool> ok)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < Patience)
        {
            if (States.LastOrDefault() is { } s && ok(s))
            {
                _check(what, true, "");
                return;
            }
            Thread.Sleep(5);
        }
        Check(what, false);
    }

    public void Dispose() => Bridge.Dispose();
}
