// Samples what a NativeAOT library allocates, with full stacks. Linked into a profiling build only (AllocationHook in
// kotlin/SceneLib): the linker sends the runtime's calls through here. The generated code calls RhpGcAlloc whenever the
// thread's buffer of about 8 KB is used up, so that is where a sample can be taken; the bytes since the last one go to it.
// NativeAOT's own events have no stacks for this (ep_rt_aot_walk_managed_stack_for_thread, .NET 11).
//
// ALLOCATION_SAMPLES names the file. It starts with the library's address; then per sample, all as 64-bit numbers: time
// (CLOCK_MONOTONIC, ns), thread, MethodTable, bytes of the object, bytes it stands for, number of return addresses, those.
#define _GNU_SOURCE
#include <dlfcn.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/syscall.h>
#include <time.h>
#include <unistd.h>
#include <unwind.h>

#define MEAN 32768.0
#define BIG 8192

extern int64_t RhGetAllocatedBytesForCurrentThread(void);
extern void *__real_RhpGcAlloc(void *type, uint32_t flags, intptr_t count, void *frame);
extern void __real_RhAllocateNewArray(void *type, uint32_t count, uint32_t flags, void **result);
extern void __real_RhAllocateNewObject(void *type, uint32_t flags, void **result);

static FILE *file;
static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;
static __thread int64_t last, pending, threshold;
static __thread uint64_t seed;

struct stack { uint64_t head[6]; uint64_t at[1000]; };

static _Unwind_Reason_Code step(struct _Unwind_Context *context, void *p) {
    struct stack *s = p;
    if (s->head[5] == 1000) return _URC_END_OF_STACK;
    s->at[s->head[5]++] = _Unwind_GetIP(context);
    return _URC_NO_REASON;
}

__attribute__((constructor)) static void start(void) {
    const char *name = getenv("ALLOCATION_SAMPLES");
    Dl_info info;
    if (!name || !dladdr((void *)start, &info) || !(file = fopen(name, "wb"))) return;
    uint64_t base = (uint64_t)info.dli_fbase;
    fwrite(&base, 8, 1, file);
}

__attribute__((destructor)) static void stop(void) {
    pthread_mutex_lock(&lock);
    if (file) fclose(file);
    file = NULL;
    pthread_mutex_unlock(&lock);
}

// Exponential, so that no pattern in the program can fall in step with it. -ln(x) by bits, to need no libm.
static int64_t next_threshold(void) {
    if (!seed) seed = (uint64_t)syscall(SYS_gettid) * 0x9E3779B97F4A7C15u | 1;
    seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17;
    double x = (double)((seed >> 12) + 1) / 4503599627370497.0, y = 0;
    while (x < 0.5) { x *= 2; y += 0.6931471805599453; }
    double t = (1 - x) / (1 + x), t2 = t * t;
    return (int64_t)(MEAN * (y + 2 * t * (1 + t2 * (1.0 / 3 + t2 * (1.0 / 5 + t2 / 7)))));
}

static void sample(void *type, int64_t count) {
    int64_t now = RhGetAllocatedBytesForCurrentThread(), since = now - last;
    last = now;
    uint32_t flags = *(uint32_t *)type;
    int64_t size = *(uint32_t *)((char *)type + 4) + (flags & 0x80000000u ? count * (flags & 0xffff) : 0);
    size = (size + 7) & ~7;
    int64_t weight;
    if (size >= BIG) {
        // It is not in the buffer: it counts for itself, and what came before it for the next sample.
        weight = size;
        pending += since > size ? since - size : 0;
    } else {
        pending += since;
        if (!threshold) threshold = next_threshold();
        if (pending < threshold) return;
        weight = pending;
        pending = 0;
        threshold = next_threshold();
    }
    struct stack s;
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    s.head[0] = t.tv_sec * 1000000000ull + t.tv_nsec;
    s.head[1] = syscall(SYS_gettid);
    s.head[2] = (uint64_t)type;
    s.head[3] = size;
    s.head[4] = weight;
    s.head[5] = 0;
    _Unwind_Backtrace(step, &s);
    pthread_mutex_lock(&lock);
    if (file) fwrite(&s, 8, 6 + s.head[5], file);
    pthread_mutex_unlock(&lock);
}

void *__wrap_RhpGcAlloc(void *type, uint32_t flags, intptr_t count, void *frame) {
    void *result = __real_RhpGcAlloc(type, flags, count, frame);
    if (file && result) sample(type, count);
    return result;
}

void __wrap_RhAllocateNewArray(void *type, uint32_t count, uint32_t flags, void **result) {
    __real_RhAllocateNewArray(type, count, flags, result);
    if (file && *result) sample(type, count);
}

void __wrap_RhAllocateNewObject(void *type, uint32_t flags, void **result) {
    __real_RhAllocateNewObject(type, flags, result);
    if (file && *result) sample(type, 0);
}
