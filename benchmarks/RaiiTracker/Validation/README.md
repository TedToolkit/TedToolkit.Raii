# Batch validation, tiered PGO and Native AOT

[Registration and lifetime tables](Results/Validation.md) · [Wins and allocation summary](Results/Comparison.csv) · [Per-environment data](Results/Validation.csv) · [Cold probes](Results/Cold.csv) · [Optimized JIT bodies](Results/Jit.csv) · [Weak lifetime probe](Results/Witness.csv) · [Test counts](Results/Evidence.csv)

## Public use

Use the [example program](Smoke/Program.cs) or the [library guide](../../../README.md). The same API works in JIT and Native AOT applications. Pass `tracker.TrackRange(first, second)` in C# 13 or later, `tracker.TrackRange(items)` for an existing interface array, or `tracker.TryTrackRange(items.AsSpan(), out int processed)` to handle a concurrent disposal. Keep strong references through cleanup. All E strategies are internal experiments. No additional overload or public wrapper is required.

## Decision from this run

Keep B32 in the public package. On the tiered JIT matrix the best registration strategy varies with the concrete types. Relative changes below are the medians of 32 matched comparisons per row, covering four runtimes, two GC modes, two PGO settings and both tracker finalizer settings. Negative means less time.

| 32 guards | E1 | E2.1 | E2.2 | E2.3 | E3 | E5 | E6 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Direct alternating | 0.00% | +2.18% | −14.41% | −6.13% | −9.14% | −19.43% | −20.00% |
| Direct synchronous | +15.14% | −2.11% | −4.78% | +6.84% | +2.24% | −12.79% | −8.31% |
| Direct asynchronous | −14.89% | −26.07% | −25.41% | −20.52% | −20.42% | −32.29% | −31.14% |
| Explicit state | +0.28% | +0.06% | −17.79% | −10.77% | +10.36% | +5.32% | −8.86% |
| From | −0.20% | −0.40% | −19.06% | −12.05% | +9.45% | +6.79% | −6.02% |
| 32 custom types | +17.29% | −1.45% | +0.78% | +10.50% | +7.80% | +11.31% | +11.88% |

E2.2, E5 and E6 win all 32 registration comparisons with 32 direct alternating guards. As array length grows from 32 to 4096, E5's relative saving falls from 20.84% to 3.87%. The explicit state and custom type results show the cost of checking the two ordinary callback types on misses. An application with frequent custom guards may see regressions. The optimized method also grows. On .NET 11 with tiered PGO off, the B core is 655 bytes, E2.2 is 745 and E5 is 818. Unchanged data layout cannot establish an unchanged total resident footprint.

The [weak lifetime probe](Balanced/Witness.cs) replaces the caller's first array slot from the next item's interface getter and forces collection before the call returns. It deliberately violates the usual recommendation to keep the input stable. It tests temporary liveness, not a permanent leak. The original object survived 0/25 observations in B, E1, E3 and E5, compared with 25/25 in E2.1, E2.2 and E6. Even a temporary representative can change observable lifetime. E2.3 uses local type references and JIT liveness can still vary. The measurements cover .NET 8 and 11 Workstation with PGO on/off and .NET 11 without tiering.

The [JIT records](Results/Jit.csv) count static call sites, not calls executed per item. E2.2 has no separate `GetType` call in any sampled optimized body. E2.3 retains a call. The .NET 8 PGO-on diagnostics report Dynamic PGO and .NET 11 reports Synthesized PGO. Both PGO-off diagnostics report no PGO data. The Native AOT benchmark used one Workstation heap and 28 Server heaps. Compare policies within each run. The additional production smoke tests publish and run all four frameworks.

## Cross-checks and limitations

In the 32-argument mixed case, E5 changes lifetime cost by +5.31% under BenchmarkDotNet and −8.11% in the rotating replay. E6 changes it by +1.68% and +0.10% respectively. E2.2 changes it by −2.42% and −7.94%. The spread across processes is large. For example, E5 wins 8/16 BDN groups and 9/16 rotating groups. These measurements do not establish a reliable end-to-end speedup. For registration alone, native .NET 11 yields −31.68% for E5 and −29.13% for E6 across the two GC modes and two finalizer settings. The native comparison has fewer configurations and greater timing noise.

