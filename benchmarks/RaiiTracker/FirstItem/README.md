# First registration and Native AOT dispatch

[Frozen C4 source](../CompactRange/C4.cs.txt) · [Candidate screen](Results/ScreenSummary.csv) · [Isolated builds](Results/IsolatedSummary.csv) · [Five-process selection](Results/ConfirmSummary.csv) · [Production comparison](Results/Comparison.csv)

This study preserves the implementation at 449ef12. See the [dual-build range comparison](../CompactRange/README.md) for the next iteration.

## Decision

Keep Mix1 on JIT and ship C4 on the Native AOT path. The JIT tests of the alternatives failed to show a repeatable win across both PGO modes. The implementation uses the existing `RuntimeFeature.IsDynamicCodeSupported` branch. No API, instance or static field, lock boundary, primary capacity, or overflow policy changed.

C4 recognizes the two sealed guard types used by ordinary Defer before checking the general base types. This lets the compiler read their disposal state directly. For any other valid class, including one that reimplements `IRaiiGuard`, the interface getter still runs. Check the owner's state before calling the getter, then read the count after it returns. A negative count after reentrant disposal fails the unsigned threshold check. Only an already allocated handle below the scan threshold can take the direct path. A miss may repeat a failed slot check in the existing append helper. It never repeats the user getter. Keeping this fallback preserves the original compaction and allocation logic.

The call site stays the same.

```csharp
await using var owner = new RaiiTracker(enableFinalizer: false);
using var sync = RaiiGuard.Defer(static () => { });
await using var asyncGuard = AsyncRaiiGuard.Defer(static () => default);
owner.TrackRange(sync, asyncGuard);
await owner.DisposeAsync();
```

The tracker uses weak references. The local guards above remain live through their own using scopes. An empty batch still succeeds, and errors still preserve the accepted prefix.

## Selection

The [single-candidate confirmation](Results/ConfirmSummary.csv) ran five fresh processes per GC and policy. Each executable contains one tracker type named PackageTracker, including controls. Percentages are elapsed time relative to Mix1. Negative means faster.

| AOT policy | First | Remaining 31 | Warm 16 shapes | Cold 16 shapes | Warm Plain | Score |
|---|---:|---:|---:|---:|---:|---:|
| A/A twin | +0.08% | +0.33% | +5.76% | −2.25% | +3.02% | +1.61% |
| C2 | −7.38% | −37.12% | −2.43% | −1.07% | −37.65% | −13.59% |
| C4 | −8.04% | −40.97% | −7.63% | −0.70% | −42.74% | −16.63% |
| Prefix | −6.50% | −35.87% | −1.68% | +4.51% | −37.36% | −11.92% |
| Fused | −6.99% | −41.65% | −5.82% | +6.06% | −42.71% | −14.59% |

The score is the geometric mean of four elapsed-time ratios with equal weight for the first call, warm group, cold group and warm Plain. Plain is also present in the group averages, giving ordinary Defer extra weight. No size penalty enters the score. Selection also checked general inputs. Mix8 led one isolated sweep but cost 13.07% on P16x32 there and 19.57% in the shared screen. Mix5 incurred 11.29% on isolated P16x32. The repeated finalists test favored C4 over both variants that switch to a generic suffix at the first miss.

## Production validation

The [three-process paired comparison](Results/TrialsSummary.csv) measured the shipped source against Mix1. Entries are changes in elapsed time. First combines synchronous and asynchronous one-element calls. Warm and cold cover 16 shapes with equal weight.

| Collector and runtime | First | Warm | Cold | Plain | Warm A/A |
|---|---:|---:|---:|---:|---:|
| Workstation PGO off | +0.32% | +0.24% | −0.20% | +0.53% | −1.63% |
| Server PGO off | −0.75% | +0.07% | +0.13% | −0.71% | +1.47% |
| Workstation PGO on | +1.10% | −0.82% | −0.46% | +0.66% | −2.35% |
| Server PGO on | −2.35% | −0.32% | +0.36% | +0.79% | −4.41% |
| Workstation AOT | −8.50% | −11.72% | −2.40% | −38.89% | −0.96% |
| Server AOT | −9.07% | −11.58% | −4.21% | −38.62% | −4.04% |

The four JIT warm deltas were smaller than the absolute within-mode A/A changes. No JIT improvement is claimed. Workstation PGO-off emitted the same 828-byte hot method and 31 explicit stack references in all three copies. On AOT the 32-element Plain improvement is considerably larger than the observed A/A variation. On inputs with no exact Defer hit the extra type checks can cost time. In the first [four-way run](Results/FinalSummary.csv) State and From were 7.45% and 6.14% slower on AOT. The three-launch repeat gave −3.30% and +1.30% respectively. The fast path is workload dependent.

### Separate production binaries

The [15-launch comparison](Results/Comparison.csv) measures freshly published executables. Each uses the same policy name and one implementation. Before and Twin have identical range hashes. The production range hash matches the C4 finalist under each GC.

