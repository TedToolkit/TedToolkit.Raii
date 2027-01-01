# Bulk registration and compaction

The [scan dispatch follow-up](../ScanDispatch/README.md) uses the [frozen FirstSync implementation](../ScanDispatch/FirstSync.cs.txt) as its parent. This report records the FirstSync decision.

[Production](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Nine references](Results/FinalPooled.csv) · [By input](Results/ByShape.csv) · [JIT](Results/JitFinalPooled.csv) · [Replay](Replay.ps1)

## Decision

Ship **FirstSync**. It keeps the common first-slot transfer in the Native AOT miss path and takes the same cache inside the non-inlined primary writer on the JIT. The overflow branch, 32-entry primary limit, growth formula and threshold policy stay unchanged. The Native AOT scanner reads the two ordinary sealed Defer types directly, synchronous first. The profiled JIT scan stays on the interface call.

The [shortlist](Results/SelectPooled.csv) put Mix88 first by the overall timing score (−11.45% versus C6), followed by FirstSync (−11.06%). The gap is small for four blocks. FirstSync was faster on the priority [E-core Workstation](Results/SelectRank.csv) size trio (−27.48% versus −26.38%), scale (−13.82% versus −10.12%) and spill (−6.75% versus −3.54%). It also avoids duplicating the scanner after the first hole. DirectSync had the strongest E-core Workstation size trio (−29.99%), but cost 6.44% on periodic input and 17.98% on mixed scans there. The choice favors throughput across sizes and preserves a single scan loop. No candidate won every case.

The production source shares the first-slot transfer between both callers. This folds the duplicate JIT code in the B6 experiment into the B4 source shape. The final rotations time this exact implementation as Package. The four independently linked production text sections match FirstSync for each corresponding GC and copy. The [method hashes](Results/Methods.csv) also match. The JIT figures below use a fresh trace of Package.

## Results

### Native AOT

All numbers below are elapsed-time changes versus C6. Negative values mean faster execution. Size combines 33, 129 and 4,096 items. Scale covers 256 to 8,192. See [per-mode results](Results/FinalRank.csv), [paired intervals](Results/FinalIntervals.csv) and [all inputs and baselines](Results/FinalComparison.csv).

| Core and GC | Size | Scale | Scan | Mixed scan | Ordinary | First | Periodic | Four writers |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| E Workstation | −22.25% | −10.70% | −34.66% | −0.60% | +1.05% | +0.98% | −0.88% | −0.06% |
| E Server | −22.67% | −15.04% | −37.38% | +5.29% | −0.80% | +1.04% | −2.96% | +0.44% |
| P Workstation | −13.35% | −6.36% | −30.30% | +8.99% | +0.55% | +0.76% | +1.66% | −1.75% |
| P Server | −13.48% | −6.97% | −25.30% | +6.44% | +0.01% | −0.07% | +1.06% | −1.26% |
| Equal weight | −18.06% | −9.83% | −32.06% | +4.97% | +0.20% | +0.68% | −0.30% | −0.66% |

The weighted time score improved 10.00% versus C6. Across all 17 sizes time fell 13.29%. Against **FuseTailInline**, the original comparison behind the C6 regression, the size trio improved 18.00% overall and 22.38% on E Workstation. The E Workstation scale group improved 15.64% against that reference. Ordinary Defer and first item were −0.18% and −2.61% versus FuseTailInline across the four modes. The earlier C6 loss did not reproduce at its original magnitude between the two controls in this run. Use the within-run comparisons instead of adding percentages from different runs.

| E Workstation | C6 ns | Package ns | Paired change | Faster blocks |
|---|---:|---:|---:|---:|
| 32 | 266 | 263 | −1.32% | 14/20 |
| 33 | 485 | 367 | −23.46% | 20/20 |
| 65 | 2,188 | 1,422 | −34.19% | 20/20 |
| 129 | 5,333 | 3,568 | −33.43% | 20/20 |
| 256 | 8,349 | 6,811 | −12.99% | 20/20 |
| 1,024 | 31,409 | 28,653 | −8.31% | 20/20 |
| 4,096 | 131,067 | 120,167 | −7.37% | 19/20 |
| 8,192 | 260,404 | 236,530 | −8.13% | 20/20 |

The largest improvements coincide with a scan immediately after a threshold. The E Workstation size interval was −27.25% to −20.00% and the scan interval −39.22% to −31.02%. The first item there cost +0.98% (+0.70% to +2.04%) and ordinary Defer +1.05% (+0.05% to +3.71%). A short registration does not amortize the changed miss path over a scan.

