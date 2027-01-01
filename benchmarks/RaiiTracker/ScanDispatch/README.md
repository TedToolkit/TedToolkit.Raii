# Native AOT scan dispatch and first-slot registration

[Production tracker](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Sealed async guard](../../../src/TedToolkit.Raii/AsyncRaiiGuard.cs) · [Per input](Results/ByShape.csv) · [AOT](Results/FinalPooled.csv) · [JIT](Results/JitFinalPooled.csv) · [Replay](Replay.ps1)

## Decision

Use **LocalRead** (D5 + B4). After any required compaction the writer keeps the existing entry holder in a local. The sealed async Defer implementation reads the existing task once with volatile semantics and returns true only on successful completion. This is equivalent to the disposed arm of State. A pending, faulted, cancelled or missing task still yields false. The public getter, interface fallback and JIT scan loop remain unchanged. There are no new fields, retained arrays, type caches or pools.

The [AOT shortlist](Results/SelectPooled.csv) favored LocalRead by the weighted score (−2.48% against FirstSync). B3 was second (−1.66%) but changes the getter for every asynchronous guard. The initial favorite Mix104 improved the short custom scan by 10.16% and deep by 8.52%, at the expense of 23.12% on changing distributions and 88 more tracker bytes. Its generic suffix misses the opportunity to resume fast reads when ordinary guards return. The new measurements favor keeping both checks available for every element. This leaves the two type comparisons on a custom item. There is no guarantee of eliminating the cost on all-custom input.

## Production measurements

All entries in this table are changes in elapsed time versus FirstSync. Use the [AOT mode table](Results/FinalRank.csv), [JIT mode table](Results/JitFinalRank.csv) and the [individual AOT cases](Results/FinalComparison.csv) for the ten references. Mixed denotes the original 32-item multi test. The change and deep families use longer prefixes.

| Runtime, core and GC | First | Mixed | Deep | Change | Kind | Scan | Size | Four writers | Weighted |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| AOT E Workstation | +0.63% | −2.81% | −7.36% | −4.95% | −10.52% | −0.66% | −2.20% | −3.72% | −3.43% |
| AOT E Server | −0.50% | +3.95% | −16.48% | −5.19% | −8.75% | −0.25% | −2.17% | −2.70% | −2.37% |
| AOT P Workstation | −0.31% | +1.92% | −2.92% | −0.39% | −0.22% | −1.61% | −1.15% | −1.11% | −0.71% |
| AOT P Server | −0.38% | +0.24% | −2.11% | −1.00% | −2.55% | −1.18% | −0.22% | +0.11% | −0.42% |
| AOT pooled | −0.14% | +0.79% | −7.40% | −2.91% | −5.61% | −0.93% | −1.44% | −1.87% | −1.74% |
| JIT pooled | +1.10% | +2.91% | +1.18% | +1.89% | +2.39% | −0.80% | −0.27% | +0.14% | +0.81% |

**What remains.** On AOT the two E-core score intervals exclude zero, while both P-core score intervals include zero. Only E Workstation improved clearly on the short multi case (−2.81%, interval −5.85% to −0.25%). All four first-item intervals include zero. Synchronous TrackRange first-item times changed by −0.21% on E Workstation and −0.63% on E Server. Ordinary Defer was +0.55% overall and periodic input −0.53%. This result does not show that short multi or first-item regressions have been eliminated.

Against the older **C6Base** in the same [AOT rotations](Results/FinalPooled.csv), the size trio was −19.16%, scan −36.05%, change −37.53%, first −0.75% and short multi +4.68%. Deep scan was +3.09% versus C6Base. The 4.97% in the previous report belongs to a separate run with a different executable and workload mix. Compare implementations within this run instead of subtracting percentages across studies.

The [JIT](Results/JitFinalComparison.csv) scan still calls the interface. The pooled score rose 0.81%, including +5.81% for E Server PGO on (interval +1.11% to +9.27%). In a separate matched-only [first-item check](Results/First.csv) on E Server PGO on, five paired medians ranged from 0.00% to +0.92% and synchronous TrackRange measured −2.38%. These are different warmup conditions. The AOT decision trades a small pooled JIT loss for faster long scans and transitions on AOT.

