using System;
using System.Collections.Generic;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>tvs_player_command_type.</summary>
public enum PlayerCommandType
{
    Open = 1, Close, Play, Pause, Seek, SelectAudio, SelectSubtitle, SetVolume, SetRate, ClearError,
}

/// <summary>tvs_player_command: which members count depends on the type, see tvscene.h.</summary>
/// <param name="Headers">"Name: value" lines</param>
public sealed record PlayerCommand(PlayerCommandType Type, string? Url, long PositionMs, int RequestId, int Track, float Value, bool Flag,
    long CommandId = 0, string? Headers = null);

/// <summary>tvs_video_mode.</summary>
public enum VideoMode { Fill, Rect, Hidden, Crop }

/// <summary>Where the video plane shows, in surface pixels.</summary>
public readonly record struct VideoRect(VideoMode Mode, int X, int Y, int Width, int Height);

public enum ScenePlayerPhase { Idle, Opening, Ready, Ended, Failed }

/// <summary>tvs_error_kind.</summary>
public enum SceneErrorKind { None, Unknown, Source, Network, Codec }

public sealed record SceneTrack(int Index, string? Language, string? Label);

/// <summary>tvs_player_state.</summary>
public sealed record ScenePlayerState
{
    public int RequestId { get; init; }
    public ScenePlayerPhase Phase { get; init; }
    public bool PlayWhenReady { get; init; }
    public bool Buffering { get; init; }
    public int VideoWidth { get; init; }
    public int VideoHeight { get; init; }
    public int SelectedAudio { get; init; } = -1;
    public int SelectedSubtitle { get; init; } = -1;
    public float Volume { get; init; } = 1;
    public float Rate { get; init; } = 1;
    public long PositionMs { get; init; }
    public long DurationMs { get; init; }
    public IReadOnlyList<SceneTrack> AudioTracks { get; init; } = Array.Empty<SceneTrack>();
    public IReadOnlyList<SceneTrack> SubtitleTracks { get; init; } = Array.Empty<SceneTrack>();
    public string? Cue { get; init; }
    public string? Error { get; init; }
    public SceneErrorKind ErrorKind { get; init; }
    public long CommandId { get; init; }
    public long SeekId { get; init; }
    public long BufferedStartMs { get; init; }
    public long BufferedEndMs { get; init; }
    public bool IsLive { get; init; }
    public long SeekableStartMs { get; init; }
    public long SeekableEndMs { get; init; }
}

/// <summary>What a scene asks of the app. Called on any thread, also from inside a frame: return at once.</summary>
public interface ISceneServices
{
    /// <param name="level">0 debug, 1 info, 2 warning, 3 error</param>
    void Log(int level, string message);
    void Exit();
    void OpenBrowser(string url);
    void Player(PlayerCommand command);
    void SetVideoRect(VideoRect rect);
    void TextInput(TextInputRequest request);
}

/// <summary>The video player behind <see cref="ISceneServices"/>. The app calls it on its UI thread only.</summary>
public interface IScenePlayer : IDisposable
{
    void Execute(PlayerCommand command);
    void SetVideoRect(VideoRect rect);

    /// <summary>Raised on any thread.</summary>
    event Action<ScenePlayerState>? StateChanged;
}
