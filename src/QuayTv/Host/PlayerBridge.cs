using System;
using System.Collections.Generic;
using System.Linq;
using DotKtX.Compose.Tizen.Player;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// The scene's player commands (tvscene.h) on a <see cref="PlayerService"/>. One stream at a time: opening another
/// one closes the first. The app calls it on the UI thread.
/// </summary>
public sealed class PlayerBridge : IScenePlayer
{
    private readonly Func<IMediaBackend> _createBackend;
    private PlayerService? _player;
    private EventHandler<PlayerSnapshot>? _onChanged;
    private VideoRect _rect = new(VideoMode.Fill, 0, 0, 0, 0);
    private float _volume = 1, _rate = 1;

    public PlayerBridge(Func<IMediaBackend> createBackend) => _createBackend = createBackend;

    public event Action<ScenePlayerState>? StateChanged;

    public void Execute(PlayerCommand c)
    {
        switch (c.Type)
        {
            case PlayerCommandType.Open:
                Open(c);
                break;
            case PlayerCommandType.Close:
                Close();
                break;
            case PlayerCommandType.Play:
                _player?.Play();
                break;
            case PlayerCommandType.Pause:
                _player?.Pause();
                break;
            case PlayerCommandType.Seek:
                _player?.SeekTo(c.PositionMs);
                break;
            case PlayerCommandType.SelectAudio:
                _player?.SelectAudioTrack(c.Track);
                break;
            case PlayerCommandType.SelectSubtitle:
                _player?.SelectSubtitleTrack(c.Track);
                break;
            // Volume and rate stay for the streams that follow.
            case PlayerCommandType.SetVolume:
                _volume = c.Value;
                _player?.SetVolume(c.Value);
                break;
            case PlayerCommandType.SetRate:
                _rate = c.Value;
                if (_player?.Snapshot.Phase == PlayerPhase.Ready) _player.SetRate(c.Value);
                break;
            case PlayerCommandType.ClearError:
                _player?.ClearError();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(c), $"unknown player command {(int)c.Type}");
        }
    }

    private void Open(PlayerCommand c)
    {
        Close();
        var id = c.RequestId;
        try
        {
            var player = _player = new PlayerService(_createBackend());
            var rated = false;
            _onChanged = (_, s) =>
            {
                // The platform takes a rate only once the stream is prepared.
                if (s.Phase == PlayerPhase.Ready && !rated)
                {
                    rated = true;
                    if (_rate != 1) player.SetRate(_rate);
                }
                StateChanged?.Invoke(State(id, s));
            };
            player.Changed += _onChanged;
            Place();
            if (_volume != 1) player.SetVolume(_volume);
            player.Open(c.Url ?? "", c.PositionMs, c.Flag);
        }
        catch (Exception e)
        {
            Close();
            StateChanged?.Invoke(new ScenePlayerState { RequestId = id, Phase = ScenePlayerPhase.Failed, Error = e.Message });
        }
    }

    private void Close()
    {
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
        if (_rect.Mode == VideoMode.Rect) _player.SetVideoBounds(_rect.X, _rect.Y, _rect.Width, _rect.Height);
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
        Volume = s.Volume,
        Rate = s.Rate,
    };

    private static IReadOnlyList<SceneTrack> Tracks(IReadOnlyList<TrackInfo> tracks) =>
        tracks.Select(t => new SceneTrack(t.Index, t.Language, t.Label)).ToArray();

    public void Dispose() => Close();
}