| Native AOT | Sync first | Async first | First combined | Tail31 | Warm Plain per 32 | Plain A/A | Warm group | Cold group | P16x32 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Workstation | −1.69% | −8.89% | −4.53% | −40.85% | 308.2 → 183.6 ns (−40.87%) | +8.10% | −3.89% | +0.75% | +3.39% |
| Server | −5.09% | −15.39% | −9.51% | −40.00% | 312.1 → 172.7 ns (−44.92%) | −0.12% | −5.60% | +0.95% | +5.31% |

Plain beat Mix1 in every launch pair. Its median change against Legacy was −40.52% on Workstation and −39.45% on Server. The synchronous first-item ranges crossed zero on both collectors. The asynchronous first call improved in every pair. The 31-item results suggest most of the batch savings come after initial cache acquisition. Generalization is limited. The warm group A/A deltas were +17.54% and +0.69%, respectively. P16x32 A/A measured +12.02% and +7.21%. The observed polymorphic slowdown warrants attention even though its magnitude is smaller than this control variation. The isolated cold result is slightly slower than Mix1 and faster than Legacy in aggregate. Keep the shared and standalone results separate.

The [isolated memory medians](Results/ShippingFootprint.csv) moved by +8 B of managed heap on each collector. Working set increased by 40 KiB on Workstation and 400 KiB on Server, and private bytes by 16 KiB and 108 KiB. The range path introduces no retained objects. This experiment does not establish identical process residency.

### Other workloads and code size

The [28 paired BenchmarkDotNet cases](Results/Bench/Paired.csv) averaged +1.22% on JIT against Mix1. The [wider checks](Results/Checks.csv) gave +1.12% across the cold API grid and −0.38% across the four-writer scenarios. Single-call registration and disposal were untouched. The −0.86% lifecycle and −6.58% sustained deltas in that run cannot be attributed to the new range loop.

The tracker plus handle holder still allocate 72 B. There are no new fields, persistent tables or retained arrays. In the shared-host memory runs the median post-drain managed heap matched Mix1 for each configuration. The last observed JIT method totals stayed at 4,972 B with PGO off and 8,356 B with PGO on. The isolated AOT tracker grew from 4,032 B to 4,194 B. Its range grew from 460 B to 622 B, and static inner-loop stack references stayed at zero in the shared-host trace. We accepted the 162 B increase for speed. The shared-host map counts 4,206 B for the candidate because placement also affects code size. Working set includes runtime and OS noise and does not prove an exact zero delta.

## What was measured

* `Before` is [Mix1 at 1e12685](Native/Mix1.cs.txt). `Twin` is an independent copy for A/A testing. `Legacy` is the [pre-reservation tracker](../LifetimeCost/Native/Before.cs.txt) from 3dcff69. `Package` is an extra copy of Mix1 in Screen and the shipping source in Final, Trials and Shipping.
* [Screen](Results/ScreenCells.csv) covers all 29 candidates plus four controls in one executable per mode. Registration order alternates and rotates. The 12 measured rounds follow warmup. [Isolated](Results/IsolatedMemory.csv) covers all candidates, two additional prefix experiments, Before, Twin and Legacy in separate executables for each GC. Each Windows x64 Native AOT publish uses a separate object directory. The runner checks the ILC map and behavior before accepting the executable.
* [Final](Results/FinalSummary.csv) runs four policies for 32 paired rounds. [Trials](Results/TrialsSummary.csv) repeats the matrix in three fresh processes per mode. [Shipping](Results/ShippingSummary.csv) launches a separately compiled production executable and the standalone controls in 15 fresh processes per GC. The two collectors run Native AOT without a tiered-PGO switch. The four JIT configurations use tiered compilation with PGO on and off. A/A differences reflect timing, process and layout variation. Small differences should be treated as inconclusive.
* In the shared matrix, each cell is the median of paired round ratios. Across isolated binaries each cell is the ratio of independent time medians within one launch pair. The summaries use geometric means across inputs and configurations, then the median across launches. [Comparison](Results/Comparison.csv) keeps each input's median times, range of launch ratios, control deltas and allocation. Ratio medians can differ from the quotient of the displayed medians.
* [First.cs](Native/First.cs) times `TryTrackRange` with the count consumed. First is the geometric mean of one synchronous and one asynchronous single-item call on fresh owners after filling the thread cache. Second times one asynchronous item after a separate untimed synchronous registration. Tail31 times 31 items after that same prefix. These are separate API calls including lock and timestamp overhead. They do not time individual instructions inside a batch. The Plain size sweep covers 1, 2, 4, 8, 16, 32, 33, 64, 128 and 4,096 entries.
* The [warm and cold matrix](../HintLayout/Native/Matrix.cs) times `TrackRange` with 32 items. Warm registration uses a fresh owner after cleanup. Cold blocks register 128 owners before cleanup, so at most one gets the cached primary. Plain alternates ordinary synchronous and asynchronous Defer. Sync and Async measure them separately. State uses a stateful synchronous overload with a static callback. From wraps a stream. DeepPair, P16x32, Period3 and ABThenPair cover deep inheritance, polymorphism, periodic input and a distribution change.
* [BenchmarkDotNet](Results/Bench/Paired.csv) checks seven cold inputs in each JIT configuration using 3 warmups, 9 measurements and 192 alternating pairs of 128 owners per measurement. The outer clock includes cleanup. Paired timestamps isolate registration. AOT and the split measurements use the same standalone C# runner across modes.
* [Checks](Results/FinalChecks.csv) cover 28 API cases, 15 lifecycle sizes through 16,384, four load sizes with three 131,072-item windows, and four concurrent writers. Timings exclude correctness checks. The regression tests include a mutating interface getter and a null after accepted items. At the 32- and 64-item thresholds a subsequent append scans the previous guard, which legitimately invokes the getter again.
* [Trace](Results/TraceCode.csv) measures the full optimized JIT range body or the AOT range method. Stack counts use explicit RBP/RSP memory operands, excluding LEA, over the whole JIT method or AOT inner loop. These static counts include locals and exclude implicit push/pop effects. They cannot count dynamic spills. [Code](Results/Code.csv) uses the separate memory workload's last observed JIT bodies or map totals. The [isolated footprint](Results/ShippingFootprint.csv) uses 15 launches per executable and [shared-host footprint](Results/MemoryMedian.csv) uses seven fresh processes per policy. Memory is sampled after draining a separate workload, outside timed registration.