Mixed prefixes can miss both sealed type checks. P Workstation mixed scan cost +8.99% (+5.50% to +11.99%). In [individual inputs](Results/ByShape.csv), ABThenPair cost +8.43%, Period3 +7.54% and P16x32 +4.06% for an append after 32 existing items. A periodic registration into an empty tracker measures a different path. The priority here was large ordinary batches. For a workload dominated by mixed scans, C6 can still be faster.

### JIT and BenchmarkDotNet

Across [eight JIT modes](Results/JitFinalRank.csv), the weighted time change was −0.10% versus C6. Ordinary Defer was +0.05%, first item +1.48%, periodic −0.67%, the size trio +0.94%, 256–8,192 +0.57%, scan −2.12%, mixed scan +2.54% and four writers −0.26%. The E-core Workstation trio measured +0.17% with PGO off and +1.37% with PGO on. These results do not establish a general JIT speedup. The scan optimization targets Native AOT.

The E-core Server PGO-on first item was +3.14% in the main rotation, with a [bootstrap interval](Results/JitFinalIntervals.csv) of +0.06% to +5.58%. A [follow-up](ConfirmFirst.ps1) kept the same CPU, host and GC but ran only the matched inputs, rotating the ten subjects and mirroring each order in a second process. The [six API and guard cases](Results/First.csv) range from −2.16% to +0.12% over ten paired blocks. The initial loss did not repeat. Both sets of results are retained.

The [paired bulk measurements](Results/Shipping/Bulk.csv) registered 33, 129 and 4,096 items with the same median allocations of 56, 2,944 and 63,456 bytes. On Workstation the first BDN host gave opposite signs with and without PGO. The [replication script](Repeat.ps1) launched two more independent hosts per PGO setting on cores 16–19, reversing PGO order. See [all three host medians](Results/Shipping/Workstation.csv) and [individual samples](Results/Shipping/WorkstationRounds.csv). For 33, 129 and 4,096 items the median across the three hosts was −0.26%, +0.54%, +0.50% without PGO and −0.31%, −0.75%, −0.70% with PGO. The single append to 128 entries ranged from −21.57% to +3.68% with PGO. The large initial win did not recur.

### Lifecycle and memory

In the [shared-host checks](Results/Shipping/Checks.csv), a full cycle was +1.03% across six modes, disposal +1.08%, and sustained pressure −0.61% (−0.65% including draining). The Workstation Native AOT cycle cost +4.02%, including +4.64% on disposal. These are secondary runs with shared code layout. They should not be substituted for the isolated registration results.

All 204 [size and mode allocation medians](Results/Allocations.csv) matched the parent. The [owner and entry holder](Results/FinalResident.csv) stayed at 72 bytes. The median managed heap matched within each core and GC pair. Process working-set medians changed by 0 KiB and −8 KiB on E and P Workstation, and +50 KiB and +56 KiB on E and P Server. [Within-block differences](Results/WorkingSet.csv) ranged from −27 to +181 KiB across mode medians, smaller in absolute value than typical same-code copy differences in each mode. This provides no clear evidence of extra retained storage. It cannot guarantee an identical process working set.

## Code size and behavior

| Optimized tracker methods, bytes | C6 parent | Package | Change |
|---|---:|---:|---:|
| JIT, PGO off, both collectors | 5,216 | 5,099 | −117 |
| JIT, Server, PGO on | 7,143 | 6,980 | −163 |
| JIT, Workstation, PGO on | 7,165 | 6,990 | −175 |
| Native AOT, both collectors | 4,273 | 4,436 | +163 |

In the [JIT trace](Results/Shipping/JitMethods.csv), the 387-byte WritePrimary body disappears with PGO off. TryFirst accounts for 264 bytes. The range loop stays at 811 bytes. In the [Native AOT code](Results/Code.csv), AppendMiss shrinks from 506 to 431 bytes (145 to 127 static instructions, 6 to 7 pushes). A separate AddPrimary costs 124 bytes. ScanPart grows from 160 to 274 bytes (59 to 88 instructions). The range loop stays at 555 bytes. The full linked text section grows by 192 bytes under either collector, with the same rounded 4 KiB page count. The two narrowly scoped analyzer exceptions keep the tested branch layout. During integration an early return plus a switch expression produced a 443-byte AppendMiss and a 271-byte ScanPart with different hashes.

