# Registration on performance and efficiency cores

The [bulk registration study](../BulkScan/README.md) uses [this frozen C6](../BulkScan/Parent.cs.txt) as its parent. This page records the earlier C6 decision.

[Production](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Eight references](Results/FinalPooled.csv) · [JIT](Results/JitFinalPooled.csv) · [Five layouts](Results/LayoutSummary.csv) · [Replay](Replay.ps1)

## Decision

Use **C6**. The first sweep favored Mix79, but its optimized JIT loop grew from 811 to 1,517 bytes with PGO disabled. A second sweep with 16 implementations put C6 first by the weighted time metric. Against FuseTailInline it measured −2.70% overall, −1.84% on ordinary mixed Defer, −4.00% on first registration and −1.01% on periodic input. These four-block [selection results](Results/SelectPooled.csv) guided the choice. Use the separate full rotations below to assess it.

On a reusable slot, the existing path updates its weak handle directly. On a miss, Native AOT reaches the primary writer through a single call site in `AppendMiss`. C6 lets the compiler inline the write at that site. JIT has additional call sites in its registration loops. A non-inlined `AddPrimary` wrapper keeps the writer out of those loops. The runtime feature test is constant for the tested compilers. The primary write has one source implementation inside the private `GuardEntries` type. There are no new public members, fields, caches, allocations in the hot path or dependencies on runtime object layout.

Validation, callback order, processed-prefix accounting, locking, compaction, retry and finalization are unchanged. A negative count still rejects insertion. Only successful compaction refreshes the index. The first write still checks the swapped primary array for allocated slots. Overflow storage stays outside the cache. [Regression cases](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) cover two simultaneous owners, skipped entries before the first live registration, a null tail, a preserved prefix and reverse release. The [Native AOT smoke test](../Validation/Smoke/RecoveryChecks.cs) exercises the same ownership boundary on .NET 8 through 11.

## Native AOT

[18-block results](Results/FinalRank.csv) by core and collector against the parent, in percent. [Per-input comparisons](Results/FinalComparison.csv) give nanoseconds, paired changes and block wins. Plain, first, periodic and polymorphic registration were the primary goals. C6 did not win every family or the complete composite.

| Core | GC | Plain | First | Periodic | Prefilled tails | P16x32 | Spill | Scan | Sizes | Shared four | Score |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| P | Workstation | −2.34 | −3.07 | −1.10 | −0.76 | −1.33 | +0.78 | −0.40 | +0.94 | +1.83 | −1.35 |
| P | Server | +1.32 | −1.28 | +1.48 | +1.52 | −1.96 | +0.95 | +6.17 | +4.60 | +2.49 | +2.43 |
| E | Workstation | −0.03 | −3.40 | −2.99 | −1.67 | −1.45 | +1.80 | +10.96 | +14.75 | +3.02 | +1.10 |
| E | Server | −0.82 | −3.42 | −3.16 | −2.47 | −1.58 | −0.37 | −5.00 | +7.70 | −0.18 | −0.59 |
| Both | Both | −0.48 | −2.80 | −1.46 | −0.85 | −1.58 | +0.79 | +2.75 | +6.88 | +1.78 | +0.39 |

Versus [Mix52](Results/FinalPooled.csv), Workstation plain registration was 1.34% faster on P and 1.23% faster on E. Server was within 0.03% of Mix52 on both cores. This run did not reproduce the prior Workstation gap or the full earlier Server lead. The parent versus C6 comparison on P Server is a real concern in this dataset. All three API point estimates favor the parent, and C6 won just four of 18 blocks. The four-writer test and sizes also warrant separate consideration. On E Workstation the 33, 129 and 4,096 item changes were +19.98%, +16.54% and +6.36%.

[Method accounting](Results/Methods.csv) gives 216 + 321 bytes for the old miss handler and primary writer, and 506 bytes for the combined AOT handler. Total tracker code falls from 4,304 to 4,273 bytes. The PE text section drops by 32 bytes in both collectors. The generic loop remains 555 bytes, with 160 decoded instructions, 31 branches and seven static stack references. [Static instruction positions](Results/Branches.csv) and [decoded code](Results/Native.asm.txt) describe linked layout. They do not measure dynamic branches or processor stalls.

