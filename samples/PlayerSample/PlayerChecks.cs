using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DotKtX.Compose.Tizen.Player;

namespace QuayPlayerSample;

/// <summary>
/// What only a TV can tell about its player (docs/player.md, "What only the TV can answer"), one line of the report each.
/// No TizenFX in here: tests/PlayerPageTest runs it on a PC against the fake backend, which shows that the checks end,
/// not what a TV answers.
/// </summary>
internal sealed class PlayerChecks
{
    private readonly Func<Task<IMediaBackend>> _backend;
    private readonly MediaServer _server;
    private readonly Report _report;

    public PlayerChecks(Func<Task<IMediaBackend>> backend, MediaServer server, Report report) => (_backend, _server, _report) = (backend, server, report);

    /// <summary>A player with what it reported, by the clock.</summary>
    internal sealed class Playback : IDisposable
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<string> _events = new();

        public Playback(IMediaBackend backend)
        {
            Backend = backend;
            backend.BufferingChanged += b => Note(b ? "buffering" : "buffered");
            backend.Completed += () => Note("completed");
            backend.Failed += (kind, message) => Note($"failed {kind}: {message}");
            backend.CueChanged += (text, duration) => { if (!string.IsNullOrEmpty(text)) lock (_events) Cues.Add((text, duration, Player!.Snapshot.PositionMs)); };
            Player = new PlayerService(backend);
            Player.Warning += w => Note("warning: " + w);
        }

        public IMediaBackend Backend { get; }
        public PlayerService Player { get; }
        public PlayerSnapshot Now => Player.Snapshot;
        public long ClockMs => _clock.ElapsedMilliseconds;
        public List<(string Text, long DurationMs, long PositionMs)> Cues { get; } = new();

        private void Note(string what) { lock (_events) _events.Add($"{ClockMs} {what}"); }

        /// <summary>The events since the last call, "1234 buffering, 1300 buffered".</summary>
        public string Events()
        {
            lock (_events)
            {
                var text = _events.Count == 0 ? "no events" : string.Join(", ", _events.TakeLast(8));
                _events.Clear();
                return text;
            }
        }

        public async Task<bool> Until(Func<PlayerSnapshot, bool> reached, int ms)
        {
            for (var end = ClockMs + ms; !reached(Now); await Task.Delay(20).ConfigureAwait(false))
                if (ClockMs > end) return false;
            return true;
        }

        /// <summary>How fast the position runs, over <paramref name="ms"/>.</summary>
        public async Task<double> Speed(int ms)
        {
            var (at, position) = (ClockMs, Backend.PositionMs);
            await Task.Delay(ms).ConfigureAwait(false);
            return (Backend.PositionMs - position) / (double)(ClockMs - at);
        }

