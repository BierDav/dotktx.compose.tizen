// What TizenMediaBackend uses of TizenFX 12, with the same names. A test decides what the TV's player answers.
#pragma warning disable CS0067 // events that no test raises
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Tizen.NUI
{
    public class Window { }
}

namespace Tizen.Multimedia
{
    public enum PlayerState { Idle, Preparing, Ready, Playing, Paused }
    public enum PlayerError { NoSuchFile, InvalidUri, NotSupportedFile, ConnectionFailed, AudioCodecNotSupported, VideoCodecNotSupported, DrmExpired }
    public enum PlayerDisplayMode { LetterBox, Roi }
    public enum CodecKind { Audio, Video }

    public class CodecNotSupportedException : InvalidOperationException
    {
        public CodecNotSupportedException(CodecKind kind) : base($"{kind} codec is not supported.") { }
    }
    public class NotAvailableException : Exception { public NotAvailableException(string message) : base(message) { } }
    public class FileFormatException : FormatException { public FileFormatException(string message) : base(message) { } }

    public readonly record struct Size(int Width, int Height);
    public readonly record struct Rectangle(int X, int Y, int Width, int Height);
    public class Display { public Display(global::Tizen.NUI.Window window) { } }
    public class DisplaySettings
    {
        public PlayerDisplayMode Mode { get; set; }
        public bool IsVisible { get; set; }
        public void SetRoi(Rectangle rectangle) { }
    }
    public class MediaUriSource { public MediaUriSource(string uri) { } }
    public readonly record struct VideoStreamProperties(Size Size);
    public readonly record struct DownloadProgress(int Start, int Current);
    public class StreamInfo
    {
        public int GetDuration() => 60_000;
        public VideoStreamProperties GetVideoProperties() => new(new Size(1920, 1080));
    }

    public class BufferingEventArgs : EventArgs { public int Percent; }
    public class ErrorEventArgs : EventArgs { public PlayerError Error; }
    public class InterruptedEventArgs : EventArgs { public string Reason = ""; }
    public class VideoStreamEventArgs : EventArgs { public Size Size; }
    public class SubtitleEventArgs : EventArgs { public string Text = ""; public uint Duration; }

    public class PlayerTrackInfo
    {
        /// <summary>The languages, or what the TV throws instead.</summary>
        public Func<string?[]> Languages = () => Array.Empty<string?>();
        public Func<int, int> Read = selected => selected;
        private int _selected;

        public int GetCount() => Languages().Length;
        public string? GetLanguageCode(int index) => Languages()[index];
        public int Selected
        {
            get => Read(_selected);
            set => _selected = value < GetCount() ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    public class Player : IDisposable
    {
        /// <summary>The next one gets its answers here.</summary>
        public static Action<Player> Setup = _ => { };
        private long _position;

        public Player() => Setup(this);

        public PlayerTrackInfo AudioTrackInfo { get; } = new();
        public PlayerTrackInfo SubtitleTrackInfo { get; } = new();
        public PlayerState State { get; private set; } = PlayerState.Idle;
        public Display? Display { get; set; }
        public DisplaySettings DisplaySettings { get; } = new();
        public StreamInfo StreamInfo { get; } = new();
        public string Cookie { get; set; } = "";
        public string UserAgent { get; set; } = "";
        public float Volume { get; set; }

        public event EventHandler<BufferingEventArgs>? BufferingProgressChanged;
        public event EventHandler<EventArgs>? PlaybackCompleted;
        public event EventHandler<ErrorEventArgs>? ErrorOccurred;
        public event EventHandler<InterruptedEventArgs>? PlaybackInterrupted;
        public event EventHandler<VideoStreamEventArgs>? VideoStreamChanged;
        public event EventHandler<SubtitleEventArgs>? SubtitleUpdated;

        public void Fail(PlayerError error) => ErrorOccurred?.Invoke(this, new ErrorEventArgs { Error = error });
        public void Say(string text) => SubtitleUpdated?.Invoke(this, new SubtitleEventArgs { Text = text, Duration = 1000 });

        public void SetSource(MediaUriSource source) { }
        public Task PrepareAsync(CancellationToken cancel) { State = PlayerState.Ready; return Task.CompletedTask; }
        public void Start() => State = PlayerState.Playing;
        public void Pause() => State = PlayerState.Paused;
        public void Stop() => State = PlayerState.Ready;
        public void Unprepare() => State = PlayerState.Idle;
        /// <summary>Plays on by a tenth of a second each time somebody asks.</summary>
        public int GetPlayPosition() => (int)(State == PlayerState.Playing ? Interlocked.Add(ref _position, 100) : Interlocked.Read(ref _position));
        public Task SetPlayPositionAsync(int position, bool accurate) { _position = position; return Task.CompletedTask; }
        public void SetPlaybackRate(float rate) { }
        public DownloadProgress GetDownloadProgress() => new(0, 100);
        public void Dispose() { }
    }
}
