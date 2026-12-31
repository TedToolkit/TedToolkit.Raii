# Direct arguments for RaiiTracker

[Results by GC mode](Results/Direct.md) · [Per-runtime medians and quartiles](Results/Direct.csv) · [Compiler matrix](Results/Consumers.csv) · [JIT summary](Results/Jit.csv) · [Concurrency checks](Results/Checks.csv)

## Recommendation

Keep the existing B32 entry points. Both prototypes improve the cost of registering many concrete arguments. Both also reject calls accepted by B32. The prototypes and their support types live only in the benchmark projects.

The [variant generator](Variants/Prepare.ps1) copies the [production tracker](../../../src/TedToolkit.Raii/RaiiTracker.cs) and the [C control](../Batch/Entry.cs) into a separate assembly. The [call generator](Generate.ps1) compiles consumers against that assembly. The [overloads](Variants/Overloads.cs) use the same prefix counting, 32-item lock boundaries, weak handles, cache, cleanup and retry paths as B. The typed path retains the null check. It avoids B's runtime test of each interface value against the two supported guard classes. Its one-reference entry has implicit conversions only from those classes.

| Policy | Call form |
|---|---|
| Single | One explicit `Track` per child |
| B | `TrackRange(params ReadOnlySpan<IRaiiGuard>)` |
| C | Explicit `TrackEntries(params ReadOnlySpan<RaiiGuardEntry>)` |
| D3 | Non-params B instance method plus a typed params extension |
| D4 | Both params overloads as instance methods with priority 1 on the typed overload |

Both prototypes keep `TryTrackRange(span, out count)` and add `TryTrackRange(out count, params …)` for typed arguments. Only the experimental DLL contains the extra types, methods and .NET 8 priority attribute shim.

## What changed in the measurements

- With mixed direct arguments at 4, 8, 16 and 32, each prototype beats B for registration in all 16 configurations at each size. At 32, D3 and D4 reduce registration time by 16.80% and 17.16%. Including creation and disposal reduces the advantage to 3.91% and 5.37%. D4 wins 8/8 whole-lifetime comparisons against B at 32. The order between D3 and D4 varies by shape and runtime.
- At 32 synchronous arguments the registration reductions are 16.05% and 10.51%. At 32 async arguments they are 20.23% and 19.87%. The async callbacks return completed values. These measurements cover the framework overhead with no external I/O.
- At one argument, use `Track`. At three mixed arguments, the whole-lifetime medians rise by 3.11% and 0.71%. Even four mixed arguments show opposite whole-lifetime directions across GC modes. Small changes are sensitive to timing noise.
- Existing interface arrays and spans use B for both variants. At 32 the measured registration times rise 2.72% and 3.61% for arrays, 1.80% and 1.73% for spans. There is no typed conversion benefit. With a collection expression of 32 concrete guards, D3 uses B (+2.50%) and D4 uses C (−16.37%).
- 133 checked callers per target have the expected binding and no `newarr` in IL. All 532 x64 Workstation JIT listings lack separate calls to the extension or implicit conversions. Temporary stack space and instruction count still matter. For example, the .NET 11 mixed 32-argument callers use 2,219 bytes of native code for B, 2,207 for D3 and 2,183 for D4.

## Compatibility and memory

[Consumers.ps1](Consumers.ps1) compiles 13 expressions for each of B, D3 and D4 against all four targets in C# 12, 13 and 14 language modes. The 468 rows include expected failures. They use one Roslyn installation with language switches. Historical compiler builds may behave differently.