[Allocation and memory](Results/FinalResident.csv) cover 36 separate processes per implementation, core and GC. The combined tracker and entry owner still allocate 72 bytes. Median timed hot and pulse allocations were zero. The median AOT managed heap stayed the same or fell. The median working set changed by −364 to +98 KiB and private bytes by −612 to +178 KiB across configurations. No new retained data structure was introduced. The measurements cannot rule out small process-level increases.

## Layout and large-batch cross-checks

A startup-only [probe](../Footprint/Layout.ps1) with 0, 4, 13, 37 or 73 arithmetic steps shifts the linked executable. The package range starts at RVA 0xDDA0, 0xDFE0, 0xE040, 0xE160 and 0xE300 respectively. These are five addresses but only two offsets modulo 64, and all starts are 32-byte aligned. A line-crossing count is a static diagnostic. The experiment cannot isolate a particular microarchitectural cause.

The [five layouts](Results/Sensitivity.csv) use three implementations with two copies and six balanced blocks per core and collector. [Across 20 cells](Results/LayoutSummary.csv), C6 won 14 against FuseTailInline for ordinary registration (−0.96%) and 16 against Mix52 (−0.72%). Against Mix52 the Workstation change was −1.97% on P and +0.89% on E. The E Workstation regression has not disappeared in all layouts. First registration improved by 3.08% against FuseTailInline. The earlier +1.44% layout result used a different executable and processor sample, so these are new paired comparisons.

A [12-block three-way repeat](Results/Holdout/FinalPooled.csv) reused the verified binaries after publication activity subsided. Against FuseTailInline, C6 took 1.85% less time on plain, 2.82% less on first registration, 1.08% less on periodic input and 0.78% less on the composite. B3 took 1.28% more time on plain and 0.61% more on the composite. Four writers changed by +0.44% for C6. The size regression repeated at +6.23%, concentrated on [E Workstation](Results/Holdout/FinalRank.csv) at +23.02%. Its [33, 129 and 4,096 item changes](Results/Holdout/FinalComparison.csv) were +28.75%, +39.61% and +14.11%. A different core and fewer subjects changed the magnitude. This is a limitation for bulk workloads. We chose C6 for ordinary hot registration, first use of warm slots, periodic input and smaller AOT code. The parent remains competitive for large batches and P Server.

## JIT and first use

Against FuseTailInline the [nine-host rotation](Results/JitFinalRank.csv) measured +2.13% for plain registration, +0.40% for first registration, +0.89% on periodic input, +0.06% for four writers and +0.22% on the composite. Against Mix52 it measured −2.45% for plain and −2.60% overall. To investigate order and warm-up sensitivity, [fresh paired hosts](Results/Shipping/Pairs.csv) ran only the control or production method after a training pass on the same logical processor. Each pair used alternating order over 18 blocks. Both results are shown in percent against FuseTailInline.

| Core | GC | PGO | Nine hosts | Fresh pair | Pair wins |
|---|---|---|---:|---:|---:|
| P | Server | Off | +2.42 | −2.87 | 15/18 |
| P | Server | On | −2.93 | +0.13 | 9/18 |
| P | Workstation | Off | +1.86 | −3.25 | 13/18 |
| P | Workstation | On | +5.82 | −2.28 | 14/18 |
| E | Server | Off | +7.24 | +0.27 | 8/18 |
| E | Server | On | +0.33 | −0.16 | 10/18 |
| E | Workstation | Off | −1.26 | −0.08 | 9/18 |
| E | Workstation | On | +3.96 | +0.31 | 8/18 |

The largest slowdown did not repeat under the paired protocol. The separate [BenchmarkDotNet](Results/Shipping/Bench/Paired.csv) Count_Plain changes ranged from −0.35% to −0.13%, with all four intervals spanning zero. Across all seven BenchmarkDotNet workloads, including partial caches, the aggregate was +1.07%. The evidence is consistent with a strong harness or warm-up effect. It does not establish a general JIT speedup. [Full lifecycle](Results/Shipping/Checks.csv) across the six runtime modes averaged +0.05% for a full cycle and +0.08% for registration. Individual stress runs varied considerably.