No new instance, static or thread-local fields, retained arrays, type caches or handle pools. The cache moves only on the first slot of an empty primary array. Only the two sealed implementations bypass interface dispatch. A custom getter is still called exactly once per visit. A reentrant registration may replace the overflow array. The scan re-reads the field after the getter and tests the ownership sentinel before clearing a slot. Holes are compacted only after the scan succeeds. A failed disposal can publish a retry count outside the lock, so the original snapshot and post-scan reload are preserved.

## Regression coverage

* The Release test project passed all 220 cases on .NET 11. The cross-target project passed 220 on each of .NET 8, 9, 10 and 11. Native AOT smoke runs passed on all four versions. [Mixed getter tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) exercise holes on both sides of the primary boundary, an exception, retry counts and reverse disposal through 4,096 entries. The [AOT checks](../Validation/Smoke/RecoveryChecks.cs) include the same recovery path.
* The [instrumented probes](Results/Shipping/Probes.txt) verify 192 scan cases and a concurrent failure and retry under each .NET 11 AOT collector. [Validation](Results/Shipping/Validation.csv) records the JIT screen and the ten implementations in the shared lifecycle runs. The [replay checks](Check.ps1) validate matrix dimensions, paired sample counts, instance sizes and input coverage.

## Experiments

[Policies](Policies.ps1) and the build-time [writer](Variant.ps1) and [scan](Scan.ps1) transformations produce the following source variants from the [frozen C6](Parent.cs.txt). The parent is called C6Parent in comparison tables, Before in raw files. C6 in this directory denotes the loop experiment. Tail means FuseTailInline, Legacy means Mix1. No strategy selector or benchmark hooks are linked into the library.

| Family | Changes in numeric order |
|---|---|
| A1–A4 | Invert the primary/overflow source order, outline the primary writer, move first array acquisition out of line, outline the overflow writer |
| A5–A8 | Refresh after scanning in a helper, separate post-scan append, return early on a first-slot hit, outline refresh and overflow with a separate primary writer |
| B1–B4 | Single non-inlined primary body with an explicit first call, separate array acquisition, inline the first-slot check and outline cache creation, choose first acquisition only for Native AOT |
| B5–B7 | Outline resize and new-handle allocation, specialize the JIT and AOT call sites through RuntimeFeature, separate acquisition, reuse and storage |
| C1–C3 | Specialize synchronous Defer, specialize both ordinary Defer types, outline the interface fallback |
| C4–C8 | Switch loops at the first hole, outline slot clearing, post-test loop, separate primary and overflow scans, Native AOT only with async-first ordering |
| D1–D4 | Local array, ref slot, bounded Unsafe.Add read, unsigned bounds |
| D5–D8 | Allocate before forming the destination slot, outline capacity calculation, early continue and out-of-line growth block, early return on primary |
| Mix81–Mix86 | A1+A5, A3+B3, A6+B6, A7+B3+B6, A6+D5, A3+A6+B3 |
| Mix87–Mix92 | C2+C8, C2+C4+C8, A6+C8+D5, Mix84+C2, Mix86+C4+D5, Mix84+A6+C2+C8+D5 |
| DirectSync, DirectAsync, DirectLocal | A2+C2+C8, A2+C8, A2+C2+C8+D5 |
| FirstSync, FirstAsync, FirstCold | B6+C2+C8, B6+C8, A7+B3+B6+C8 |

C2+C8 restricts the sync-first specialization to Native AOT. C1 and C2 by themselves also change the JIT scanner. C3 is confined to the shared array scanner. D3 keeps explicit bounds and reacquires the field after user code. The optimized code may be identical for different sources. For example, A2, B1, B2 and FuseTailInline share one linked text hash in the Workstation build. C6Parent and D7 also share a text hash. These provide same-code controls beyond the independent copies. [Inspect the linked images](Results/Linked.csv) and [compare individual assembly listings](Results/Writes.asm.txt).

## Measurement