- In C# 13 and 14, direct concrete arguments use C in both prototypes. Direct `IRaiiGuard` variables fail in D3. D4 falls back to B, including the runtime check for unsupported implementations.
- Both reject `TrackRange(a, null!, a)` with CS0037. A typed null compiles and the same prefix is registered before the exception. C# 12 callers can already pass a collection expression to B. D4 makes `[a,b]`, `[]` and `default` ambiguous in that mode (CS0121).
- The unmodified suite passes 116 tests per x64 environment. The [regression project](Regression/Regression.csproj) runs both copies of the suite against the measured variant DLL, 232 tests per environment. [Adapt.ps1](Regression/Adapt.ps1) changes the namespace and tracker type and casts the single literal null to `RaiiGuard`. The generated negative fixtures exclude the lifetime analyzer. The original tests and library retain their analyzer settings.
- [Behavior](Behavior.cs) and [race checks](Checks.cs) cover weak collection, mixed LIFO, duplicates, errors, reentry, retry, cache reuse after overflow, forced partial registration and concurrent disposal. The x64 matrix has 2,048 four-writer races and 768 forced prefix cases. Additional x86 Workstation checks on .NET 10 and 11 bring totals to 2,560 and 960.
- Measured tracker and storage owner sizes are 40 + 32 bytes on x64 and 24 + 16 on x86 across all three tracker types. The typed entry occupies one pointer. Each variant reuses the original per-thread cache design with a 32-slot primary buffer. No variant adds a retained buffer or instance field. The comparison process loads all variants together and has separate statics for each. These checks do not bound process working set or JIT memory.
- All 2,128 warmed registration medians show 0 managed bytes per guard. Allocation estimates for the entire lifecycle match across policies in 164 of 168 groups. The remaining four differ by at most one byte per guard. Creation, cold cache allocation and native handle storage are outside the registration allocation figure.

## Measurement

Windows x64, .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1. Each stage uses a fresh process for each runtime and GC mode. The runner verifies one heap for Workstation and four for Server. Dynamic heap adaptation and tiered compilation are disabled. These are single-writer timings. The concurrent tests check correctness.

[Timings.cs](Timings.cs) selects a non-inlined call stub before the measurement. Direct calls expand 1, 2, 3, 4, 8, 16 or 32 individually indexed typed arguments. Mixed starts with a synchronous guard and alternates. At one it is equivalent to Sync. The additional registration shapes use 4 and 32. Compare against the controls in this run since the earlier batch experiment used a different dispatch path.

- Pairs times registration including the delegate, indexed loads, argument materialization, dispatch and locking. Tracker creation and disposal are outside each timed call. Five warmup rounds precede 15 measured rounds (16 for interface variables), each with 3,072 guards per policy. Policy order rotates on logical CPU 4. Both tracker finalizer settings are tested. The raw `cycle` diagnostic includes clocks and verification.
- BenchmarkDotNet 0.15.8 uses InProcessEmit, Monitoring and MemoryDiagnoser. The tracker finalizer is enabled. Each of 105 cases per environment runs four warmup and twelve measured iterations of 24,576 guards including creation, registration and disposal. Root arrays are preallocated. Outliers are retained. BDN warns of short iterations, so small differences should be treated cautiously.
- The [reporter](../Reports/Overloads.cs) checks 42,064 timed observations and emits 2,968 rows. `ns` and `B` are per guard. The summary uses the median of per-configuration percentage changes relative to the corresponding B median. `pairedVsB` separately uses matching rounds. A win counts a lower median and does not establish statistical significance.

## Reproduce

Use the Raii repository root, the repository SDK (tested with 11.0.101), all four runtimes and PowerShell 7.2 or newer. The compiler matrix needs a host with C# 14 Roslyn support. Use a fresh output directory. Run diagnostics separately from timing.

```powershell
$lab = 'benchmarks/RaiiTracker/Overloads'
$run = 'output/overloads-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& "$lab/Run.ps1" -OutputDirectory $run
& "$lab/Validate.ps1" -OutputDirectory $run
& "$lab/Regression/Run.ps1" -OutputDirectory $run
& "$lab/Consumers.ps1" -OutputDirectory $run
& "$lab/Disassemble.ps1" -OutputDirectory $run
dotnet benchmarks/RaiiTracker/Reports/bin/Release/net11.0/Reports.dll overloads $run
& "$lab/Pack.ps1" -OutputDirectory $run
```

`Run.ps1` accepts `-Offline` with a populated package cache and separate `-Stage Build`, `Check`, `Pairs` and `Bdn` runs. Use `-Framework net11.0` for a focused run. The combined report and archive require all four targets. `Validate.ps1 -Baseline <directory>` additionally verifies pre-run DLL hashes named `net8.0.before.sha256` through `net11.0.before.sha256`. The archive includes generated callers, measurement binaries, raw logs, JIT output and summaries. To replay the report after extraction, build the Reports project and pass the extracted `measurements` directory to the `overloads` command.