The [shape table](Results/ByShape.csv) separates cases that move in opposite directions. On AOT, P16x32 took 3.18% less time, ABThenPair 1.90% less and Period3 **2.90% more**. Returning to synchronous guards halfway through 4,096 items saved 4.88%. A single stateful guard at the end changed time by −0.04%.

[BenchmarkDotNet paired measurements](Results/Shipping/Bulk.csv) also show sensitivity to warmup. Server PGO on measured +30.88% on Scan128 and −22.28% on ScanAsync in the same run. The [Workstation repetitions](Results/Shipping/Workstation.csv) with PGO on ranged from −24.63% to +28.53% on Scan128. Size129 was slower across all three Workstation PGO-on runs (median +26.36%). Treat that case as a risk even though the broader JIT size group improved slightly. The [shared lifecycle checks](Results/Shipping/Checks.csv) measured −0.24% across complete cycles, −0.37% under sustained pressure and +0.14% including draining. Native AOT stress changed by +1.95% for Workstation and −1.44% for Server.

## Memory

The [full rotations](Results/FinalResident.csv) retained the same 72-byte owner measurement and equal managed heap medians. All 204 [allocation comparisons](Results/Allocations.csv) matched FirstSync. P Server working set medians were 47,622,144 and 48,721,920 bytes, a 1.05 MiB increase. The [paired block median](Results/WorkingSet.csv) was +172 KiB.

The [memory-only follow-up](Results/ResidentSummary.csv) started [768 fresh processes](Results/ResidentRuns.csv), using 48 blocks of four images per core and GC combination. Each copy occupied each position 12 times. Paired working set medians changed by −104 KiB on E Server, +6 KiB on E Workstation, +26 KiB on P Server and +2 KiB on P Workstation. On P Server the median absolute differences between identical implementations were 1,216 and 932 KiB. Managed heap measurements matched in every block. These measurements show no repeatable increase above copy-to-copy variation. They cannot guarantee an identical OS working set.

## Code size and invariants

| Native AOT method | FirstSync bytes | LocalRead bytes | Static instructions | Push instructions |
|---|---:|---:|---:|---:|
| GenericRange | 555 | 555 | 160 → 160 | 8 → 8 |
| AppendMiss | 431 | 417 | 127 → 123 | 7 → 6 |
| ScanPart | 274 | 257 | 88 → 83 | 6 → 6 |
| All tracker methods | 4,436 | 4,405 | | |

The [tracker sum](Results/Sizes.csv) drops 31 bytes. Section padding and layout leave the [whole host text size](Results/Linked.csv) unchanged at 1,600,584 bytes for Server and 1,351,848 for Workstation. Both GC configurations have independently published original and copy images. The production helper is scoped to the sealed nested type while the experiment used an internal helper on the base. The [ILC method hashes](Results/Methods.csv) matched the selected candidate. The final linked range bytes differed only in [four LEA targets per GC](Results/Relocations.csv), each shifted by 16 bytes. The [comparison](Compare.ps1) rejects other instruction differences. The final runs measure the actual shipping source as Package.

[Observed JIT bodies](Results/Shipping/JitSizes.csv) changed from 5,090 to 5,098 bytes with PGO off, from 6,989 to 6,985 on Server with PGO on, and from 6,989 to 6,991 on Workstation with PGO on. JIT promotion and inlining can change between processes.

The count snapshot still follows the getter. Only a successful scan reloads it. The writer keeps the same monitor, first-slot cache transfer, resize policy and retry behavior. Custom and reimplemented interface getters are called once per visit, and can still throw, change the backing array or initiate disposal. The ownership sentinel is checked before any clearing. Weak handles, finalizer settings, self registration, reverse release order and partial progress semantics are preserved.

