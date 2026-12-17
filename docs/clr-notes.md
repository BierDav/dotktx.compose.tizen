# Notes

## tizen-kotlin-hello

- DotKt names C#-visible members exactly as in Kotlin (camelCase methods, `get_x` for `val x`); a C#
  class can implement a Kotlin interface directly (`hello.LabelHost`). Top-level functions are on `<File>Kt`.
- DotKt.Stdlib 0.9.37 + DotKtX.{Coroutines 0.9.16, AtomicFU, AndroidX.Compose.Runtime 0.1.4} use exactly
  three .NET 9+ APIs (see `net8-compat.md`); everything else binds on .NET 8 after lowering assembly
  reference versions.
- A test host targeting a specific runtime needs `RollForward=LatestPatch`, not `Disable`. `Disable`
  requires the exact `x.y.0` runtime.
- The GitHub API is shared by all agents and gets secondary-rate-limited. CI therefore also pushes its logs
  to `ci-results/*` branches, which `git fetch` can read over SSH.
