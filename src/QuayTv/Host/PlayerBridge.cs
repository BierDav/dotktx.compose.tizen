using System;
using System.Collections.Generic;
using System.Linq;
using DotKtX.Compose.Tizen.Player;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// The scene's player commands (tvscene.h) on a <see cref="PlayerService"/>. One stream at a time: opening another
/// one closes the first, and commands for a stream that is not open are dropped. The app calls it on the UI thread.
/// </summary>
public sealed class PlayerBridge : IScenePlayer
{
    private readonly Func<IMediaBackend> _createBackend;
    private readonly Action<string>? _warn;
    private PlayerService? _player;
    private EventHandler<PlayerSnapshot>? _onChanged;
    private int _requestId;
    private VideoRect _rect = new(VideoMode.Fill, 0, 0, 0, 0);
    private float _volume = 1, _rate = 1;

    /// <param name="warn">hears of what the platform refused although playback goes on; on any thread</param>
    public PlayerBridge(Func<IMediaBackend> createBackend, Action<string>? warn = null)
    {
        _createBackend = createBackend;
        _warn = warn;
    }

    public event Action<ScenePlayerState>? StateChanged;

    public void Execute(PlayerCommand c)
    {
        if (c.Type == PlayerCommandType.Open)
        {
            Open(c);
            return;
        }
        // 0: a scene of version 1, which means the open one.
        if (c.RequestId != 0 && c.RequestId != _requestId) return;
        var id = c.CommandId;
        switch (c.Type)
        {
            case PlayerCommandType.Close:
                Close();
                break;
            case PlayerCommandType.Play:
                _player?.Play(id);
                break;
            case PlayerCommandType.Pause:
                _player?.Pause(id);
                break;
            case PlayerCommandType.Seek:
                _player?.SeekTo(c.PositionMs, id);
                break;
            case PlayerCommandType.SelectAudio:
                _player?.SelectAudioTrack(c.Track, id);
                break;
            case PlayerCommandType.SelectSubtitle:
                _player?.SelectSubtitleTrack(c.Track, id);
                break;
            // Volume and rate stay for the streams that follow.
            case PlayerCommandType.SetVolume:
                _volume = c.Value;
                _player?.SetVolume(c.Value, id);
                break;
            case PlayerCommandType.SetRate:
                _rate = c.Value;
                _player?.SetRate(c.Value, id);
                break;
            case PlayerCommandType.ClearError:
                _player?.ClearError(id);
                break;
            default:
                _warn?.Invoke($"unknown player command {(int)c.Type}");
                break;
        }
    }

    private void Open(PlayerCommand c)
    {
        Close();
        var id = _requestId = c.RequestId;
        try
        {
            var player = _player = new PlayerService(_createBackend());
            _onChanged = (_, s) => StateChanged?.Invoke(State(id, s));
            player.Changed += _onChanged;
            if (_warn != null) player.Warning += _warn;
            Place();
            if (_volume != 1) player.SetVolume(_volume);
            if (_rate != 1) player.SetRate(_rate);
            player.Open(c.Url ?? "", c.PositionMs, c.Flag, Headers(c.Headers), c.CommandId);
        }
        catch (Exception e)
        {
            Close();
            _requestId = id;
            StateChanged?.Invoke(new ScenePlayerState { RequestId = id, Phase = ScenePlayerPhase.Failed, Error = e.Message, ErrorKind = SceneErrorKind.Unknown, CommandId = c.CommandId });
        }
    }

    /// <summary>"Name: value" lines. Names are compared without case, as in HTTP.</summary>
    private static Dictionary<string, string> Headers(string? lines)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (lines ?? "").Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    private void Close()
    {
        _requestId = 0;
        if (_player == null) return;
        _player.Changed -= _onChanged;
        _player.Dispose();
        _player = null;
    }

    public void SetVideoRect(VideoRect rect)
    {
        _rect = rect;
        Place();
    }

    private void Place()
    {
        if (_player == null) return;
        _player.SetVideoVisible(_rect.Mode != VideoMode.Hidden);
        if (_rect.Mode == VideoMode.Fill) _player.FillWindow();
        if (_rect.Mode is VideoMode.Rect or VideoMode.Crop) _player.SetVideoBounds(_rect.X, _rect.Y, _rect.Width, _rect.Height, _rect.Mode == VideoMode.Crop);
    }

    private static ScenePlayerState State(int id, PlayerSnapshot s) => new()
    {
        RequestId = id,
        Phase = s.Phase switch
        {
            PlayerPhase.Opening => ScenePlayerPhase.Opening,
            PlayerPhase.Ready => ScenePlayerPhase.Ready,
            PlayerPhase.Ended => ScenePlayerPhase.Ended,
            PlayerPhase.Failed => ScenePlayerPhase.Failed,
            _ => ScenePlayerPhase.Idle,
        },
        PlayWhenReady = s.PlayWhenReady,
        Buffering = s.Buffering,
        PositionMs = s.PositionMs,
        DurationMs = s.DurationMs,
        VideoWidth = s.VideoWidth,
        VideoHeight = s.VideoHeight,
        SelectedAudio = s.SelectedAudio,
        SelectedSubtitle = s.SelectedSubtitle,
        AudioTracks = Tracks(s.AudioTracks),
        SubtitleTracks = Tracks(s.SubtitleTracks),
        Cue = s.Cue,
        Error = s.Error,
        ErrorKind = s.ErrorKind switch
        {
            MediaErrorKind.None => SceneErrorKind.None,
            MediaErrorKind.Source => SceneErrorKind.Source,
            MediaErrorKind.Network => SceneErrorKind.Network,
            MediaErrorKind.Codec => SceneErrorKind.Codec,
            _ => SceneErrorKind.Unknown,
        },
        Volume = s.Volume,
        Rate = s.Rate,
        CommandId = s.CommandId,
        SeekId = s.SeekId,
        BufferedStartMs = s.Buffered.StartMs,
        BufferedEndMs = s.Buffered.EndMs,
        IsLive = s.IsLive,
        SeekableStartMs = s.Seekable.StartMs,
        SeekableEndMs = s.Seekable.EndMs,
    };

    private static IReadOnlyList<SceneTrack> Tracks(IReadOnlyList<TrackInfo> tracks) =>
        tracks.Select(t => new SceneTrack(t.Index, t.Language, t.Label)).ToArray();

    public void Dispose() => Close();
}