        public void Dispose() => Player.Dispose();
    }

    public async Task<Playback> Open(string url, long startMs = 0, bool play = true, Dictionary<string, string>? headers = null, float volume = 1)
    {
        var playback = new Playback(await _backend().ConfigureAwait(false));
        if (volume != 1) playback.Player.SetVolume(volume);
        playback.Player.Open(url, startMs, play, headers);
        await playback.Until(s => s.Phase is PlayerPhase.Ready or PlayerPhase.Failed, 20_000).ConfigureAwait(false);
        return playback;
    }

    private static string State(PlayerSnapshot s) => s.Phase == PlayerPhase.Failed ? $"FAILED {s.ErrorKind}: {s.Error}" : $"{s.Phase} at {Seconds(s.PositionMs)}";
    private static string Seconds(long ms) => FormattableString.Invariant($"{ms / 1000.0:0.0##} s");
    private static string Times(double speed) => FormattableString.Invariant($"{speed:0.00}x");
    private static Verdict Is(bool good) => good ? Verdict.Good : Verdict.Bad;

    private string Segments(string rendition) =>
        string.Join(" ", _server.Requests.Where(r => r.File.Contains(rendition) && MediaServer.SegmentNumber(r.File) >= 0).Select(r => MediaServer.SegmentNumber(r.File)).Distinct());

    private async Task Check(string name, Func<Task> check)
    {
        if (!_report.Begin(name)) return;
        _server.Forget();
        try
        {
            var run = check();
            if (await Task.WhenAny(run, Task.Delay(60_000)).ConfigureAwait(false) != run) _report.Add(name, "did not end within 60 s", Verdict.Bad);
            else await run.ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _report.Add(name, $"{e.GetType().Name}: {e.Message}", Verdict.Bad);
        }
        _report.End();
    }

    /// <summary>The checks, each on its own. On a TV they run one after the other, in about three minutes.</summary>
    /// <param name="network">streams from outside: name and URL</param>
    public IReadOnlyList<Func<Task>> All(IEnumerable<(string Name, string Url)> network)
    {
        var checks = new List<(string Name, Func<Task> Run)>
        {
            ("H.264, AAC", () => Codec("H.264, AAC", "h264")),
            ("HEVC, AC-3 5.1", () => Codec("HEVC, AC-3 5.1", "ac3")),
            ("HEVC, E-AC-3 5.1", () => Codec("HEVC, E-AC-3 5.1", "eac3")),
            ("Quay's HLS", Film),
            ("Start at 31.3 s", StartPosition),
            ("Speed", Speeds),
            ("Stall", Stall),
            ("End", End),
            ("Headers", Headers),
            ("Still being made", Live),
            ("Broken streams", Errors),
            ("Two players", TwoPlayers),
        };
        foreach (var (name, url) in network)
        {
            checks.Add((name, async () =>
            {
                using var p = await Open(url);
                await Describe(name, p);
            }));
        }
        return checks.Select(c => (Func<Task>)(() => Check(c.Name, c.Run))).ToList();
    }

    private async Task Codec(string name, string stream)
    {
        using var p = await Open(_server.Url("plain", stream));
        await Describe(name, p);
    }

    private async Task Describe(string name, Playback p)
    {
        var (ready, s) = (p.ClockMs, p.Now);
        if (s.Phase != PlayerPhase.Ready)
        {
            _report.Add(name, State(s), Verdict.Bad);
            return;
        }
        var moved = await p.Until(n => n.PositionMs > s.PositionMs, 8000);
        var first = p.ClockMs;
        var speed = await p.Speed(2000);
        _report.Add(name, $"ready after {ready} ms, moves after {first} ms at {Times(speed)}, {Seconds(p.Now.DurationMs)}, {p.Now.VideoWidth}x{p.Now.VideoHeight}; {p.Events()}",
            Is(moved && speed is > 0.8 and < 1.2));
    }

    private async Task Film()
    {
        using var p = await Open(_server.Url("plain", "film"));
        await Describe("Quay's HLS", p);
        if (p.Now.Phase != PlayerPhase.Ready) return;

        static string Languages(IReadOnlyList<TrackInfo> tracks) => $"{tracks.Count}: {string.Join(", ", tracks.Select(t => t.Language ?? "?"))}";
        _report.Add("Audio tracks (eng, deu)", $"{Languages(p.Now.AudioTracks)}, selected {p.Now.SelectedAudio}", Is(p.Now.AudioTracks.Count == 2));
        _report.Add("Subtitle tracks (eng, deu)", Languages(p.Now.SubtitleTracks) +
            $"; .vtt loaded: {_server.Requests.Any(r => r.File.EndsWith(".vtt"))}", Is(p.Now.SubtitleTracks.Count == 2));
        _report.Add("Loads ahead", $"at {Seconds(p.Now.PositionMs)}: video segments {Segments("main")}; the player says {Seconds(p.Now.Buffered.StartMs)} to {Seconds(p.Now.Buffered.EndMs)}");

        if (p.Now.AudioTracks.Count > 1)
        {
            p.Player.SelectAudioTrack(1);
            await Task.Delay(500);
            var speed = await p.Speed(3000);
            _report.Add("Second audio track", $"selected {p.Now.SelectedAudio}, its segments {Segments("audio-1")}, runs at {Times(speed)}; {p.Events()}",
                Is(p.Now.SelectedAudio == 1 && Segments("audio-1") != "" && speed > 0.6));
        }

        for (var track = 0; track < p.Now.SubtitleTracks.Count; track++)
        {
            lock (p.Cues) p.Cues.Clear();
            p.Player.SelectSubtitleTrack(track);
            await Task.Delay(5000);
            var cues = p.Cues.ToArray();
            _report.Add($"Subtitles {track}", cues.Length == 0 ? $"no cue in 5 s; {p.Events()}" :
                $"{cues.Length} cues in 5 s, \"{cues[^1].Text}\" for {cues[^1].DurationMs} ms at {Seconds(cues[^1].PositionMs)}", Is(cues.Length > 0));
        }
        p.Player.SelectSubtitleTrack(-1);

        foreach (var (seek, to) in new[] { (1, 47_300L), (2, 5_700L) })
        {
            var at = p.ClockMs;
            p.Player.SeekTo(to, command: seek);
            var landed = await p.Until(s => s.SeekId == seek, 15_000);
            var (took, position) = (p.ClockMs - at, p.Backend.PositionMs);
            var goesOn = await p.Until(s => s.PositionMs > position + 300, 8000);
            _report.Add($"Seek to {Seconds(to)}", $"stands at {Seconds(position)} after {took} ms, goes on after {p.ClockMs - at} ms; {p.Events()}",
                Is(landed && goesOn && Math.Abs(position - to) < 500));
        }
    }

    private async Task StartPosition()
    {
        using var p = await Open(_server.Url("plain", "film"), startMs: 31_300, play: false);
        var (ready, position) = (p.ClockMs, p.Backend.PositionMs);
        _report.Add("Start at 31.3 s", $"{State(p.Now)}, really {Seconds(position)}, after {ready} ms, video segments {Segments("main")}; {p.Events()}",
            Is(p.Now.Phase == PlayerPhase.Ready && Math.Abs(position - 31_300) < 500));
        p.Player.Play();
        var speed = await p.Speed(3000);
        _report.Add("and plays from there", $"{State(p.Now)}, {Times(speed)}", Is(p.Backend.PositionMs is > 32_000 and < 36_000));
    }

    private async Task Speeds()
    {
        using var p = await Open(_server.Url("plain", "film"));
        await p.Until(s => s.PositionMs > 500, 8000);
        foreach (var rate in new[] { 0.5f, 1.25f, 1.5f, 2f, 1f })
        {
            p.Events();
            p.Player.SetRate(rate);
            await Task.Delay(500);
            var speed = await p.Speed(2500);
            _report.Add("Speed " + Times(rate), $"runs at {Times(speed)}; {p.Events()}", Is(Math.Abs(speed - rate) < 0.15));
        }
    }

    private async Task Stall()
    {
        // The segment at 18 s comes 6 s after it was asked for.
        using var p = await Open(_server.Url("stall", "film"), startMs: 12_000);
        var opened = p.ClockMs;
        p.Events();
        var stalled = await p.Until(s => s.Buffering, 16_000);
        var at = p.Now.PositionMs;
        var goesOn = await p.Until(s => !s.Buffering && s.PositionMs > 19_000, 16_000);
        _report.Add("Stall", $"open {opened} ms; " + (stalled ? $"seen at {Seconds(at)}" : "never stood still") + $", {State(p.Now)}; {p.Events()}", Is(goesOn));
    }

    private async Task End()
    {
        using var p = await Open(_server.Url("plain", "h264"), startMs: 11_000);
        var ended = await p.Until(s => s.Phase == PlayerPhase.Ended, 12_000);
        _report.Add("End", $"{State(p.Now)} of {Seconds(p.Now.DurationMs)}; {p.Events()}", Is(ended));
        if (!ended) return;
        p.Player.SeekTo(2_000, command: 1);
        p.Player.Play();
        var again = await p.Until(s => s.Phase == PlayerPhase.Ready && s.PositionMs is > 2_500 and < 8_000, 10_000);
        _report.Add("Back from the end", $"{State(p.Now)}; {p.Events()}", Is(again));
    }

    private async Task Headers()
    {
        using var p = await Open(_server.Url("plain", "film"), headers: new() { ["Cookie"] = "token=abc", ["User-Agent"] = "QuayTest/1" });
        await p.Until(s => s.PositionMs > 500, 8000);
        var requests = _server.Requests;
        string With(Func<Request, bool> has) => $"{requests.Count(has)} of {requests.Count}";
        _report.Add("Headers", $"{State(p.Now)}; Cookie in {With(r => r.Cookie == "token=abc")} requests, User-Agent in {With(r => r.UserAgent == "QuayTest/1")}",
            Is(requests.Count > 0 && requests.All(r => r.Cookie == "token=abc" && r.UserAgent == "QuayTest/1")));
        p.Dispose();
        _server.Forget();
        using var plain = await Open(_server.Url("plain", "h264"));
        _report.Add("Its own User-Agent", _server.Requests.FirstOrDefault()?.UserAgent ?? "none");
    }

    private async Task Live()
    {
        // 24 s are there, and 6 more every 6 s.
        using var p = await Open(_server.Url("live", "film"));
        var s = p.Now;
        _report.Add("Still being made", $"{State(s)} after {p.ClockMs} ms, duration {Seconds(s.DurationMs)}, {(s.IsLive ? "live" : "not live")}, video segments {Segments("main")}; {p.Events()}",
            Is(s.Phase == PlayerPhase.Ready));
        if (s.Phase != PlayerPhase.Ready) return;
        p.Player.SeekTo(3_000, command: 1);
        var landed = await p.Until(n => n.SeekId == 1 || n.Phase == PlayerPhase.Failed, 10_000);
        var speed = await p.Speed(3000);
        _report.Add("and seeks to 3 s", $"{(landed ? "landed" : "did not land")}, {State(p.Now)}, {Times(speed)}; {p.Events()}", Is(landed && p.Backend.PositionMs is > 3_000 and < 9_000));
        await Task.Delay(6000);
        _report.Add("and grows", $"duration {Seconds(p.Backend.DurationMs)}, {State(p.Now)}, main.m3u8 read {_server.Requests.Count(r => r.File == "main.m3u8")} times");
    }

    private async Task Errors()
    {
        foreach (var (name, url) in new[]
                 {
                     ("No such stream", $"{_server.Address}/plain/none/master.m3u8"),
                     ("No server", "http://127.0.0.1:9/plain/film/master.m3u8"),
                 })
        {
            using var p = await Open(url);
            _report.Add(name, $"{State(p.Now)} after {p.ClockMs} ms; {p.Events()}", Is(p.Now.Phase == PlayerPhase.Failed));
        }
        using var broken = await Open(_server.Url("break", "film"), startMs: 14_000);
        await broken.Until(s => s.Phase is PlayerPhase.Failed or PlayerPhase.Ended, 20_000);
        _report.Add("Breaks at 18 s", $"{State(broken.Now)} after {broken.ClockMs} ms; {broken.Events()}", Is(broken.Now.Phase == PlayerPhase.Failed));
    }

    private async Task TwoPlayers()
    {
        // Quay's start screen plays muted previews; at most one at a time, but while another closes.
        using var first = await Open(_server.Url("plain", "film"));
        using var second = await Open(_server.Url("plain", "h264"), volume: 0);
        var speeds = await Task.WhenAll(first.Speed(3000), second.Speed(3000));
        _report.Add("Two players", $"first {State(first.Now)} {Times(speeds[0])} ({first.Events()}); second {State(second.Now)} {Times(speeds[1])} ({second.Events()})",
            Is(speeds.All(s => s > 0.8)));
    }
}
