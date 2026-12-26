package hello

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.reflect.KClass

enum class Suit { CLUBS, HEARTS, SPADES }

data class Card(val suit: Suit, val rank: Int, val weight: Double)

sealed interface Shape {
    data class Circle(val r: Double) : Shape
    data class Rect(val w: Float, val h: Float) : Shape
}

@kotlin.jvm.JvmInline
value class Meters(val v: Float)

inline fun <reified T> nameOf(): String = T::class.simpleName ?: "?"

inline fun <reified T> countOf(items: List<Any>): Int = items.count { it is T }

data class Tagged(val tags: Map<String, String>, val cards: Map<String, Card>)

// DotKt makes the entry by reflection, because the KClass may be of any subtype of K (as navigation3's `entry<K>` does).
private data class Entry<K : Any>(val type: KClass<K>, val show: (K) -> String)

private class Entries {
    private val entries = mutableMapOf<KClass<*>, Entry<*>>()

    fun <K : Any> add(type: KClass<out K>, show: (K) -> String) {
        entries[type] = Entry(type, show)
    }

    @Suppress("UNCHECKED_CAST")
    fun show(value: Any): String = (entries.getValue(value::class) as Entry<Any>).show(value)
}

class Lazy1 { val v by lazy { "lazy" } }

/**
 * Small self-checks of the Kotlin features that ahead-of-time compilation could break (generic
 * instantiation over value types, reflection, collections, coroutines). Each returns text; CI runs them
 * on the JIT and in the NativeAOT library and compares the two.
 */