[Release tests](Results/Shipping/Tests.csv) passed 225 cases on .NET 11 and 225 cases on each cross-target run from .NET 8 through 11. [Native AOT smoke checks](Results/Shipping/Smoke.txt) passed on all four runtimes. The new [tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) and [smoke cases](../Validation/Smoke/RecoveryChecks.cs) verify getter order, holes and transitions across primary and overflow slots through 8,192 items. The .NET 11 [instrumented probes](Results/Shipping/Probes.txt) covered 192 compaction cases per GC and a concurrent retry publication. See [shared validation](Results/Shipping/Validation.csv), [coverage checks](Counts.ps1) and [measurements](../BulkScan/Check.ps1).

## Candidate definitions

[Generator](Variant.ps1) · [Writer](Writer.ps1) · [Asynchronous getter](Async.ps1) · [Frozen FirstSync](FirstSync.cs.txt) · [Frozen asynchronous base](Async.cs.txt)

Each variant is generated at build time. There is no policy table in the shipping assembly. FirstSync is Before in raw measurements. C6Base is the previous production C6, distinct from the C6 experiment here. Tail means FuseTailInline and Legacy means Mix1. Candidate names in this directory are local to this study.

| Candidates | Changes in order |
|---|---|
| A1–A4 | Carry a miss count across arrays. Exit after one, two or three consecutive misses, or use the first four live targets to exit on at least two misses |
| A5–A8 | Jump to a generic suffix, call a non-inlined suffix, reset the single-loop decision per array, reset every sixteen slots |
| B1–B3 | Compute asynchronous disposal with a property pattern, a local and a conjunction, or an early null return |
| B4–B8 | Dedicated boolean on the sealed async path, outlined async read, shared outlined async read, non-inlined boolean getter, synchronous check with outlined secondary dispatch |
| C1–C4 | Sync-only conditional, sync-only branch, outlined fallback, early continue for a live sync guard after validating ownership |
| C5–C8 | Direct async boolean inside branches, shared outlined dispatch with common cleanup, one-way local switch, sync prefix with interface suffix |
| D1–D4 | Restore the C6 writer, hold exchanged array locally, outline thread cache initialization, separate allocation from transfer |
| D5–D8 | Local entry holder, inline primary write, prefer a first-slot hit, inline the AOT primary writer with shared TryFirst |
| Mix93–Mix97 | D1+B1, then add A1, A2, A5 or A6 respectively |
| Mix98–Mix102 | D2+D3+B1, D2+A5+B1, D3+A7+B1, D6+C8+B1, D7+A5+B1 |
| Mix103–Mix104 | D8+A6+C5, D8+A5+A7+B1. The jump in A5 already resets at each array |

The AOT follow-up combines two primary writers (D1 or D5) with the compact asynchronous read (B4) or outlined asynchronous read (B5). DirectRead and DirectCall use D1, LocalRead and LocalCall use D5. LocalExit, LocalBool, SharedExit, ArrayExit, Outline and Restart use D1 with C7, C7+B1, C7+B6, A7+B1, A7+B6 and A8+B1 respectively. SyncResume and QuickResume always check for sync Defer. After a custom object they skip the async check until a sync match. They use D1+B5 and D1+B4 respectively. ShortResume does the same with D5+B5. Recheck uses D1+B5 and skips both probes for three slots after each miss.

B1–B3, B7 and mixes using B1 substitute the actual getter in each isolated AOT image. The shared JIT screen uses equivalent direct reads at sealed call sites for these candidates, so calls through the common base or interface in that host are controls. A shared host cannot replace one public getter independently for each policy. Use the isolated results for getter decisions. JIT disassembly covers the observed optimized tracker bodies. [Linked sizes](Results/Linked.csv) include text section size alongside tracker bytes, which exclude separate non-tracker methods such as a non-inlined base getter. [Decoded methods](Results/Code.csv) and [listings](Results/Writes.asm.txt) report static instructions. The measurements include no dynamic hardware counter trace.

## How to read the results

