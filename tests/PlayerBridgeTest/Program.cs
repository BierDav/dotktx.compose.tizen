using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;

// The scene's player commands against PlayerService with its fake backend.
var failures = 0;
var backends = new List<FakeMediaBackend>();
var states = new List<ScenePlayerState>();
void Check(string what, bool ok)
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
}
ScenePlayerState Last() { lock (states) return states[^1]; }
bool Eventually(Func<ScenePlayerState, bool> ok) => SpinWait.SpinUntil(() => { lock (states) return states.Count > 0 && ok(states[^1]); }, 3000);
PlayerCommand Command(PlayerCommandType type, long position = 0, int track = -1, float value = 0) => new(type, null, position, 0, track, value, false);
PlayerCommand Open(int id, string? url, long position = 0) => new(PlayerCommandType.Open, url, position, id, -1, 0, true);

using (var bridge = new PlayerBridge(() => { var b = new FakeMediaBackend(); backends.Add(b); return b; }))
{
    bridge.StateChanged += s => { lock (states) states.Add(s); };
    bridge.Execute(Command(PlayerCommandType.Play)); // nothing is open: nothing happens
    bridge.Execute(Command(PlayerCommandType.SetVolume, value: 0.5f));
    bridge.Execute(Command(PlayerCommandType.SetRate, value: 1.5f));
    bridge.Execute(Open(1, "https://example.org/a.m3u8", 60_000));
    Check("opens and plays", Eventually(s => s is { RequestId: 1, Phase: ScenePlayerPhase.Ready, PlayWhenReady: true } && s.PositionMs >= 60_000));
    Check("volume and rate given before apply", Eventually(s => s is { Volume: 0.5f, Rate: 1.5f }));
    Check("tracks arrive", Last().AudioTracks.Select(t => t.Language).SequenceEqual(new[] { "en", "de" }) && Last().SelectedSubtitle == -1);
    var before = Last().PositionMs;
    Check("the position advances", Eventually(s => s.PositionMs > before));

    bridge.Execute(Command(PlayerCommandType.SelectAudio, track: 1));
    bridge.Execute(Command(PlayerCommandType.SelectSubtitle, track: 0));
    Check("selects tracks and shows the cue", Last() is { SelectedAudio: 1, SelectedSubtitle: 0, Cue: not null });
    bridge.Execute(Command(PlayerCommandType.Pause));
    Check("pauses", !Last().PlayWhenReady);
    bridge.Execute(Command(PlayerCommandType.Seek, 90_000));
    Check("seeks", Eventually(s => s is { PositionMs: 90_000, Buffering: false }));

    bridge.Execute(Open(2, "https://example.org/b.m3u8"));
    Check("another stream replaces the first", Eventually(s => s is { RequestId: 2, Phase: ScenePlayerPhase.Ready }));
    backends[0].RaiseFailed("late news of the first stream");
    Check("the first stream is silent now", Last().RequestId == 2 && Last().Error == null);
    backends[1].RaiseFailed("no network");
    Check("a failure arrives", Last() is { Phase: ScenePlayerPhase.Failed, Error: "no network" });
    bridge.Execute(Command(PlayerCommandType.ClearError));
    Check("clears the error", Last() is { Phase: ScenePlayerPhase.Idle, Error: null });

    bridge.Execute(Open(3, null));
    Check("no URL fails instead of throwing", Eventually(s => s is { RequestId: 3, Phase: ScenePlayerPhase.Failed, Error: not null }));
    bridge.Execute(Command(PlayerCommandType.Close));
    int count;
    lock (states) count = states.Count;
    Thread.Sleep(600);
    lock (states) Check("nothing arrives after close", states.Count == count);
}
Console.WriteLine(failures == 0 ? "player bridge test passed" : $"{failures} checks failed");
return failures == 0 ? 0 : 1;