object AotProbes {
    private val probes: List<Pair<String, () -> String>> = listOf(
        "maps" to {
            val m = linkedMapOf(3 to 1.5, 1 to 2.5)
            m[2] = 3.5
            val g = (1..10).groupBy { it % 3 }.mapValues { e -> e.value.sum() }
            "$m $g ${hashMapOf(1L to 'c', 2L to 'd').values.sorted()} ${mapOf(Suit.HEARTS to 1)}"
        },
        // Compiled by ilc 11.0.0, comparing maps like these crashes the process (dotnet/runtime#136073).
        "map equality" to {
            fun <V> compare(a: V, b: V, other: V): String {
                val makers = listOf<(V) -> Map<String, V>>(
                    { mapOf("a" to it, "b" to a) }, { mutableMapOf("b" to a, "a" to it) },
                    { linkedMapOf("a" to it, "b" to a) }, { hashMapOf("a" to it, "b" to a) },
                )
                var equal = 0
                var different = 0
                for (left in makers) for (right in makers) {
                    if (left(a) == right(b) && left(a).hashCode() == right(b).hashCode()) equal++
                    if (left(a) != right(other)) different++
                }
                return "$equal/$different"
            }
            fun tagged(tag: String) = Tagged(mapOf("k" to tag), hashMapOf("c" to Card(Suit.CLUBS, 1, 0.5)))
            "${compare("x", "xy".take(1), "z")} ${compare(1, 1, 2)} ${compare(Meters(1f), Meters(1f), Meters(2f))} " +
                "${compare(Card(Suit.CLUBS, 1, 0.5), Card(Suit.CLUBS, 1, 0.5), Card(Suit.HEARTS, 1, 0.5))} " +
                "${compare<String?>(null, null, "z")} ${compare(listOf("x"), listOf("x"), listOf("z"))} " +
                "${tagged("t") == tagged("t")} ${tagged("t") == tagged("u")} ${tagged("t") in hashSetOf(tagged("t"))} " +
                "${mapOf("a" to 1).entries == hashMapOf("a" to 1).entries} ${emptyMap<String, String>() == hashMapOf<String, String>()}"
        },
        "arrays" to {
            val a = Array(3) { i -> Meters(i.toFloat()) }
            val n = arrayOfNulls<Card>(2)
            val t = listOf(1, 2, 3).toTypedArray()
            val d = listOf(Card(Suit.CLUBS, 1, 0.5)).toTypedArray()
            "${a.map { it.v }} ${n.size} ${t.contentToString()} ${d[0]} ${longArrayOf(3, 1, 2).sorted()}"
        },
        "sequences" to {
            generateSequence(1) { it * 2 }.map { it.toDouble() / 3 }.filter { it > 1 }.take(3)
                .joinToString { it.toInt().toString() } + sequence { yield(1); yieldAll(listOf(2, 3)) }.toList()
        },
        "sorting" to {
            listOf(Card(Suit.SPADES, 2, 1.0), Card(Suit.CLUBS, 9, 2.0), Card(Suit.SPADES, 1, 3.0))
                .sortedWith(compareBy<Card> { it.suit }.thenByDescending { it.rank })
                .joinToString { "${it.suit}${it.rank}" }
        },
        "sortWith" to {
            val ints = arrayOf(3, 1, 2)
            ints.sortWith(compareByDescending { it })
            val longs = listOf(3L, 1L, 2L).sortedWith(compareBy { -it })
            val words = arrayOf("b", "a", "c")
            words.sortWith(reverseOrder())
            val doubles = mutableListOf(2.5, 0.5).apply { sortBy { it } }
            "${ints.toList()} $longs ${words.toList()} $doubles ${listOf('b', 'a').sortedDescending()}"
        },
        // The app's own value types: their code only exists if AotRoots got the assembly's name.
        "sorting enums" to {
            val suits = listOf(Suit.SPADES, Suit.CLUBS, Suit.HEARTS)
            val mutable = suits.toMutableList().apply { sortBy { it.name } }
            val own = suits.toMutableList().apply { sortWith(compareByDescending { it.ordinal }) }
            "${suits.sortedBy { it.name }} ${suits.sortedWith(compareBy { it.ordinal })} ${suits.toSet().sortedBy { it.name }} $mutable $own"
        },
        "map delegates" to {
            val from = mapOf("count" to 3, "ratio" to 0.5, "label" to "x")
            val count: Int by from
            val ratio: Double by from
            val label: String by from
            // Here the map's type names the value type as well, not only the property's.
            val four: Int by mapOf("four" to 4)
            val suit: Suit by mapOf("suit" to Suit.HEARTS)
            "$count $ratio $label $four $suit"
        },
        "enums" to { "${Suit.entries} ${Suit.valueOf("HEARTS").ordinal} ${enumValues<Suit>().size}" },
        "reified" to {
            "${nameOf<Card>()} ${nameOf<Int>()} ${nameOf<String>()} ${countOf<Int>(listOf(1, "a", 2, 3L))} " +
                "${Card(Suit.CLUBS, 1, 1.0)::class.simpleName}"
        },
        "sealed" to {
            listOf<Shape>(Shape.Circle(2.0), Shape.Rect(2f, 3f)).joinToString {
                when (it) {
                    is Shape.Circle -> "c${it.r}"
                    is Shape.Rect -> "r${it.w * it.h}"
                }
            }
        },
        "text" to {
            "${"a1b22".replace(Regex("[0-9]+"), "#")} ${"x,y".split(",")} ${"%".padStart(3)} ${1.5f} ${1e10} ${"42".toInt() + 1} " +
                "${"nope".toIntOrNull()} ${Regex("(\\w)(\\d)").find("a7")?.groupValues}"
        },
        "generic objects" to {
            val entries = Entries().apply {
                add(Card::class) { "card ${it.rank}" }
                add(String::class) { "text $it" }
            }
            "${entries.show(Card(Suit.CLUBS, 4, 1.0))} ${entries.show("a")}"
        },
        "lazy" to { Lazy1().v },
        "exceptions" to {
            val a = try { listOf<Int>().first(); "none" } catch (e: NoSuchElementException) { "nse" }
            val b = try { (("s" as Any) as Int).toString() } catch (e: ClassCastException) { "cce" }
            val c = try { error("boom") } catch (e: IllegalStateException) { e.message } finally { }
            val d = runCatching { listOf(1)[5] }.isFailure
            "$a $b $c $d"
        },
        "coroutines" to {
            runBlocking {
                val r = (1..20).map { i -> async(Dispatchers.Default) { delay(1); i * i } }.awaitAll().sum()
                val t = withTimeoutOrNull(5) { delay(5000); 1 }
                val c = Channel<Double>(2)
                launch { for (i in 1..3) c.send(i / 2.0); c.close() }
                var s = 0.0
                for (x in c) s += x
                "$r $t $s ${withContext(Dispatchers.Default) { 7L }}"
            }
        },
        "flows" to {
            runBlocking {
                val f = flow { for (i in 1..5) emit(i) }.filter { it % 2 == 1 }.map { it * 1.5 }.toList()
                val state = MutableStateFlow(0)
                val gate = CompletableDeferred<Int>()
                launch { gate.complete(state.first { it == 3 }) }
                for (i in 1..3) { state.value = i; kotlinx.coroutines.yield() }
                val m = Mutex()
                var n = 0
                (1..50).map { launch(Dispatchers.Default) { m.withLock { n++ } } }.forEach { it.join() }
                "$f ${gate.await()} $n"
            }
        },
        "selecting a lock" to {
            runBlocking {
                val mutex = Mutex(locked = true)
                val owner = Any()
                val selected = async { select<String> { mutex.onLock(owner) { "locked ${it === mutex}" } } }
                kotlinx.coroutines.yield()
                mutex.unlock()
                "${selected.await()} ${mutex.holdsLock(owner)}"
            }
        },
    )

    fun count(): Int = probes.size

    fun name(index: Int): String = probes[index].first

    fun run(index: Int): String = try {
        probes[index].second()
    } catch (e: Throwable) {
        "THROWN $e"
    }
}

// For C#: `AotProbesKt.probeCount()` instead of the object's instance.
fun probeCount(): Int = AotProbes.count()
fun probeName(index: Int): String = AotProbes.name(index)
fun runProbe(index: Int): String = AotProbes.run(index)