* The [topology record](Results/Topology.csv) identifies two core classes on this Windows x64 machine. The .NET 11 Native AOT timing thread runs on logical processor 4 in {0,2,4,6} or 24 in {24,25,26,27}. The .NET 11 JIT runs on 8 in {8,10,12,14} or 20 in {20,21,22,23}. Server GC uses four heaps. Tiered PGO on/off applies to JIT. Only compare implementations within a core and configuration. Runs on disjoint masks can overlap and still share power and memory bandwidth. Compilation and publication were separated from selection and final timing.
* Each isolated executable has one tracker implementation, built independently twice per GC, with a hash and correctness check. Both copies are run under the same file name. The [screen](Results/ScreenPooled.csv) comprises all 43 requested variants, six follow-ups and nine controls, two mirrored blocks per core and GC. [JIT screening](Results/JitScreenPooled.csv) covers the 43 requested variants and nine controls in one host plus Package as a duplicate C6Parent. This pass and the [four-block shortlist](Results/SelectPooled.csv) serve for selection. Neither has a complete rotation.
* The [final AOT order](Results/FinalImages.csv) uses 20 blocks, 20 images per core and collector. Each original and its copy visit all positions once with mirrored order and alternating collectors. [JIT hosts](Results/JitFinalImages.csv) rotate the ten implementations across ten positions in each core, collector and PGO combination. [Time per input](Results/FinalComparison.csv) and [JIT detail](Results/JitFinalComparison.csv) record paired ratios and wins. Times are medians per process and shape, then geometric means of copies, paired inside one block. Per-mode changes are medians of block ratios. Ratios of the displayed median times can differ. Aggregation across modes gives each mode equal weight.
* The [spill harness](../Spill/Measure.cs.txt) starts the clock after input creation and prefix setup and stops before disposal and verification. The size grid uses synchronous Defer at 31, 32, 33, 36, 37, 63, 64, 65, 127, 128, 129, 256, 512, 1024, 2048, 4096 and 8192. The size metric preserves the earlier 33, 129 and 4096 comparison. Boundary combines 33, 65 and 129. Scale uses all sizes from 256 upward. Scan appends one element to 32 or 128 entries after disposing none, every eighth or every second. Multi appends after 32 deep polymorphic, period-three or changing inputs. These are end-to-end timed appends including scan and any needed resize. Spill separates additions with and without growth. Team measures three workloads with four writers. [Overlap](Results/WriterOverlap.csv) shows how much workers ran together. Writer allocation columns in the cells are placeholders.
* [Hot](../HotRange/Matched.cs.txt) rotates TrackRange and both uses of TryTrackRange. [Pulse](../BranchLayout/Pulse.cs) adds uniform, periodic, shuffled and prefilled inputs. The final runs take 24 rounds per input except the JIT spill harness which takes 16. Screening uses six sizes, including one scale input, and omits prefilled pulse tails. Scores are geometric means with three votes each for scan and size, two each for plain, first, period and scale, one each for poly, spill, multi and four writers. This intentionally emphasizes large batches. Screen scores are not directly comparable to final scores.
* [AOT](Results/FinalIntervals.csv) and [JIT](Results/JitFinalIntervals.csv) variability intervals use 4,000 resamples of complete forward/reverse pairs or JIT position blocks. AbsAA and absBB summarize median absolute differences between plain copy times. This limits confidence in small changes. The separate [BenchmarkDotNet bulk pairs](BulkPairs.cs) alternate order inside each invocation, with three warmups and nine measured iterations. The outer clock includes lifetime and correctness checks. The paired inner timers isolate registration. [Existing paired workloads](Results/Shipping/Bench/Paired.csv) have a different setup and allocation scope.
* [Native code](Results/Code.csv) uses the emitted map and PDB to locate methods, then Iced to decode the linked bytes. Instruction and stack counts are static. No system-wide performance counter trace was taken. [JIT totals](Results/Shipping/JitSizes.csv) count observed unique Tier1 and FullOpts method bodies. Promotion coverage can differ between runs. [Process memory](Results/FinalResident.csv) is sampled after warm-up, disposal and a GC drain. Owner size includes the entry holder. Working sets are noisy process-level values.

## Reproduce

Use PowerShell 7.2 or newer on Windows x64, with the repository SDK, cached NuGet dependencies, Native AOT packs for .NET 8 through 11, MSVC and Windows SDK. Select masks for the target topology in [Replay.ps1](Replay.ps1), [Jit.ps1](../BranchLayout/Jit.ps1) and the matching [analysis checks](../BranchLayout/Analysis.cs). Run in a fresh shell with new output directories.

```powershell
./benchmarks/RaiiTracker/BulkScan/Replay.ps1 output/replay-bulk output/replay-bulk-tests -Results output/replay-bulk-reports
```

The runner reuses the solution's FirstItem Native, Bench and Analysis projects. It runs each group sequentially by default. Reports retain process hashes, method locations, aggregated cells and paired samples. Binaries and build intermediates stay outside Git.
