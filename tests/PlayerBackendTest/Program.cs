using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DotKtX.Compose.Tizen.Player;
using Tizen.Multimedia;
using MmPlayer = Tizen.Multimedia.Player;

// The TV's backend when the TV does not tell about a stream's tracks, through PlayerService as in the app.
// The messages are those of TizenFX 12 (PlayerError.cs, ThrowIfFailed; Player.cs, ValidatePlayerState).
var failures = 0;
void Check(string what, bool ok, object? details = null)
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : $"  {details}")}");
}

const string Count = "Failed to get count of the track";
Exception Code(string code, string what = Count) => new InvalidOperationException($"{what} : {code}.");
Func<string?[]> Says(params string?[] languages) => () => languages;
Func<string?[]> Throws(Func<Exception> e) => () => throw e();
string Languages(IReadOnlyList<TrackInfo> tracks) => string.Join(",", tracks.Select(t => $"{t.Index}:{t.Language}"));

(PlayerService Service, MmPlayer Player) Open(Func<string?[]> audio, Func<string?[]> subtitles, Func<MmPlayer, Func<int, int>>? selected = null)
{
    MmPlayer? player = null;
    MmPlayer.Setup = p =>
    {
        player = p;
        (p.AudioTrackInfo.Languages, p.SubtitleTrackInfo.Languages) = (audio, subtitles);
        if (selected != null) p.AudioTrackInfo.Read = selected(p);
    };
    var service = new PlayerService(new TizenMediaBackend(new Display(new Tizen.NUI.Window())));
    service.Open("https://example.org/master.m3u8", 0, playWhenReady: true);
    Until(() => service.Snapshot.Phase is PlayerPhase.Ready or PlayerPhase.Failed);
    return (service, player!);
}

bool Until(Func<bool> done)
{
    for (var i = 0; i < 1000; i++, Thread.Sleep(10)) if (done()) return true;
    return false;
}

void Plays(string what, Func<string?[]> audio, Func<string?[]> subtitles, string expectAudio, string expectSubtitles, int expectSelected, Func<MmPlayer, Func<int, int>>? selected = null)
{
    var (service, player) = Open(audio, subtitles, selected);
    using var _ = service;
    var s = service.Snapshot;
    Check($"{what}: it opens and plays", s.Phase == PlayerPhase.Ready && Until(() => player.State == PlayerState.Playing), s);
    Check($"{what}: the tracks", (Languages(s.AudioTracks), Languages(s.SubtitleTracks), s.SelectedAudio) == (expectAudio, expectSubtitles, expectSelected),
        $"{Languages(s.AudioTracks)} / {Languages(s.SubtitleTracks)}, audio {s.SelectedAudio}");
    var at = service.Snapshot.PositionMs;
    Check($"{what}: the position moves on", Until(() => service.Snapshot.PositionMs > at + 200), service.Snapshot);
}

void Fails(string what, Func<string?[]> audio, Func<string?[]> subtitles, MediaErrorKind kind)
{
    var (service, _) = Open(audio, subtitles);
    using var __ = service;
    Check($"{what}: it fails as {kind}", service.Snapshot is { Phase: PlayerPhase.Failed } s && s.ErrorKind == kind, service.Snapshot);
}

Plays("all tracks", Says("en", "de", null), Says("en"), "0:en,1:de,2:", "0:en", 0);
Plays("no audio count", Throws(() => Code("InvalidOperation")), Says("en", "fr"), "", "0:en,1:fr", -1);
Plays("no subtitle count", Says("en", "de"), Throws(() => Code("InvalidOperation")), "0:en,1:de", "", 0);
Plays("no count at all", Throws(() => Code("InvalidOperation")), Throws(() => Code("InvalidOperation")), "", "", -1);
Plays("not available", Throws(() => new NotAvailableException($"{Count} : NotAvailable.")), Throws(() => new NotSupportedException($"{Count} : FeatureNotSupported.")), "", "", -1);
Plays("no selected track", Says("en", "de"), Says("en"), "0:en,1:de", "0:en", -1, _ => _ => throw Code("InvalidOperation", "Failed to get the selected index of the player"));

{
    var (service, player) = Open(Says("en", "de"), Throws(() => Code("InvalidOperation")));
    using var _ = service;
    service.SelectAudioTrack(1);
    Check("without subtitles, another audio track can be picked", Until(() => service.Snapshot.SelectedAudio == 1), service.Snapshot);
}
{
    var (service, player) = Open(Throws(() => Code("InvalidOperation")), Says("en"));
    using var _ = service;
    service.SelectSubtitleTrack(0);
    player.Say("Hello");
    Check("without audio tracks, subtitles show", Until(() => service.Snapshot is { SelectedSubtitle: 0, Cue: "Hello" }), service.Snapshot);
}

Fails("a lost connection", Throws(() => Code("ConnectionFailed")), Says("en"), MediaErrorKind.Network);
Fails("a lost connection at the subtitles", Says("en"), Throws(() => Code("ConnectionFailed")), MediaErrorKind.Network);
Fails("DRM", Throws(() => Code("DrmNoLicense")), Says("en"), MediaErrorKind.Unknown);
Fails("a wrong state", Throws(() => new InvalidOperationException("The player is not in a valid state. Current State : Idle, Valid State : Ready, Playing, Paused.")), Says("en"), MediaErrorKind.Unknown);
Fails("a disposed player", Throws(() => new ObjectDisposedException("Player")), Says("en"), MediaErrorKind.Unknown);
Fails("a codec the TV lacks", Throws(() => new CodecNotSupportedException(CodecKind.Audio)), Says("en"), MediaErrorKind.Codec);
{
    // The player reports its error in an event, and only says InvalidOperation when asked for the tracks.
    MmPlayer? player = null;
    MmPlayer.Setup = p =>
    {
        player = p;
        p.AudioTrackInfo.Languages = () => { player!.Fail(PlayerError.ConnectionFailed); throw Code("InvalidOperation"); };
    };
    using var service = new PlayerService(new TizenMediaBackend(new Display(new Tizen.NUI.Window())));
    service.Open("https://example.org/master.m3u8", 0, playWhenReady: true);
    Until(() => service.Snapshot.Phase is PlayerPhase.Ready or PlayerPhase.Failed);
    Check("an error meanwhile is not hidden: it fails as Network", service.Snapshot is { Phase: PlayerPhase.Failed, ErrorKind: MediaErrorKind.Network }, service.Snapshot);
}

Console.WriteLine(failures == 0 ? "All passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;