For the tiered JIT runs at 32 mixed arguments, B32 with PGO enabled takes 18.93% less registration time than with it disabled on Workstation and 8.76% less on Server. The E5 deltas are −10.66% and −10.15%. Run order and machine load can affect these differences. Do not compare absolute nanoseconds between suites. The median of the matched percentage changes is calculated independently of the displayed median times.

All registration medians for warmed batches up to 32 reported zero managed bytes per guard. Tracker and storage sizes were 40 + 32 bytes on x64 and 24 + 16 on x86, including after a 4096-guard overflow check with no retained tail. Each implementation has its own thread-static holder in the experiment process. None adds an instance field or a permanent per-type cache. Native handle storage and temporary stack space are outside the managed allocation metric. E2.3 retained the first guard in 5/25 observations in the exceptional weak-lifetime probe. GC liveness can depend on generated code even without an explicit guard cache.

Each of 18 x64 JIT configurations passed 116 official tests and 813 regression tests with zero skips. The first unload fixture loaded the entire TUnit test assembly a second time and failed to unload. The final fixture isolates the [plugin guard](Plugin/PluginGuard.cs) in its own assembly. Its context unloads on all 18 runs. The archive includes the first fixture log. The probe does not identify which part of the original test assembly kept it alive. In total 4,752 four-writer races passed across 18 JIT, two AOT and two extra x86 configurations. The extra x86 layout and behavior runs use .NET 10 and 11 Workstation. Production DLLs match the pre-experiment SHA-256 values for all four targets.

## The experiment

[Generate.ps1](Variants/Generate.ps1) copies the [same tracker implementation](../../../src/TedToolkit.Raii/RaiiTracker.cs) under separate names. It specializes validation at build time. A switch or a delegate inside the registration loop would add overhead to every item. The generator checks its source anchors and leaves all seven variants in a separate unpackageable assembly. Direct call sites are generated by [Calls.ps1](Calls.ps1). [Data.cs](Data.cs) constructs strongly rooted inputs, including 32 closed custom guard types that are statically visible to the AOT compiler.

| ID | Change compared with B32 |
|---|---|
| B | Original interface span, sync type test before async, 32-item lock chunks |
| C | [Typed entry control](../Batch/Entry.cs). Array cases have a separate prebuilt entry array |
| D4 | [Previous overload control](../Overloads/Variants/Overloads.cs). Concrete arguments select typed entries, existing interface arrays select B |
| E1 | Async type test first |
| E21 | Reuse one checked object's exact type within the current chunk |
| E22 | Keep two representatives. Replace the older slot on a miss |
| E23 | Store two `Type` references instead of two guard references |
| E3 | Recognize the two sealed ordinary `Defer` types, then fall back to B |
| E5 | E3 plus direct state reads only for those two known types |
| E6 | E5 plus E22 on the remaining types |

On a miss, the E paths use the same validation as B. They test null and unsupported types at the same position before checking tracker state. The original accepted prefix remains intact. Tracker state and self checks still precede the call to a custom `IRaiiGuard.IsDisposed`. The generator copies the lock, retry, compaction, weak handle and overflow logic unchanged. E21, E22 and E6 can hold a representative until its last use **within a chunk**. In particular, a reentrant caller overwriting an array slot could observe a longer temporary lifetime. E23 can materialize runtime type objects. No variant caches type identifiers across calls or stores bare runtime pointers.

## Reading the results

