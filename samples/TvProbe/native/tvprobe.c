/*
 * libtvprobe.so: what only native code can find out about the TV. Built with the soft-float calling
 * convention (arm-linux-gnueabi) against glibc 2.17, so it loads on any Tizen that has ld-linux.so.3.
 *
 * Checks that may be fatal (running code from fresh memory) happen in a forked child whose fault handlers
 * end only the child: the app sees a result, never a crash.
 */
#define _GNU_SOURCE
#include <errno.h>
#include <pthread.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/syscall.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define API __attribute__((visibility("default")))

/* 1: floats travel in core registers (armel), 2: in VFP registers (armhf), 0: not 32-bit ARM. */
API int tvp_float_convention(void) {
#if defined(__arm__) && defined(__ARM_PCS_VFP)
    return 2;
#elif defined(__arm__)
    return 1;
#else
    return 0;
#endif
}

/* The host compares these with its own arithmetic. Mixed types, so a shifted register shows. */
API double tvp_mix(float a, double b, int32_t c, float d, int64_t e) {
    return a + b * 2 + c * 4 + d * 8 + (double)e * 16;
}
API float tvp_addf(float a, float b) { return a + b * 2; }

typedef double (*tvp_callback)(float a, double b, int64_t c);
API double tvp_call_back(tvp_callback f) { return f(1.5f, 2.25, 1LL << 40); }

struct thread_call { tvp_callback f; double result; };
static void *thread_main(void *p) {
    struct thread_call *c = p;
    c->result = tvp_call_back(c->f);
    return NULL;
}
/* Calls back from a thread the .NET runtime has never seen, as a NativeAOT library's threads will. */
API int tvp_call_back_from_thread(tvp_callback f, double *result) {
    pthread_t t;
    struct thread_call c = {f, 0};
    int e = pthread_create(&t, NULL, thread_main, &c);
    if (e) return -e;
    pthread_join(t, NULL);
    *result = c.result;
    return 0;
}

/* Thread-local storage in a library loaded with dlopen (NativeAOT libraries depend on it). */
static __thread int tls_value = 7;
static void *tls_main(void *p) {
    *(int *)p = tls_value; /* a fresh thread sees the initial value */
    return NULL;
}
API int tvp_tls(void) {
    pthread_t t;
    int other = -1;
    tls_value = 8;
    if (pthread_create(&t, NULL, tls_main, &other)) return -1;
    pthread_join(t, NULL);
    return other == 7 && tls_value == 8;
}

/* ---- executable memory ---- */

#if defined(__arm__)
static const uint32_t code[] = {0xe3a0002a, 0xe12fff1e}; /* mov r0, #42; bx lr */
#elif defined(__aarch64__)
static const uint32_t code[] = {0x52800540, 0xd65f03c0};
#elif defined(__x86_64__) || defined(__i386__)
static const uint8_t code[] = {0xb8, 42, 0, 0, 0, 0xc3};
#else
#error "no test code for this architecture"
#endif

#define STEP_MAP 1000     /* + errno: the memory could not be mapped */
#define STEP_PROTECT 2000 /* + errno: it could not be made executable */
#define STEP_FAULT 3000   /* + signal: mapped, but running it faulted */
#define STEP_FORK 4000    /* + errno */
#define STEP_TIMEOUT 5000

struct report { volatile int value; };
static struct report *shared;

static void on_fault(int sig) {
    if (shared) shared->value = STEP_FAULT + sig;
    _exit(0);
}

static void *no_map(int err) { errno = err; return MAP_FAILED; }

/* mode 0: one mapping that is writable and executable. 1: writable first, then executable (W^X).
 * 2: the same pages mapped twice from a memfd, one writable and one executable. */
static int exec_child(int mode) {
    long page = sysconf(_SC_PAGESIZE);
    void *w, *x;
    if (mode == 2) {
#ifdef SYS_memfd_create
        int fd = (int)syscall(SYS_memfd_create, "tvprobe", 0);
#else
        int fd = (int)syscall(385 /* arm */, "tvprobe", 0);
#endif
        if (fd < 0 || ftruncate(fd, page)) return STEP_MAP + errno;
        w = mmap(NULL, page, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
        if (w == MAP_FAILED) return STEP_MAP + errno;
        x = mmap(NULL, page, PROT_READ | PROT_EXEC, MAP_SHARED, fd, 0);
        if (x == MAP_FAILED) return STEP_PROTECT + errno;
    } else {
        int prot = PROT_READ | PROT_WRITE | (mode == 0 ? PROT_EXEC : 0);
        w = x = mode > 2 ? no_map(EINVAL) : mmap(NULL, page, prot, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
        if (w == MAP_FAILED) return STEP_MAP + errno;
    }
    memcpy(w, code, sizeof code);
    if (mode == 1 && mprotect(x, page, PROT_READ | PROT_EXEC)) return STEP_PROTECT + errno;
    __builtin___clear_cache((char *)w, (char *)w + sizeof code);
    __builtin___clear_cache((char *)x, (char *)x + sizeof code);
    int (*f)(void) = (int (*)(void))x;
    return f();
}

/* 42: works. Otherwise one of the STEP_ values above. */
API int tvp_exec(int mode) {
    struct report *r = mmap(NULL, sizeof *r, PROT_READ | PROT_WRITE, MAP_SHARED | MAP_ANONYMOUS, -1, 0);
    if (r == MAP_FAILED) return STEP_FORK + errno;
    r->value = STEP_FAULT;
    pid_t pid = fork();
    if (pid < 0) {
        int e = errno;
        munmap(r, sizeof *r);
        return STEP_FORK + e;
    }
    if (pid == 0) {
        static const int faults[] = {SIGSEGV, SIGBUS, SIGILL, SIGTRAP, SIGABRT, SIGSYS};
        sigset_t none;
        struct sigaction sa;
        shared = r;
        memset(&sa, 0, sizeof sa);
        sa.sa_handler = on_fault;
        for (unsigned i = 0; i < sizeof faults / sizeof *faults; i++) sigaction(faults[i], &sa, NULL);
        sigemptyset(&none);
        sigprocmask(SIG_SETMASK, &none, NULL);
        r->value = exec_child(mode);
        _exit(0);
    }
    int status, waited = 0;
    pid_t got;
    while ((got = waitpid(pid, &status, WNOHANG)) == 0 && waited < 3000) {
        struct timespec t = {0, 10 * 1000 * 1000};
        nanosleep(&t, NULL);
        waited += 10;
    }
    /* got < 0: somebody else reaped the child (ECHILD); its report still counts. */
    if (got == 0) {
        kill(pid, SIGKILL);
        waitpid(pid, &status, 0);
        r->value = STEP_TIMEOUT;
    } else if (got > 0 && WIFSIGNALED(status)) {
        r->value = STEP_FAULT + WTERMSIG(status);
    }
    int v = r->value;
    munmap(r, sizeof *r);
    return v;
}

/* The largest address range that can be reserved in one piece, in MB (a .NET GC heap starts like this). */
API int tvp_reservable_mb(void) {
    for (int mb = 3072; mb >= 64; mb -= 64) {
        size_t size = (size_t)mb << 20;
        void *p = mmap(NULL, size, PROT_NONE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_NORESERVE, -1, 0);
        if (p != MAP_FAILED) {
            munmap(p, size);
            return mb;
        }
    }
    return 0;
}
