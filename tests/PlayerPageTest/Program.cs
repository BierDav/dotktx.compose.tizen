using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DotKtX.Compose.Tizen.Player;
using QuayPlayerSample;

// PlayerPageTest [streams]: the checks of the TV's player page against the fake player, all at once, each with its own
// server. With the streams of make.sh, also whether ffmpeg can play what the server serves.
var failures = 0;
void Check(string what, bool ok, string detail = "")
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}{(ok ? "" : ": " + detail)}");
}

// How the fake player acts the streams out.
static string Act(string mode, string stream) => "?duration=" + (stream == "film" ? 60_000 : 14_000) + mode switch
{
    "live" => "&live=24000",
    "stall" => "&stall=18000",
    "break" => "&error=network&errorAt=18000",
    _ => "",
};

var root = args.Length > 0 ? args[0] : Path.GetTempPath();
var temp = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "player-page-" + Guid.NewGuid())).FullName;
PlayerChecks Page(int i, out Report report) => new(() => Task.FromResult<IMediaBackend>(new FakeMediaBackend()),
    new MediaServer(root) { Query = Act }, report = new Report(Directory.CreateDirectory(Path.Combine(temp, i.ToString())).FullName));

var count = Page(-1, out _).All(Array.Empty<(string, string)>()).Count;
var runs = Enumerable.Range(0, count).Select(async i =>
{
    var checks = Page(i, out var report).All(Array.Empty<(string, string)>());
    await checks[i]();
    return report.Lines;
}).ToArray();
var streams = args.Length > 0 ? Streams() : Task.CompletedTask;

var lines = (await Task.WhenAll(runs)).SelectMany(l => l).ToList();
foreach (var l in lines) Console.WriteLine($"  [{l.Verdict}] {l.Name}: {l.Value}");
Check("every check has a result", runs.All(r => r.Result.Count > 0));
// The fake player asks no server for anything.
var expected = new[] { "Second audio track", "Headers", "No such stream", "No server" };
var bad = lines.Where(l => l.Verdict == Verdict.Bad).Select(l => l.Name).ToList();
Check("the fake player passes the rest", bad.OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)), string.Join(", ", bad));

var notes = Directory.CreateDirectory(Path.Combine(temp, "crash")).FullName;
new Report(notes).Begin("Boom");
var second = new Report(notes);
Check("a check that crashed the app is skipped", !second.Begin("Boom") && second.Begin("Other"));
second.End();
second.Finished();
Check("and tried again after a full run", new Report(notes).Begin("Boom"));

await streams;
Directory.Delete(temp, true);
Console.WriteLine(failures == 0 ? "player page test passed" : $"player page test: {failures} failed");
return failures == 0 ? 0 : 1;

async Task Streams()
{
    using var server = new MediaServer(root);
    using var http = new HttpClient();
    var main = await http.GetStringAsync($"{server.Address}/live/film/main.m3u8");
    Check("live: four segments, no end", main.Split("#EXTINF").Length == 5 && main.Contains("PLAYLIST-TYPE:EVENT") && !main.Contains("ENDLIST"), main);
    Check("live: no CODECS", !(await http.GetStringAsync($"{server.Address}/live/film/master.m3u8")).Contains("CODECS"));
    using (var growing = new GrowingPlaylist(server.Url("live", "film"), new Dictionary<string, string> { ["Cookie"] = "a=b" }))
    {
        await growing.StartAsync(500);
        Check("24 s exist", growing is { EndMs: 24_000, Ended: false } && server.Requests[^1].Cookie == "a=b", $"{growing.EndMs}");
        await Task.Delay(7000);
        Check("then 30 s", growing is { EndMs: 30_000, Ended: false }, $"{growing.EndMs}");
    }
    using (var whole = new GrowingPlaylist(server.Url("plain", "film"), new Dictionary<string, string>()))
    {
        await whole.StartAsync();
        Check("a whole one ends", whole is { EndMs: > 59_900 and < 60_200, Ended: true }, $"{whole.EndMs}");
    }
    using (var none = new GrowingPlaylist(server.Url("plain", "none"), new Dictionary<string, string>()))
    {
        await none.StartAsync();
        Check("none says nothing", none is { EndMs: 0, Ended: false });
    }
    Check("a live stream that drops segments has no range", GrowingPlaylist.Parse("#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:7\n#EXTINF:6.0,\na.ts\n") == (0, false));
    async Task<int> Status(string path) => (int)(await http.GetAsync(server.Address + path)).StatusCode;
    Check("break: the fourth segment", await Status("/break/film/segment-main-000003.m4s") == 500 && await Status("/break/film/segment-main-000002.m4s") == 200);
    // Older ffmpegs leave subtitle renditions out, so these are read by hand.
    var subtitles = await http.GetStringAsync($"{server.Address}/plain/film/subtitles-1.vtt");
    Check("subtitles", (await http.GetStringAsync(server.Url("plain", "film"))).Contains("URI=\"subtitles-1.m3u8\"") && subtitles.Contains("00:58.000 --> 00:59.500\n<i>deu</i> 58 s"), subtitles);
    Check("nothing outside", await Status("/plain/film/..%2f..%2fmake.sh") == 404 && await Status("/plain/none/master.m3u8") == 404);
    var part = new HttpRequestMessage(HttpMethod.Get, $"{server.Address}/plain/film/init-main.mp4") { Headers = { { "Range", "bytes=4-7" } } };
    var answer = await http.SendAsync(part);
    Check("ranges", (int)answer.StatusCode == 206 && await answer.Content.ReadAsStringAsync() == "ftyp");

    await Task.WhenAll(new[] { "film", "h264", "ac3", "eac3" }.Select(async stream =>
    {
        var start = new ProcessStartInfo("ffmpeg", $"-v error -nostdin -i {server.Url("plain", stream)} -map 0:v -map 0:a -f null -") { RedirectStandardError = true };
        using var ffmpeg = Process.Start(start)!;
        var errors = await ffmpeg.StandardError.ReadToEndAsync();
        await ffmpeg.WaitForExitAsync();
        Check($"ffmpeg plays {stream}", ffmpeg.ExitCode == 0 && errors == "", errors);
    }));
}