[JIT tracing](Results/Shipping/JitMethods.csv) sums the observed unique Tier1 and FullOpts method bodies. With PGO disabled the optimized loop stayed at 811 bytes and 30 static stack references. The write helper also reached Tier1 separately during warm-up, raising the observed total from 4,829 to 5,225 bytes. PGO changes method promotion and code shape, so compare [method counts](Results/Shipping/JitSizes.csv) before interpreting totals. [Eager](Results/Eager/JitSizes.csv) adds AggressiveOptimization on the wrapper. That brings the PGO-off total down to 4,836 bytes, but [fresh-process first use](Results/TouchMedian.csv) took 2.60–3.02 ms instead of C6's 2.31–2.54 ms. The parent took 2.15–2.30 ms. We kept C6 given the cost of eager compilation. First use includes compilation of the first one-element registration after construction. This is distinct from the hot first-slot benchmark.

The [initial JIT memory run](Results/JitMemoryMedian.csv) showed an 8-byte difference in managed heap size. [Reusing the same binaries with equal-length paths](Results/JitMemoryAlignedMedian.csv) removed it in all four configurations. After a full collection, both used 240,568 bytes with PGO off and 240,872 bytes with PGO on. Median private bytes were lower in all four configurations. Median working set moved both ways, with a largest increase of 44 KiB. These are process snapshots. They cannot guarantee an identical resident set for every application.

## How to read the measurements

* Negative percentage changes mean shorter elapsed time. The eight references are FuseTailInline (`Before`), Mix52, Mix48, SplitLocal, M4, L2, G5 and Mix1 (`Legacy`). `Package` is generated from the shipping source, with the type renamed for the harness. In the exploratory JIT screen only, Package is an A/A copy of FuseTailInline.
* The Windows x64 .NET 11.0.1 runs use the two efficiency classes in [Topology.csv](Results/Topology.csv). The primary AOT run uses logical processor 4 in {0,2,4,6} and 24 in {24,25,26,27}. JIT uses 8 in {8,10,12,14} and 20 in {20,21,22,23}. The layout repeat uses E20 in {20,21,22,23}, and the three-subject AOT repeat uses E16 in {16,17,18,19}. Both use P4. E24 data from the two supplemental runs were excluded because they overlapped each other on that processor. The entire E side of both repeats was run again with disjoint masks. The first thread is pinned and workers share their four-core mask. Compare each implementation to controls on the same processor. P and E runs overlapped, as did some builds and other tests on the machine. Concurrent activity, power limits and scheduling affect latency. Serialized replay can give different values.
* Every isolated Native AOT implementation has two independent builds for each GC. [Linked images](Results/Linked.csv) record executable, text and linked range hashes. [Method hashes](Results/Methods.csv) match the selected candidate and production in both GCs. The 216 main builds include 39 requested variants, six extra combinations, eight controls and production. The four additional layout sets add 48 builds. Each image runs a correctness check before timing. PGO on and off refer to tiered JIT only.
* [Screen](Results/ScreenPooled.csv) uses two mirrored blocks per core and collector. [JIT screen](Results/JitScreenPooled.csv) covers all requested variants with one shared-host pass per configuration. [Selection](Results/SelectRank.csv) uses four mirrored blocks. These passes include substantial build noise and incomplete position rotation. [Final AOT](Results/FinalImages.csv) uses 18 blocks per core and collector. Each of the 18 original or replica processes occupies every position once. A complementary pair reverses order and alternates the collector. [Final JIT](Results/JitFinalImages.csv) rotates nine subjects across nine positions in each of eight core, GC and PGO combinations.
* [Hot](../HotRange/Matched.cs.txt) rotates TrackRange, TryTrackRange with discarded count and TryTrackRange with consumed count. Plain is 32 alternating synchronous and asynchronous Defer guards. First is one synchronous or asynchronous guard with warm storage. [Pulse](Pulse.cs) uses the counted API with 12 periodic patterns, two uniform inputs, a deterministic shuffle and 31 prefilled tails. A and B denote ordinary sync and async guards. Guard construction, verification and release are outside the timestamp pair. [Spill and scan](../Spill/Measure.cs.txt) include 31 through 4,096 items, 32 and 128 slot scans and three four-writer inputs. The [overlap report](Results/WriterOverlap.csv) helps distinguish simultaneous writers from serialized scheduling. The allocation column for writers is a placeholder. See the overlap files for the actual secondary metric.
* Each timing cell is the median of its rounds. Final hot and pulse use 24 rounds. Final spill and writers use 24 AOT or 16 JIT rounds. AOT takes the geometric mean of the two copies, then pairs each input with its control in the same block. Families use geometric means within a block. Tables report the median of block ratios and equal-weight geometric means across core and GC configurations. The score weights plain three times, periodic and shared writers twice, each other available family once. Sizes in the score use 33, 129 and 4,096. Individual sizes remain in the comparison files. The detail file reports medians of times separately from the median paired change.
* [AOT intervals](Results/FinalIntervals.csv) and [JIT intervals](Results/JitFinalIntervals.csv) resample nine whole units 4,000 times per configuration. A unit is a forward and reverse block together on AOT or a full position block on JIT. The three-subject holdout uses six paired units. These percentile ranges summarize run variability on one machine. They do not account for selection, other machines or all process interactions. The rank tables also give the median absolute plain difference between copies as absAA and absBB. Small point estimates inside the noise deserve caution.
* [BenchmarkDotNet](Results/Shipping/Bench/Paired.csv) supplies a separate in-process paired check with seven workloads, nine measured rounds and four JIT configurations. [Rounds](Results/Shipping/BenchRounds.csv) include allocation and elapsed time. These workloads have their own setup and allocation scope. The process, compiler and layout controls above use the custom C# harness. [Lifecycle results](Results/Shipping/Checks.csv) cover complete cycles, release by size, writers and sustained pressure in the shared host. This last pass is sensitive to scheduling and GC timing.

