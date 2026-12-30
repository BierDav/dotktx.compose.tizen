using System;
using System.Linq;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using PlayerSceneTest;
using K = tvscene;

Console.WriteLine($".NET {Environment.Version}");
using var loop = new Loop();
var scene = tvscene.playertest.PlayerTestKt.createPlayerTestScene(new K.SceneEnvironment(new Host(loop), new NoGl(), new NoResources(), 0, 1920, 1080, 2, null, null, null, null, null, null, null));
// Only the newest state arrives, before a frame, as in NativeScene.
ScenePlayerState? newest = null;
loop.PlayerStateChanged += s => Interlocked.Exchange(ref newest, s);
return loop.Run(time =>
{
    if (Interlocked.Exchange(ref newest, null) is { } s) scene.playerState(Convert(s));
    scene.frame(1, 1920, 1080, time);
}, scene.dispose);

static K.ScenePlayerState Convert(ScenePlayerState s) => new(s.RequestId, (int)s.Phase, s.PlayWhenReady, s.Buffering, s.VideoWidth, s.VideoHeight, s.SelectedAudio,
    s.SelectedSubtitle, s.Volume, s.Rate, s.PositionMs, s.DurationMs, s.AudioTracks.Select(Track).ToArray(), s.SubtitleTracks.Select(Track).ToArray(), s.Cue, s.Error,
    (int)s.ErrorKind, s.CommandId, s.SeekId, s.BufferedStartMs, s.BufferedEndMs, s.IsLive, s.SeekableStartMs, s.SeekableEndMs);

static K.SceneTrack Track(SceneTrack t) => new(t.Index, t.Language, t.Label);

internal sealed class Host(Loop loop) : K.SceneHost
{
    public void log(int level, string message) => loop.Log(level, message);
    public void exit() { }
    public void openBrowser(string url) { }
    public void player(K.ScenePlayerCommand c) =>
        loop.Player(new PlayerCommand((PlayerCommandType)c.type, c.url, c.positionMs, c.requestId, c.track, c.value, c.flag, c.commandId, c.headers));
    public void textInput(K.SceneTextInput request) { }
    public void videoRect(int mode, int x, int y, int width, int height) => loop.SetVideoRect(new VideoRect((VideoMode)mode, x, y, width, height));
}

/// <summary>The test draws nothing.</summary>
internal sealed class NoGl : K.SceneGl
{
    public void bindFramebuffer(int framebuffer) { }
    public void viewport(int x, int y, int width, int height) { }
    public void scissor(int x, int y, int width, int height) { }
    public void noScissor() { }
    public void clear(float red, float green, float blue, float alpha) { }
    public int getInteger(int name) => 0;
    public bool hasContext() => true;
}

internal sealed class NoResources : K.SceneResources
{
    public sbyte[] read(string name) => throw new System.IO.FileNotFoundException(name);
}
