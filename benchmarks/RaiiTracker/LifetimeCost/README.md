# Tracker allocation, release and sustained throughput

This study freezes Package at [3733a5d](../HintLayout/Native/Prior.cs.txt) so the original comparisons can still be rerun. The [follow-up](../HintLayout/README.md) measures the current implementation.

[Production tracker](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Comparison tables](Results/Comparison.md) · [Candidate matrix](Results/Screen/Summary.csv) · [Confirmed sizes](Results/Confirm/Sizes.csv) · [Sustained load](Results/Confirm/Pressure.csv) · [Paired BenchmarkDotNet](Results/Bench/Paired.csv)

## Decision

Package uses A2 and a bounded C2 hint with a correction for short batches. It keeps the public overloads, the monitor and the weak-handle ownership protocol. The first accepted live item in a chunk can reserve its remaining capacity on a primary cache miss. A single registration starts at four. A 32-item chunk can skip the 4, 8 and 16 slot arrays. No later element or getter is read ahead. The exact accepted prefix remains visible when callbacks, exceptions or reentrant disposal intervene.

The size hint can temporarily overestimate the number of live registrations. A short-lived owner may hold a larger array until cleanup. The thread cache still owns at most one array of up to 32 slots. When a speculative upper half is unused, cleanup checks the entire tail for handles before shrinking. Compaction can leave holes before allocated slots. If shrinking would lose a handle or allocation fails, normal disposal releases the array instead. Overflow stays unpooled. The finalizer still locates its allocated prefix independently of the owner.

The first implementation, [Drop](Results/Drop/Paired.csv), simply discarded an oversized array. In the reentrant partial case the first 15 guards registered, then the sixteenth getter closed the owner. Discarding the array made the next owner allocate another 32 slots. Keeping the useful 16-slot prefix eliminates this recurring allocation. The [regression tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) inspect a fresh thread's cache across seven boundaries and exercise a failing first chunk followed by 4,096 live registrations and a retry.

### Results against the previous PR commit

| GC and compilation | 7 focused cold cases (BDN) | 28 cold cells | 4,096 disposal | 4,096 total | Sustained, all sizes |
|---|---:|---:|---:|---:|---:|
| Workstation, PGO off | −11.28% | −5.12% | −0.64% | −0.94% | −0.90% |
| Workstation, PGO on | −6.61% | −2.29% | −0.97% | −0.29% | −0.12% |
| Server, PGO off | −5.10% | −3.56% | −0.03% | +0.09% | +0.07% |
| Server, PGO on | −3.96% | −2.46% | −1.83% | −1.46% | −0.53% |
| Workstation, Native AOT | — | −2.89% | −0.11% | −0.13% | +0.30% |
| Server, Native AOT | — | −4.16% | −1.65% | −2.10% | +0.01% |
| Geometric mean | −6.78% | −3.42% | −0.87% | −0.81% | −0.19% |

Full 32-item registrations went from 571.50 to 277.81 allocated bytes per owner in the cold block. Partial P16x4 stayed at 224 B. Server with PGO disabled measured −6.53% for plain Defer with `TryTrackRange(items, out _)` and +0.04% for the partial case. The same-code control measured +0.07% overall. This changes the measurement design and baseline relative to the earlier +5.52% result. The figures cannot be subtracted directly.

### Deterministic cleanup and sustained throughput

The development tracker defers weak-reference reclamation to the runtime. Package immediately frees up to 4,064 overflow handles in a successful 4,096-item cleanup. No experiment here removes that obligation. [Isolated handle-loop measurements](../HandleCosts/Program.cs) help explain the cost. This study measures the entire disposal phase and cannot assign exact nanoseconds to the runtime's handle table.

| Items | Disposal vs development | Isolated total vs development | Sustained vs development | With final drain vs development |
|---:|---:|---:|---:|---:|
| 32 | −8.14% | −44.54% | −51.13% | −54.41% |
| 128 | +28.58% | −21.76% | −35.94% | −43.33% |
| 4,096 | +117.10% | +13.54% | −19.64% | −28.03% |
| 16,384 | +124.17% | +15.70% | −37.09% | −37.97% |

The first measured reversal of isolated total time lies between 1,024 and 2,048 items. At 4,096, tracker allocation fell from 262,720 B to 63,752 B relative to development and stayed equal to Before. In the Workstation PGO-off sustained test a typical window had five Gen0 and four Gen1 collections versus eight and seven for development. The Server PGO-off window recorded one Gen0 collection on both, with 109.02 versus 134.17 ns per item. There are meaningful differences between a single latency-sensitive shutdown and repeatedly creating, registering and releasing groups. Forced final drains provide a sensitivity check and are excluded from the main throughput measure.

