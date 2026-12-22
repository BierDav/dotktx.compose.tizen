package tvscene.perf

import System.Diagnostics.Stopwatch
import System.GC
import System.IO.File

/** Frame times and what the process used meanwhile. Reading them must cost little, so there are no Kotlin collections here. */
internal class Stats(capacity: Int) {
    /** Nanoseconds the scene took per drawn frame: its keys, its composition, layout and drawing, not the GPU's work. */
    private val work = LongArray(capacity)
    private var ticks = 0L
    private var collections0 = 0
    private var collections1 = 0
    private var collections2 = 0
    private var pauses = 0.0
    private var allocated = 0L
    var drawn = 0
        private set
    var idle = 0
        private set
    var dropped = 0L
        private set
    var worstGap = 0L
        private set

    /** Of the drawing thread alone. */
    private var frameBytes = 0L

    fun begin() {
        drawn = 0
        idle = 0
        dropped = 0L
        worstGap = 0L
        frameBytes = 0L
        ticks = Stopwatch.GetTimestamp()
        collections0 = GC.CollectionCount(0)
        collections1 = GC.CollectionCount(1)
        collections2 = GC.CollectionCount(2)
        pauses = GC.GetTotalPauseDuration().TotalMilliseconds
        allocated = GC.GetTotalAllocatedBytes(false)
    }

    /** [gap] is the time since the frame before began, 0 for the first. */
    fun add(nanos: Long, gap: Long, period: Long, bytes: Long, drew: Boolean) {
        if (gap > worstGap) worstGap = gap
        // A frame that comes one and a half periods after the last one has missed a refresh.
        val refreshes = (gap + period / 2L) / period
        if (refreshes > 1L) dropped += refreshes - 1L
        if (!drew) {
            idle++
            return
        }
        frameBytes += bytes
        if (drawn < work.size) work[drawn] = nanos
        drawn++
    }

    fun result(): Result {
        val count = if (drawn < work.size) drawn else work.size
        val sorted = LongArray(count)
        for (i in 0 until count) sorted[i] = work[i]
        sorted.sort()
        fun at(percent: Int): Long = if (count == 0) 0L else sorted[(count - 1) * percent / 100]
        val frames = if (drawn == 0) 1L else drawn.toLong()
        return Result(
            seconds = nanos(Stopwatch.GetTimestamp() - ticks) / 1_000_000L,
            drawn = drawn, idle = idle, dropped = dropped,
            median = at(50), p95 = at(95), p99 = at(99), worst = at(100), worstGap = worstGap,
            threadBytes = frameBytes / frames,
            allBytes = (GC.GetTotalAllocatedBytes(false) - allocated) / frames,
            collections = "${GC.CollectionCount(0) - collections0}/${GC.CollectionCount(1) - collections1}/${GC.CollectionCount(2) - collections2}",
            pauses = ((GC.GetTotalPauseDuration().TotalMilliseconds - pauses) * 1_000_000.0).toLong(),
        )
    }

    /** Every drawn frame, in milliseconds. */
    fun frames(): String {
        val text = StringBuilder()
        for (i in 0 until (if (drawn < work.size) drawn else work.size)) text.append(ms(work[i])).append('\n')
        return text.toString()
    }
}

/** Times in nanoseconds, except [seconds], which is in milliseconds. Bytes are per drawn frame. */
internal class Result(
    val seconds: Long, val drawn: Int, val idle: Int, val dropped: Long,
    val median: Long, val p95: Long, val p99: Long, val worst: Long, val worstGap: Long,
    val threadBytes: Long, val allBytes: Long, val collections: String, val pauses: Long,
) {
    fun short() = "median ${ms(median)} ms, 95 % below ${ms(p95)}, worst ${ms(worst)}; $drawn drawn, $dropped dropped; ${allBytes / 1024L} KB per frame"

    fun json() = "{\"ms\":$seconds,\"drawn\":$drawn,\"idle\":$idle,\"dropped\":$dropped,\"medianMs\":${ms(median)},\"p95Ms\":${ms(p95)}," +
        "\"p99Ms\":${ms(p99)},\"worstMs\":${ms(worst)},\"worstGapMs\":${ms(worstGap)},\"threadBytesPerFrame\":$threadBytes," +
        "\"bytesPerFrame\":$allBytes,\"collections\":\"$collections\",\"pausesMs\":${ms(pauses)}}"
}

internal fun nanos(ticks: Long): Long = (ticks.toDouble() * 1e9 / Stopwatch.Frequency.toDouble()).toLong()

/** Milliseconds with two digits, whatever the culture. */
internal fun ms(nanos: Long): String {
    val hundredths = (nanos + 5_000L) / 10_000L
    val rest = hundredths % 100L
    return "${hundredths / 100L}.${if (rest < 10L) "0" else ""}$rest"
}

/** The resident memory of the whole process in KB, the host's .NET and the GL driver included; 0 where there is no /proc. */
internal fun residentKb(): Long {
    if (!File.Exists("/proc/self/status")) return 0L
    val text: String = File.ReadAllText("/proc/self/status")
    val start = text.indexOf("VmRSS:")
    if (start < 0) return 0L
    var kb = 0L
    for (i in start + 6 until text.length) {
        val c = text[i]
        if (c in '0'..'9') kb = kb * 10L + (c - '0').toLong() else if (c == 'k') break
    }
    return kb
}
