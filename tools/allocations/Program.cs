using System.Globalization;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

// allocations <trace.nettrace> <samples.tsv>
// Reads .NET 10's AllocationSampled events (a random sample, on average one for every 100 KB) between the events Begin and
// End of the provider PerfSceneTest. Per line: bytes it stands for, size of the object, "draw" for the thread that sent
// Begin or "other", type, and the stack from the allocation outwards as module!method, separated by tabs.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const double Mean = 100 * 1024;
using var log = new TraceLog(TraceLog.CreateFromEventPipeDataFile(args[0]));
double begin = -1, end = -1;
var drawing = -1;
foreach (var e in log.Events.Where(e => e.ProviderName == "PerfSceneTest"))
{
    if (e.EventName.StartsWith("Begin")) (begin, drawing) = (e.TimeStampRelativeMSec, e.ThreadID);
    if (e.EventName.StartsWith("End")) end = e.TimeStampRelativeMSec;
}
if (begin < 0 || end < begin) throw new InvalidDataException($"no Begin and End in the trace: {begin}, {end}");

using var samples = new StreamWriter(args[1]);
int inside = 0, outside = 0, noStack = 0;
double bytes = 0;
foreach (var e in log.Events)
{
    if (e is not AllocationSampledTraceData a) continue;
    if (e.TimeStampRelativeMSec < begin || e.TimeStampRelativeMSec > end) { outside++; continue; }
    inside++;
    // An object of n bytes is sampled with the probability 1 - (1 - 1/mean)^n.
    var size = (double)a.ObjectSize;
    var weight = size / (1 - Math.Exp(size * Math.Log(1 - 1 / Mean)));
    bytes += weight;
    samples.Write($"{weight:0}\t{a.ObjectSize}\t{(e.ThreadID == drawing ? "draw" : "other")}\t{a.TypeName}");
    var frame = e.CallStack();
    if (frame == null) noStack++;
    for (; frame != null; frame = frame.Caller) samples.Write($"\t{frame.CodeAddress.ModuleName}!{frame.CodeAddress.FullMethodName}");
    samples.WriteLine();
}
Console.WriteLine($"{inside} samples in {(end - begin) / 1000:0.0} s stand for {bytes / 1e6:0} MB; {noStack} without a stack; {outside} outside the test; {log.EventsLost} events lost");