- The main table covers .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1 on Windows x64. Both GC modes and both PGO settings contribute equally. The `flat` (.NET 11, no tiering) and `native` (.NET 11 Native AOT) sections are separate controls. The last section pairs identical policies across PGO modes. Per-environment values include nanoseconds per guard, quartiles, managed bytes per guard and comparisons against B, C and D4.
- Workstation uses one heap and Server uses four for the JIT tests. Dynamic heap adaptation is disabled. The runner checks the runtime mode and heap count. Both `on` and `off` use tiered compilation and a zero call counting delay. Each stage uses a fresh process for each runtime, GC and profile. CoreCLR can use synthesized profiles even when tiered PGO is enabled. The diagnostic run records the JIT's own labels.
- [Pairs](Program.cs) pins the Windows measurement thread to logical processor 4. Each shape and tracker finalizer option uses three warmup rounds and ten timed rounds, rotating the ten policies through every position. Each round has at least one call and otherwise uses floor(1536 / arity) calls. Only registration is timed, including the common delegate, no-inline wrapper, indexed arguments, span construction and locking. Setup, disposal and result checks occur outside. The `pairedVsB` column compares the same rounds. Cold probes measure one first call before warmup and include startup effects. B and C share a tracker, so there is no independent cold C observation.
- Sync, Async and Mixed use real expanded argument expressions of lengths 1, 2, 3, 4, 8, 16 and 32. Mixed begins with sync. Array uses alternating `IRaiiGuard[]` inputs up to 4096. Grouped and Random change order. State uses explicit integer state with static callbacks. From wraps a disposable resource. Types1 through Types32 cycle over distinct custom synchronous classes. State, From, Grouped, Random and Types use the array entry point. At length 4 the Types32 case can only visit the first four types.
- [BenchmarkDotNet](Bdn.cs) 0.15.8 uses InProcessEmit and Monitoring with six warmups and twelve retained measurements of 32,768 guards. It measures creation, batch registration and disposal with the tracker finalizer enabled. Async callbacks complete immediately. Arrays are reused. The C control fills typed entries during lifecycle measurement for array shapes. BDN reports short iterations. The first B case in particular shows startup effects. [Balanced](Balanced/Program.cs) reuses the binary-identical BDN workload with five warmups and ten order rotations to check those effects. The BDN allocation measurements and current-thread allocation deltas cover different scopes. Timing differences of a few percent can be noise.
- [Regression](Regression/Adapt.ps1) duplicates all existing tests for seven E trackers, changing only the namespace and tracker type. The extra [plugin test](Regression/Unload.cs) checks release of a collectible load context. [Checks](Checks.cs) separately exercise prefix handling, mutation during a getter, reimplemented interfaces, validation after disposal, weak collection, retries, overflow and four-writer races. [Layout tests](ReflectionChecks.cs) measure allocated sizes and inspect retained arrays outside the timed processes. Reflection for those checks and the collectible plugin belongs to the JIT tests. The Native AOT executable runs the behavior and race checks without those reflection probes. Analyzer exclusions for deliberately invalid lifetime patterns apply only to test and timing projects. The production library and smoke consumer retain their AOT analyzers.
- Native AOT uses a separate compilation for each GC mode. Dynamic code must be disabled. The program checks `GCSettings.IsServerGC` at startup. Native heap counts may differ from the JIT configuration. There is no tiered PGO switch for these native runs.

## Reproduction

Run from the Raii root using PowerShell 7.2+, the repository SDK (tested with 11.0.101), all four runtimes, Native AOT compiler packages, MSVC x64 and the Windows SDK. Choose an unused directory. With all packages cached, `-Offline` is also available to the build and publishing scripts.

```powershell
$lab = 'benchmarks/RaiiTracker/Validation'
$run = 'output/validation-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& "$lab/Verify.ps1" $run -Snapshot
& "$lab/Run.ps1" $run -Stage Build
foreach ($stage in 'Pairs','Bdn','Balanced','Check','Tests','Regression') {
    & "$lab/Run.ps1" $run -Stage $stage
}
& "$lab/Run.ps1" $run -Stage Disasm -GCMode workstation -Framework net11.0,net8.0
& "$lab/Run.ps1" $run -Stage Witness -GCMode workstation -Framework net11.0,net8.0
& "$lab/SummarizeJit.ps1" $run
& "$lab/Verify.ps1" $run
& "$lab/Publish.ps1" $run
& "$lab/Publish.ps1" $run -Lab -Framework net11.0
& "$lab/Publish.ps1" $run -Lab -Framework net11.0 -Server
dotnet benchmarks/RaiiTracker/Reports/bin/Release/net11.0/Reports.dll validation $run
& "$lab/Pack.ps1" $run
```

The [reporter](../Reports/Validation.cs) checks every expected series and round. The `registration` subcommand also works with only JIT Pairs output. To replay a full archive, build the reports project and pass its extracted `measurements` directory to `validation`. The archive contains the generated sources, measured managed binaries, raw observations, BDN exports, environment stamps, native publication logs and assembly listings. Native executables can be rebuilt with [Publish.ps1](Publish.ps1).
