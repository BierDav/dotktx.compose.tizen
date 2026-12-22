using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace QuayPlayerSample;

internal sealed record Request(long AtMs, string Mode, string File, string? Cookie, string? UserAgent, string? Range);

/// <summary>
/// Serves the streams of streams/make.sh to the TV's player from inside the app, so the checks need no network, can break
/// things on purpose, and see what the player asks for. Paths are /mode/stream/file:
/// <c>plain</c>; <c>live</c>, a video still being made (EVENT playlists that grow, no end); <c>stall</c>, segments from
/// the fourth on come <see cref="StallMs"/> late, once; <c>break</c>, they answer 500.
/// </summary>
internal sealed class MediaServer : IDisposable
{
    public const int StallMs = 6000;
    private const int LiveSegments = 4;

    private readonly string _root;
    private readonly HttpListener _listener;
    private readonly List<Request> _requests = new();
    private readonly Dictionary<string, long> _firstSeen = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public MediaServer(string root)
    {
        _root = Path.GetFullPath(root);
        for (var port = 18474; ; port++)
        {
            _listener = new HttpListener { Prefixes = { $"http://127.0.0.1:{port}/" } };
            try
            {
                _listener.Start();
                Address = $"http://127.0.0.1:{port}";
                break;
            }
            catch (HttpListenerException) when (port < 18574)
            {
                // Taken; the next one.
            }
        }
        _ = Task.Run(Listen);
    }

    public string Address { get; }

    /// <summary>For tests: what to add to a URL so that the fake player acts it out.</summary>
    public Func<string, string, string>? Query { get; init; }

    public string Url(string mode, string stream) => $"{Address}/{mode}/{stream}/master.m3u8{Query?.Invoke(mode, stream)}";

    /// <summary>What was asked for since the last <see cref="Forget"/>.</summary>
    public IReadOnlyList<Request> Requests { get { lock (_requests) return _requests.ToArray(); } }

    public void Forget()
    {
        lock (_requests) _requests.Clear();
        lock (_firstSeen) _firstSeen.Clear();
    }

    private async Task Listen()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().ConfigureAwait(false); }
            catch (Exception) { return; } // closed
            _ = Task.Run(() => Answer(context));
        }
    }

    private async Task Answer(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            var parts = context.Request.Url!.AbsolutePath.Trim('/').Split('/');
            var file = parts.Length == 3 ? Path.GetFullPath(Path.Combine(_root, parts[1], parts[2])) : "";
            lock (_requests)
            {
                _requests.Add(new Request(_clock.ElapsedMilliseconds, parts[0], parts[^1], context.Request.Headers["Cookie"],
                    context.Request.Headers["User-Agent"], context.Request.Headers["Range"]));
            }
            if (!file.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(file))
            {
                response.StatusCode = 404;
                return;
            }
            var late = SegmentNumber(parts[2]) >= 3;
            if (late && parts[0] == "break")
            {
                response.StatusCode = 500;
                return;
            }
            if (late && parts[0] == "stall")
            {
                var wait = StallMs - (_clock.ElapsedMilliseconds - FirstSeen("stall"));
                if (wait > 0) await Task.Delay((int)wait).ConfigureAwait(false);
            }
            var body = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            if (parts[0] == "live" && parts[2].EndsWith(".m3u8"))
            {
                var playlist = Encoding.UTF8.GetString(body);
                // Quay's server writes the master itself then, without CODECS.
                body = parts[2] == "master.m3u8" ? Encoding.UTF8.GetBytes(Regex.Replace(playlist, ",CODECS=\"[^\"]*\"", "")) : Live(playlist);
            }
            response.ContentType = Path.GetExtension(file) switch
            {
                ".m3u8" => "application/vnd.apple.mpegurl",
                ".vtt" => "text/vtt",
                _ => "video/mp4",
            };
            var (start, end) = (0, body.Length - 1);
            if (Range(context.Request.Headers["Range"], body.Length) is { } range)
            {
                (start, end) = range;
                response.StatusCode = 206;
                response.Headers["Content-Range"] = $"bytes {start}-{end}/{body.Length}";
            }
            response.Headers["Accept-Ranges"] = "bytes";
            response.ContentLength64 = end - start + 1;
            if (context.Request.HttpMethod != "HEAD") await response.OutputStream.WriteAsync(body.AsMemory(start, end - start + 1)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The player hung up.
        }
        finally
        {
            try { response.Close(); } catch (Exception) { }
        }
    }

    private long FirstSeen(string what)
    {
        lock (_firstSeen)
        {
            if (!_firstSeen.TryGetValue(what, out var at)) _firstSeen[what] = at = _clock.ElapsedMilliseconds;
            return at;
        }
    }

    /// <summary>The playlist as it stands while ffmpeg still writes the video: another segment every 6 s, and no end.</summary>
    private byte[] Live(string playlist)
    {
        var segments = LiveSegments + (int)((_clock.ElapsedMilliseconds - FirstSeen("live")) / 6000);
        var text = new StringBuilder();
        foreach (var line in playlist.Split('\n'))
        {
            if (line.StartsWith("#EXT-X-ENDLIST")) continue;
            if (line.StartsWith("#EXTINF") && segments-- == 0) break;
            text.Append(line.Replace("PLAYLIST-TYPE:VOD", "PLAYLIST-TYPE:EVENT")).Append('\n');
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>The 7 in segment-main-000007.m4s, or -1.</summary>
    public static int SegmentNumber(string file)
    {
        var digits = new string(Path.GetFileNameWithoutExtension(file).Split('-').Last().TakeWhile(char.IsDigit).ToArray());
        return file.EndsWith(".m4s") && int.TryParse(digits, out var number) ? number : -1;
    }

    private static (int Start, int End)? Range(string? header, int length)
    {
        if (header == null || !header.StartsWith("bytes=") || header.Contains(',')) return null;
        var ends = header[6..].Split('-');
        var last = length - 1;
        if (ends.Length != 2) return null;
        if (ends[0] == "") return int.TryParse(ends[1], out var tail) ? (Math.Max(0, length - tail), last) : null;
        if (!int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start) || start > last) return null;
        return (start, int.TryParse(ends[1], out var end) ? Math.Min(end, last) : last);
    }

    public void Dispose() => _listener.Close();
}