[Test totals](Results/Shipping/Tests.csv) cover 215 cases on the primary target and 215 each on four cross-target builds. See [Native smoke](Results/Shipping/Smoke.txt), [compaction and retry probes](Results/Shipping/Probes.txt), [candidate and shared-host validation](Results/Shipping/Validation.csv), [screen JIT sizes](Results/JitSizes.csv) and [screen AOT rankings](Results/ScreenRank.csv).

## Candidate definitions

All transformations run at build time in [Variant.ps1](Variant.ps1) against [the frozen parent](FuseTailInline.cs.txt). Separate source forms can produce the same machine code. The recipes below define the labels in this directory.

| Family | Variants in numeric order |
|---|---|
| A1–A8 | Post-test loop, explicit back edge, while loop, early skip, descending remaining count, checked-loop byref read, explicit terminal break, common result exit |
| B1–B7 | Inverted sync check, async first, direct skip to next, shared append label, outlined fallback block, shared unsupported label, non-inlined type validation |
| C1–C6 | Direct first miss, direct primary misses, early primary branch in miss handler, cached-array helper, local cache swap and direct slot zero, inline primary writer only at the AOT miss site |
| D1–D6 | Common rejection, primary-first miss layout, separate overflow growth, generic locked helper, shared state read after type validation, aggressive primary inlining on both runtimes |
| Mix69–Mix74 | A1+B3, A2+B4, A4+B5, A1+C1, A2+C3, B4+C5 |
| Mix75–Mix80 | A8+D2, A2+B4+C1, A4+B5+C3, A2+B4+D1, A1+B3+C5+D6, A2+B4+C3+D1 |
| Lean, LeanExit, LeanLoop, LeanBack, LeanReverse, LeanCheck | B3+C6, A8+B3+C6, A1+B3+C6, A7+B3+C6, async-first B3+C6, B7+C6 |

## Replay

Run PowerShell 7.2 or later on Windows x64 with the repository SDK, cached NuGet dependencies, Native AOT packs for .NET 8–11, MSVC and the Windows SDK. Use fresh output folders. Check [Topology.ps1](Topology.ps1) before replay on another CPU. Adapt the processor masks and matching checks in [Analysis.cs](Analysis.cs), [Replay.ps1](Replay.ps1), [Jit.ps1](Jit.ps1) and [Touch.ps1](Touch.ps1) together.

```powershell
$lab = './benchmarks/RaiiTracker/BranchLayout'
& "$lab/Topology.ps1"
& "$lab/Replay.ps1" output/replay-branch output/replay-release -Results output/replay-tables
```

The FirstItem Native and Analysis projects already belong to the solution. The scripts reuse those projects and the existing BenchmarkDotNet host. No benchmark or experimental code is compiled into the library. The checked-in tables retain cell medians, comparisons, positions, hashes, traces, memory samples and verification summaries. Binaries, local timing logs and intermediate compiler output stay under the ignored output roots.