### Costs and alternatives

* [Mix9](Results/Best/Paired.csv) reduced the seven-case JIT aggregate by 7.53% against Before. Package reduced it by 6.78% and was slightly faster in both Server modes. The [AOT maps](Results/NativeBodies.csv) give 5,208 tracker bytes for Mix9 versus 4,066 for Package. Maintaining a second path that transfers pending ValueTasks and failed indices was hard to justify for this mixed result. The pure registration timers normally exclude cleanup, so a difference in that metric alone cannot prove the benefit of splitting disposal.
* [Repeated warm registration](Results/Comparison.md#fresh-processes) cost 2.48% more across six configurations, with no managed allocation during registration. Four writers cost 0.29% more. The largest warm aggregate regression was 4.62% with Server PGO off. Plain warm Defer regressed 11.04% on Server AOT and 12.11% on Workstation AOT. Applications that mostly reuse full thread-local arrays should weigh these costs against cold allocation savings.
* A [chunk-length control](Results/Chunk.csv) replaced the decreasing count with an invariant length for each loop. The warm aggregate was +1.16% versus Before. Plain AOT regressions shrank to 7.50% and 9.73%, but overall AOT went from +1.97% to +2.30% on Server and from +2.64% to +2.90% on Workstation. It also allocates for all 32 slots even if the first 31 entries were skipped. Package keeps the more precise hint.
* [Isolated launches](Results/Memory.csv) measured the same combined tracker and holder allocation of 72 B. There are no new fields or caches. The median post-drain managed heap difference was 0 or 8 B by configuration. Process working set differences ranged from −499,712 B to +212,992 B. Runtime and OS memory vary. These measurements cannot guarantee a zero RSS increase. [Method bodies](Results/Code.csv) grew by 160 B with PGO off, 289 B with PGO on and 270 B under AOT.

### What the measurements cover

* **Before** is [3dcff69](Native/Before.cs.txt). **Development** uses the [aa79737 tracker](../Recovery/Variants/Development.cs.txt) with managed weak references. All use the same child guard implementations. Development has no range API. **Package** compiles the current tracker with only the type name changed for side-by-side measurement. The production assembly is tested separately.
* Negative percentages indicate less elapsed time. Each comparison uses the median of paired per-round ratios within a cell and geometric means across cells. Independently reported time medians need not divide to the reported ratio. Small changes around zero can change sign between processes. The screen is for selection. The three-way confirmation is a separate run.
* Workstation and four-heap Server GC run with tiered compilation and PGO off/on under .NET 11.0.1 Windows x64. Native AOT runs two published executables. Native has no tiered-PGO switch. Affinity was 0x154500. The lab used SDK 11.0.101, BenchmarkDotNet 0.15.8 and the local package cache.

## Experiments

[Generate.ps1](Native/Generate.ps1) emits independent C# types from the frozen tracker. No candidate switch, new field, reflection dispatch or runtime layout dependency is compiled into the library. All 30 range-capable policies run ordering checks, reentrant interruption, real asynchronous suspension and duplicate failed-getter retry checks in every runtime. The older development tracker is a timing control for successful single-item registration only.

| ID | Isolated change |
|---|---|
| A1 | Supply the dense overflow count after successful explicit cleanup. Preserve the independent finalizer scan. |
| A2 | Load the overflow array once before scanning its allocated prefix. |
| A3 | Iterate a bounded span by reference on the known-count path. |
| A4 | Traverse the same prefix with MemoryMarshal and Unsafe.Add. |
| A5 | Split explicit counted release from the defensive finalizer path. |
| B1 | Walk overflow then primary in reverse with one segment selection per array. |
| B2 | Process the synchronous prefix directly. Transfer a pending ValueTask or first failure to the asynchronous continuation. |
| B3 | Isolate failure lookup, recording and retry publication in cold helpers. |
| B4 | Directly dispatch sealed synchronous and asynchronous plain Defer guards. |
| C1 | Use the remaining chunk length at every primary growth point. |
| C2 | Use the remaining length only for an empty primary after borrowing. |
| C3 | Separate first borrow from normal append. |
| C4 | Reserve directly only for a full 32-item first append. |
| D1 | Put limit handling and allocation in the cold append helper. |
| D2 | Move only negative-state rejection and compaction out of line. |
| D3, D3N | Compare default and disabled inlining of append against the forced-inline baseline. |
| D4 | Encourage inlining into callers, including discarded processed counts. |
| Mix1, Mix2, Mix3 | A1+B3+C4, A5+B1+B3+C2+D2, A3+B4+D1+C1. |
| Mix4, Mix5, Mix6 | B2+C2, A2+B3+C4, B1+C2. |
| Mix7, Mix8 | A2+C2, B3+C2. These and earlier speculative C variants discard oversized arrays. |
| Drop, Package, Mix9 | Power-of-two A2+C2 with discard, with safe trimming, then with trimming and B2. |

### Reading the results

* [Screen](Results/Screen/Summary.csv) has 12 rounds per size and grid cell, plus three 131,072-item windows per stress size. Small covers 0 through 32 items. Large starts at 64. The 33-item boundary appears separately in [the detailed table](Results/Screen/Lifetime.csv). The 28-cell [cold grid](Results/Screen/Grid.csv) crosses Track, Discard, Count and Partial with seven input shapes. Each timed block registers 128 fresh owners. These small blocks are sensitive to scheduling and cache history.
* [Paired BenchmarkDotNet](Bench/Program.cs) uses the in-process Monitoring job with three warmups and nine measured iterations, no outlier removal and no forced collections. Each iteration alternates 192 paired blocks in ABBA order, 24,576 owners per side. This preserves the 128-owner cold workload without growing the number of simultaneously live trackers. The outer clock covers both complete workloads including setup and verification. Inner timestamps cover registration only, including reentrant cleanup for Partial. The CSV records both clocks and per-thread managed allocation deltas. The seven focused cells address the original high-variance cases. [Same-code control](Results/Calibrate/Paired.csv) uses Before on both sides with Server GC and PGO off. [Raw paired samples](Results/Bench/Samples.csv) include all rounds. Low and high are observed extremes.
* [Confirmation](Results/Confirm/Lifetime.csv) runs 32 rounds per size after five warmups. A stopwatch surrounds construction, repeated single Track calls and deterministic disposal of prebuilt, strongly rooted synchronous children. Total includes timer overhead. Isolated timings exclude later reclamation of weak-reference wrappers. The shortest sizes are sensitive to timer resolution. [Cold registration](Results/Confirm/Grid.csv) uses 48 rounds per cell.
* [Sustained test](Results/Confirm/Stress.csv) includes child construction, registration, disposal and natural GC for seven windows of 1,048,576 items per size and implementation. It samples the first and last child in each group. The lifecycle test checks every child. The drained column also charges a forced collection, a finalizer wait and another collection after clearing the roots. The pre-window drain is outside the timer. Counts cover natural collections only. Time and allocation columns are per item. Process memory in this shared host includes other policies.
* [Warm and four-writer results](Results/Confirm/WarmAndWriters.csv) use 16 shapes with 32 rounds each. The shared writer benchmark runs 128 batches of 32 against one tracker. Overlap columns restrict comparisons to rounds with concurrent activity on both sides. [Repeat runs](Results/Repeat.csv) launch fresh processes. [Isolated memory trials](Results/Memory.csv) alternate launch order, then warm and drain each process before sampling. [Code size](Results/Code.csv) sums the latest observed JIT bodies in the memory probe, or tracker-prefixed MethodCode entries from each AOT map. These counts depend on workload and compilation. The matrix executable includes all subjects.

## Reproduction

Use PowerShell 7.2+, the pinned SDK, a populated NuGet cache, MSVC and the Windows SDK. Start at the repository root and choose an unused output directory. Change the processor mask on machines with a different topology. Run experiments serially. Use the same compiled output for all stages.

```powershell
$lab = 'benchmarks/RaiiTracker/LifetimeCost'
$out = 'output/lifetime-replay'
& "$lab/Run.ps1" $out -Stages Build,Calibrate -Modes server-off
& "$lab/Run.ps1" $out -Stages Bench,Confirm,Screen,Best
& "$lab/Inspect.ps1" $out
& "$lab/Recheck.ps1" $out
& "$lab/Run.ps1" $out -Stages Drop
& "$lab/Report.ps1" $out
& "$lab/Tables.ps1"

# Optional control using a separate binary. Reset the selector before ordinary builds.
try {
    $env:RAII_HINT_TEST = 'Chunk'
    & "$lab/Run.ps1" output/lifetime-chunk -Stages Build
} finally {
    $env:RAII_HINT_TEST = $null
}
& "$lab/Recheck.ps1" output/lifetime-chunk -OutputFile "$lab/Results/Chunk.csv"
```

The [runner](Run.ps1) checks exit status and the hosts verify the selected GC and runtime. The [analysis](Analysis/Program.cs) validates cell counts and round identities. Raw per-round cycle, grid and stress measurements stay in the chosen output directory. Report generation writes the checked-in CSV tables. The solution includes the Bench, Native and Analysis projects. To rerun the historical 128-owner design, use the [Recovery replay](../Recovery/README.md#replay).