* Setup, prefix registration, hole creation, validation and disposal are outside each timed append. The [spill harness](../Spill/Measure.cs.txt) retains the original three multi cases. They append one item to 32 live custom objects of depth 16 with 32 types, two types in period three, or two initial types followed by a sync/async pair. These are end-to-end registrations, including dispatch, lock acquisition and any growth. A negative percentage means less elapsed time.
* Deep extends the same 32-type mixture to 128, 1,024 and 8,192 existing entries plus 128 with every eighth guard disposed. [Change](Changes.cs) adds one or two custom entries at the start, one at the end, a half-and-half change in either direction, a rare item every eight entries, and 4,096 items returning to ordinary synchronous Defer halfway through. The custom entries use Defer with state. Kind covers asynchronous, alternating ordinary, and stateful inputs at 128 plus asynchronous at 8,192.
* Size preserves 33, 129 and 4,096 ordinary synchronous registrations. AllSizes covers 17 sizes from 31 to 8,192. Scale uses 256 and above. Scan appends to 32 or 128 synchronous entries with no holes, one in eight or one in two disposed. First uses one synchronous or asynchronous guard through three API call sites. The ordinary, periodic, spill and four-writer controls follow the [previous methodology](../BulkScan/README.md). See [overlap](Results/WriterOverlap.csv) before interpreting team timings.
* [Selection score](../BranchLayout/Analysis.cs) weights first, scan, multi and change three times each, ordinary, size, deep and kind twice each, and period, spill, scale and team once each. Per-mode numbers take the median across blocks of geometric means of paired ratios. Pooled numbers weight core and GC combinations equally. An individual shape's displayed nanoseconds use separate medians, so their ratio can differ from the paired percentage. The score is a prioritization choice, not a universal workload.
* AOT uses CPU 4 with mask 0x55 for P and CPU 24 with mask 0xF000000 for E. From selection onward E Server uses CPU 16 with mask 0xF0000 so that each collector can run on its own cluster. Compare each candidate only against controls pinned to that same CPU. JIT runs on 8 with mask 0x5500 and 20 with mask 0xF00000. See [Windows CPU topology](Results/Topology.csv). Server uses four GC heaps. Timing hosts on separate masks can overlap and still share power and bandwidth. The workflow separates compilation and timed rotations. The shared lifecycle host runs on mask 0x5500 and BenchmarkDotNet uses 20–23, after the corresponding JIT runs.
* The [AOT screen](Results/ScreenPooled.csv) uses two mirrored blocks with ten controls and 44 experiments. The [JIT screen](Results/JitScreenPooled.csv) contains the same policies plus a duplicate FirstSync named Package. The [shortlist](Results/SelectPooled.csv) uses four blocks including additional combinations. Neither screen nor selection is a complete rotation. The [production order](Results/FinalImages.csv) rotates 22 independently built AOT images through all 22 positions per core and collector. Every image is checked for correctness and its hash verified before timing. Copy times combine by geometric mean inside each block. JIT rotates 11 subjects through every position in each of eight configurations.
* The long prefix cases from 1,024 upward use six measured rounds after three warmups. Other final cases use 24 rounds per input except JIT spill and team cases with 16. [AOT intervals](Results/FinalIntervals.csv) resample forward and reverse blocks together. [JIT intervals](Results/JitFinalIntervals.csv) resample position blocks. Both use 4,000 draws. [First item follow-up](Results/First.csv) reverses every matched E-core Server PGO-on process order. [BenchmarkDotNet pairs](Results/Shipping/Bulk.csv) alternate implementation order inside a monitored invocation with three warmups and nine measured iterations. The nested timing covers registration only. [Two further Workstation repetitions](Results/Shipping/Workstation.csv) reverse PGO order.

## Reproduction

Run the following in PowerShell 7.2+ from the repository root on Windows x64 with the solution SDK, offline dependencies, Native AOT packs for .NET 8–11, MSVC and the Windows SDK. Use new output directories. Adapt affinities and analysis masks to the hardware when needed. The existing FirstItem Native, Analysis and Bench projects in the solution host this study.

```powershell
./benchmarks/RaiiTracker/ScanDispatch/Replay.ps1 output/replay-scan output/replay-check -Results output/replay-results
```

The [runner](Replay.ps1) defaults to sequential stages. Reports include cell medians, paired comparisons, code hashes, static disassembly, test evidence and memory samples. Executables and intermediate build trees stay outside Git.
