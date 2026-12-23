// NativeAotArmel.targets links this into every library for a TV.
//
// .NET stops its threads for a garbage collection with the first real-time signal. A TV's process has a second .NET, the TV's own, which
// uses the same one. Each handles the signal and passes it on to the other, and the TV's then crashes on a thread that isn't its own:
// it notes "nothing pending" in a thread object that isn't there (docs/clr-notes.md, "Two .NET runtimes in one process").
// So this library's .NET takes the next signal. It asks the C library for the number of the first one, with this function, and the linker
// prefers the one in here. Nothing outside the library sees it.
__attribute__((visibility("hidden"))) int __libc_current_sigrtmin(void) {
    return 35; // the C library says 34
}