## Candidate key

[Generate.ps1](Native/Generate.ps1) uses checked source substitutions. Different source variants can compile to the same instructions, especially when a change only affects the other runtime.

| Family | Changes in numeric order |
|---|---|
| A1–A5 | Isolate thread-cache acquisition, directly set the first cached handle, defer subtraction past rent, separate initial sizing from resize, isolate all first-slot initialization |
| B1–B5 | Straight-line append before scan, move scan preparation out of line, remove the general validation result temporary, merge count and index increment, return immediately on reuse |
| C1–C5 | Sealed sync check, both sealed checks, factor fallback validation, fuse the slot hit with the two checks, non-inlined fallback append |
| D1–D5 | Consume typed references within each branch, group the three type-cache locals, split suffix entry, suppress append inlining, isolate append after scan |
| Mix2–Mix4 | A2 + A3, B3 + B4, both combinations together |
| Mix5–Mix6 | Direct C2 validation with a merged loop tail, C4 + C5 |
| Mix7–Mix9 | Mix4 with C2, Mix4 with C4 + C5, Mix4 with D1 + D2 |
| Mix10 | Separate runtime choices. The exploratory row uses D2 and C2. The selected pairing is Mix1 and C4, measured again as Package. |
| Prefix, Fused | Transfer the first non-ordinary item and its suffix to RemainingLocked. Fused also inlines the slot hit. |

## Reproduce

Use PowerShell 7 on Windows x64 with MSVC, SDK 11.0.101, the .NET 11.0.1 runtime and cached NuGet packages. The lab used BenchmarkDotNet 0.15.8, four Server heaps and timing affinity 0x154500. Adjust CPU masks for your machine. Keep both output directories fresh and retain their object files, matching PDBs and maps.

```powershell
$lab = 'benchmarks/RaiiTracker/FirstItem'
$screen = 'output/first-screen-replay'
$final = 'output/first-final-replay'
$variants = @(foreach($f in 'A','B','C','D'){foreach($i in 1..5){"$f$i"}})
$variants += @(2..10 | ForEach-Object {"Mix$_"})
$ids = @('Before','Legacy','Twin','Prefix','Fused','C2','C4','Mix10','Mix5','Mix7')
$ids += @($variants | Where-Object {$_ -notin $ids})
& "$lab/Run.ps1" $screen -FrozenScreen -Stages Build,Trace,Screen
& "$lab/Publish.ps1" $screen -Ids $ids
& "$lab/Solo.ps1" $screen -Ids $ids
& "$lab/Solo.ps1" $screen -Stage Confirm -Ids Before,Prefix,C2,Legacy,Fused,Twin,C4 -Trials 5
& "$lab/Run.ps1" $final -Stages Build,Trace
& "$lab/Publish.ps1" $final -Ids Package
& "$lab/Run.ps1" $final -Stages Final,Trial1,Trial2,Trial3,Bench
& "$lab/Solo.ps1" $final -Stage Shipping -ControlRoot $screen -Ids Before,Package,Legacy,Twin -Trials 15
& "$lab/../LifetimeCost/Inspect.ps1" $final -HostFolder host -ResultsPath "$lab/Results" -Policies Before,Twin,Package
& "$lab/Report.ps1" $screen $final
```

The original screening build and some independent compiles ran concurrently on disjoint CPU masks. The standalone ranking runs followed all candidate builds. For a quieter replay run the steps sequentially. Rerun Trace for the affected mode if the parser detects incomplete Tier1 output.
