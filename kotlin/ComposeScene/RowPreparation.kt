package tvscene.compose

import System.Diagnostics.Stopwatch
import androidx.compose.ui.platform.PlatformPrefetchRequest
import androidx.compose.ui.platform.PlatformPrefetchRequestScope
import androidx.compose.ui.platform.PlatformPrefetchScheduler

/** How long a frame call may take until the next one is due, at 60 Hz. In ns, like all times here. */
private const val FRAME = 16_000_000L

/** What of it is the host's after a frame that drew, to bring the picture to the screen. */
private const val SHOW = 4_000_000L

/** With less left than this, nothing is begun. */
private const val LEAST = 1_000_000L

/** What took less than this did nothing: every step was too long. */
private const val NOTHING = 2_000_000L

/** After so long without a key the remote is at rest: whoever presses again and again is faster. */
private const val REST = 300_000_000L

/** A held key comes again before this is over. If not, its release went elsewhere, to the TV's keyboard or another app. */
private const val HELD = 1_000_000_000L

/** 64 frames. */
private const val MOST_REFUSED = 6

/** A lateness of 40 ms is one of 15 ms after as many calls, four seconds of them. */
private const val FORGET = 256L

/**
 * Composes and lays out the rows and cards that a list will show next, in the time that frames leave, so that the key which
 * scrolls there finds them ready. Compose's lists ask for them once they have been scrolled, and by themselves drop a row that
 * is no longer wanted: its request ends at once, and what was prepared of it is released, as when the list goes.
 *
 * A key waits in the host for the next frame call, so work that ends before that is due delays none. Compose remembers how long
 * each kind of step took, and refuses one for which the time left is too short. Composing can pause between two elements; to
 * insert a composed row, or to lay it out, is one step each, and so are those of every card in it.
 *
 * Such a step can take longer than a whole frame, on a TV more often than not. It then waits until the remote is at rest and
 * the screen stands still, and is done by itself. So keys in quick succession, or a held one, do not find it in their way: they
 * scroll to a row that is not ready, and do its work themselves, as without all this. Only a first key after a rest can meet
 * it, and waits until this one step is over; if it goes on in the same direction, it would have had to do the step itself.
 *
 * Compose begins some steps whatever they take: the first of a kind, and all of a row that it expects in the next frame, or at
 * the edge where the list came to rest. When one has been late, all work ends that much earlier while the remote is in use, and
 * if this leaves nothing, there is none. It is forgotten slowly, within seconds: a garbage collection makes one late as well.
 *
 * All calls come on the thread that Compose runs on.
 */
internal class RowPreparation : PlatformPrefetchScheduler, PlatformPrefetchRequestScope {
    private val urgent = ArrayDeque<PlatformPrefetchRequest>()
    private val others = ArrayDeque<PlatformPrefetchRequest>()

    /** When this frame call's work began, with its keys. 0 between two calls. */
    private var began = 0L
    private var deadline = 0L

    /** By how much work went on after its time was over. */
    private var late = 0L

    /** How often in a row every step was too long although the remote is at rest. Each time there is twice as much time. */
    private var refused = 0
    private var frameTime = 0L
    private var keyTime = 0L
    private var keyCame = false
    private var held = false

    private var finished = 0
    private var runs = 0
    private var longest = 0L

    override fun scheduleHighPriorityPrefetch(request: PlatformPrefetchRequest) = urgent.addLast(request)

    override fun scheduleLowPriorityPrefetch(request: PlatformPrefetchRequest) = others.addLast(request)

    override fun availableTimeNanos(): Long = maxOf(0L, deadline - Stopwatch.GetTimestamp())

    fun key(down: Boolean) {
        begin()
        keyCame = true
        held = down
    }

    fun frame(timeNanos: Long) {
        begin()
        frameTime = timeNanos
        if (keyCame) keyTime = timeNanos
        keyCame = false
    }

    private fun begin() {
        if (began == 0L) began = Stopwatch.GetTimestamp()
    }

    /** At the end of a frame call. While [paused], requests wait: the lists would not ask again. */
    fun run(drew: Boolean, paused: Boolean) {
        val due = began + if (drew) FRAME - SHOW else FRAME
        began = 0L
        if (paused || urgent.isEmpty() && others.isEmpty()) return
        val atRest = !drew && frameTime - keyTime >= if (held) HELD else REST
        val start = Stopwatch.GetTimestamp()
        deadline = if (atRest) start + (FRAME shl refused) else due - late
        work(urgent)
        work(others)
        val end = Stopwatch.GetTimestamp()
        val tooLong = end - start < NOTHING && (urgent.isNotEmpty() || others.isNotEmpty())
        refused = if (atRest && tooLong) minOf(refused + 1, MOST_REFUSED) else 0
        late = maxOf(if (start < deadline) end - deadline else 0L, late - late / FORGET)
        runs++
        longest = maxOf(longest, end - start)
    }

    /** One whose next step is too long lets those behind it go first. */
    private fun work(queue: ArrayDeque<PlatformPrefetchRequest>) {
        var i = 0
        while (i < queue.size && availableTimeNanos() > LEAST) {
            val request = queue.removeAt(i) // so that one which throws is gone
            if (execute(request)) queue.add(i++, request) else finished++
        }
    }

    private fun execute(request: PlatformPrefetchRequest): Boolean {
        val scope: PlatformPrefetchRequestScope = this
        return with(request) { scope.execute() }
    }

    fun clear() {
        urgent.clear()
        others.clear()
    }

    /** And starts counting anew. */
    fun report(): String {
        val text = "rows: $finished prepared or dropped in $runs times, the longest ${longest / 1_000L} us; ${urgent.size + others.size} wait"
        finished = 0
        runs = 0
        longest = 0L
        return text
    }
}
