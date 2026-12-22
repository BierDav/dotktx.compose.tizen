using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DotKtX.Compose.Tizen.Player;

/// <summary>
/// How much exists of an HLS stream that is still being made (<c>#EXT-X-PLAYLIST-TYPE:EVENT</c> without an end), read
/// from its playlist. The TV's player gives such a stream no duration, and TizenFX has no way to ask where it can seek,
/// which Quay waits for before it plays one. Positions count from the first segment. A live stream that drops old
/// segments has no such range here.
/// </summary>
public sealed class GrowingPlaylist : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private readonly CancellationTokenSource _closing = new();
    private readonly Uri _master;
    private Uri? _media;
    private long _endMs;
    private volatile bool _ended;

    /// <param name="uri">a master playlist, or a media playlist</param>
    public GrowingPlaylist(string uri, IReadOnlyDictionary<string, string> headers)
    {
        _master = new Uri(uri);
        foreach (var (name, value) in headers) _http.DefaultRequestHeaders.TryAddWithoutValidation(name, value);
    }

    /// <summary>Where the last segment ends; 0 while unknown.</summary>
    public long EndMs => Interlocked.Read(ref _endMs);

    /// <summary>The playlist has its end: <see cref="EndMs"/> is the duration.</summary>
    public bool Ended => _ended;

    /// <summary>Reads the playlist, and from then on again and again until it ends. Never throws: without an answer, nothing is known.</summary>
    public async Task StartAsync(int intervalMs = 3000)
    {
        await ReadAsync().ConfigureAwait(false);
        _ = Repeat(intervalMs);
    }

    private async Task Repeat(int intervalMs)
    {
        try
        {
            while (!_ended)
            {
                await Task.Delay(intervalMs, _closing.Token).ConfigureAwait(false);
                await ReadAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            var text = await _http.GetStringAsync(_media ?? _master, _closing.Token).ConfigureAwait(false);
            if (_media == null)
            {
                var variant = FirstVariant(text);
                _media = variant == null ? _master : new Uri(_master, variant);
                if (variant != null) text = await _http.GetStringAsync(_media, _closing.Token).ConfigureAwait(false);
            }
            var (endMs, ended) = Parse(text);
            Interlocked.Exchange(ref _endMs, endMs);
            _ended = ended;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or UriFormatException or ObjectDisposedException)
        {
            // The next read may get through.
        }
    }

    /// <summary>The first variant's URI in a master playlist; null in a media playlist.</summary>
    private static string? FirstVariant(string playlist)
    {
        var next = false;
        foreach (var raw in playlist.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal)) next = true;
            else if (next && line.Length > 0 && line[0] != '#') return line;
        }
        return null;
    }

    /// <summary>Where the segments of a media playlist end, 0 if it drops old ones, and whether it is complete.</summary>
    public static (long EndMs, bool Ended) Parse(string playlist)
    {
        double seconds = 0;
        bool grows = false, ended = false;
        foreach (var raw in playlist.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                var number = line.Substring(8).Split(',')[0];
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var length)) seconds += length;
            }
            else if (line.StartsWith("#EXT-X-PLAYLIST-TYPE:", StringComparison.Ordinal)) grows = true;
            else if (line == "#EXT-X-ENDLIST") ended = true;
        }
        return (grows || ended ? (long)(seconds * 1000) : 0, ended);
    }

    public void Dispose()
    {
        _closing.Cancel();
        _http.Dispose();
    }
}
