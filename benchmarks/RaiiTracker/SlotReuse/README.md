# Native AOT primary slot reuse

The benchmark freezes M4 from 6850f51. See the [hot registration study](../HotRange/README.md) for the subsequent production change.

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [22 candidates](Results/IsolatedRank.csv) · [Nine finalists](Results/ConfirmRank.csv) · [Production vs three references](Results/CombinedComparison.csv) · [Same-core runs](Results/Balanced/FreshComparison.csv) · [Reproduction](#reproduction)

## Decision

Ship **M4**. It had the lowest five-group time ratio among the safe finalists. The quicker Mix31 candidate could overwrite a cached weak handle when asynchronous cleanup failed. The [controlled interleaving](Results/RetryPublication.csv) reproduced that risk under both collectors. All 22 candidate sources remain in the experiment generator. Mix31 is included for analysis only.

The change is local to the registration path used when dynamic code is unavailable. The public API, JIT loop, single-item Track, 32-item lock boundaries, weak ownership, LIFO disposal and retry rules remain intact. The production change adds no fields, per-thread storage or cache capacity.

### Why one read is sufficient

1. After validation and any custom disposal getter, read the count once with acquire semantics. A getter can register another item or initiate disposal. Keep that index for the whole append unless a scan succeeds.
2. Try the primary array first. Its maximum capacity and the minimum scan threshold are both 32. A successful unsigned bounds check and allocated slot therefore imply a nonnegative index below the threshold. A negative count misses without accessing an element and fails the subsequent checked path.
3. On a miss below the threshold, add directly. The first Add retains its existing TLS exchange and reuse check. Above the threshold, keep the negative-count check, scan and reentrant-disposal check. After a successful scan reload the authoritative count.
4. A threshold-triggered scan starts with at least 32 entries. With no holes, even nested appends leave the insertion point outside the primary array. With holes, Compact processes the entire current prefix including nested appends. Each removed slot is freed and each moved source is cleared. The next insertion slot is free. A shorter retry list may still have cached handles beyond it, which is why the reuse check on the initial index is essential.

### Why Mix31 was excluded

The [probe](Race.cs.txt) primes the thread cache with four allocated slots, tracks one asynchronous child and starts disposal inside another guard's getter. Disposal sets the count to −1 before suspending. The probe forces the child to fail immediately after TryReuse rejects −1. ReleaseAsync publishes a one-entry retry list with a volatile write outside the monitor. A cached, allocated slot still exists at index 1.

Mix31 reads the count again on a miss. It now sees 1 and would call Add for a slot it never checked. The test intercepts the overwrite before it happens. M4 keeps −1, rejects the current item with zero progress and accepts a later retry. Both probes verify successful cleanup afterwards. The test controls the interleaving to establish reachability. It does not estimate the probability of that timing. No field or hook from these probes is present in the timed executables or the library.

The [compaction audit](Audit.cs.txt) also traps insertion over an allocated primary handle. Each collector passed [192 cases](Results/Audit.csv) covering initial sizes 32, 64 and 128, eight stride settings, four initial offsets and optional nested registration during scanning. The [unit](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) and [smoke](../Validation/Smoke/RecoveryChecks.cs) suites refill 65 positions after compaction and verify processed counts and the order of the surviving tail across the primary boundary.

## Selection

[Shared screening](Results/ScreenSummary.csv) included the three reference pairs, 22 candidates and two extra L2 controls. It overlapped publishing and was exploratory. [Independent screening](Results/IsolatedComparison.csv) used two separately compiled copies of each policy per collector. In its single block the L2-equivalent P4 measured 20.84% faster than L2 on first registration. This result illustrates why the screen cannot establish small speedups. The shortlist kept the six highest-ranked candidates plus M1, M4 and Mix34 for direct reuse, compact code and cold performance.

[Five interleaved blocks](Results/ConfirmComparison.csv) per collector followed. The first six metric columns below are percentage changes in elapsed time against L2. The final two use [G5](Results/ConfirmRankVsG5.csv) and [Mix1](Results/ConfirmRankVsMix1.csv) for the requested comparisons. Each metric is reduced independently. Negative means faster.

| Candidate | First | Plain | P16x32 | Warm | Cold | Score | First vs G5 | P16x32 vs Mix1 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Mix31 (excluded) | −1.71 | +2.34 | −2.99 | −0.36 | −0.69 | −0.83 | −3.14 | +1.35 |
| M4 | −0.46 | +2.09 | −0.13 | −1.40 | −1.32 | −0.35 | −3.50 | +0.59 |
| Mix34 | −0.09 | +0.89 | +1.04 | +0.44 | −0.89 | −0.04 | −2.25 | +3.84 |
| Mix30 | +2.02 | +2.84 | −0.53 | −0.77 | −1.75 | +0.12 | −2.52 | +3.23 |
| P3 | +0.64 | +3.76 | −1.62 | +0.92 | −0.46 | +0.43 | −3.57 | +3.17 |
| M1 | +3.72 | +0.83 | +0.42 | +0.16 | +0.57 | +0.58 | +1.94 | +3.31 |
| Mix32 | +4.48 | +1.63 | +2.41 | +0.83 | −1.12 | +1.29 | +1.33 | +2.37 |
| P4 | +0.47 | +1.93 | +3.84 | +0.14 | −0.55 | +1.87 | −0.55 | +5.90 |
| Mix29 | +5.15 | +5.23 | −0.49 | +2.80 | +0.12 | +4.36 | +1.41 | +4.30 |

After the failed interleaving check we discarded the provisional Mix31 production build. All reported shipping measurements below use fresh M4 publishes. The ranking margin is small relative to the P4 same-code comparison. Treat the holdout as a separate test of the trade-off.

## Production comparison

The [combined table](Results/CombinedComparison.csv) uses 16 launch blocks per collector. The two sets are also available separately for [fixed paths](Results/ShippingComparison.csv) and [fresh image paths](Results/FreshComparison.csv). The totals below come from [L2](Results/CombinedRank.csv), [G5](Results/CombinedRankVsG5.csv) and [Mix1](Results/CombinedRankVsMix1.csv) comparisons using the same samples.

| Reference | GC | First | Plain | P16x32 | Mixed | Warm | Cold | Score |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| L2 | Workstation | −1.91 | −0.24 | −1.96 | −1.37 | −1.77 | −1.96 | −1.81 |
| L2 | Server | +0.05 | +3.16 | −4.21 | −1.30 | −0.70 | −1.04 | −0.15 |
| L2 | Both | −1.16 | +1.20 | −3.44 | −1.96 | −1.70 | −1.26 | −0.74 |
| G5 | Workstation | −1.85 | +0.35 | −4.70 | −2.65 | −1.42 | −2.17 | −1.24 |
| G5 | Server | +1.23 | +3.44 | −0.86 | −0.58 | −1.05 | −1.55 | +0.15 |
| G5 | Both | −0.09 | +1.88 | −2.61 | −1.74 | −1.22 | −1.98 | −1.03 |
| Mix1 | Workstation | −7.44 | −43.82 | −2.27 | −1.11 | −6.78 | −0.90 | −13.71 |
| Mix1 | Server | −8.33 | −43.26 | −3.29 | −1.71 | −7.97 | −1.45 | −14.03 |
| Mix1 | Both | −8.56 | −43.04 | −2.51 | −1.61 | −7.92 | −1.25 | −14.29 |

P16x32 beat Mix1 in 11/16 Workstation blocks and 13/16 Server blocks. The two-collector time change was −4.31% on fixed paths and −0.54% on fresh paths. For first registration against G5 those changes were −0.21% and +0.58%. G5 and M4 are close on first registration. The asynchronous first case on Server still measured +2.89%. Plain was slower than L2 in 14/16 Server blocks. Its median 32-item time went from 190.33 to 197.53 ns. On Workstation it went from 202.82 to 201.76 ns. This is the main cost of choosing M4.

### Same-core validation

The [same-core comparison](Results/Balanced/FreshComparison.csv) used another 16 blocks per collector, with 256 fresh process launches in total. Both collectors used the same logical processor in turn. Each pair of copies occupied all eight positions equally often. These results are separate from the production comparison above.

| Reference | First | Plain | P16x32 | Mixed | Warm | Cold | Score |
|---|---:|---:|---:|---:|---:|---:|---:|
| [L2](Results/Balanced/FreshRank.csv) | −0.44 | +0.98 | −2.99 | −1.06 | −1.56 | −1.83 | −0.67 |
| [G5](Results/Balanced/FreshRankVsG5.csv) | −1.23 | +0.84 | −3.69 | −0.88 | −1.47 | −1.44 | −0.72 |
| [Mix1](Results/Balanced/FreshRankVsMix1.csv) | −8.54 | −43.07 | −1.08 | −0.71 | −6.78 | −0.53 | −14.03 |

Against Mix1, P16x32 took 3.26% less time on Workstation and 0.63% less on Server, winning 10/16 and 9/16 blocks. First registration against G5 was −2.72% and +0.59% respectively. Plain against L2 was −0.68% and +1.62%. The Server trade-off recurs in both studies. The combined score against L2 is smaller in magnitude than the two same-core A/A medians (−0.97% and −1.38%). A small change on a single machine is weak evidence of a general speedup.

## Allocation and process memory

All independent executables measured **72 B** per owner plus holder. All production warm registration cells had a median of **0 B** allocated on the timing thread. Capacity, number of fields and the weak-handle lifetime are unchanged.

The initial [fixed-path](Results/ShippingFootprint.csv) and [fresh-path](Results/FreshFootprint.csv) runs showed 8–16 B differences in GC.GetTotalMemory after cleanup. They also include live process arguments. We repeated the memory workload with the same executable hashes, equal-length directory and file names, affinity mask 0xF000000 and eight rotated orders. The per-collector readings were then identical across all [128 launches](Results/MatchedMemory.csv). The memory-only control changes more than the path, so it does not establish the precise source of the earlier difference.

| GC | Managed heap, all policies B | L2 working set KiB | M4 working set KiB | L2 private KiB | M4 private KiB |
|---|---:|---:|---:|---:|---:|
| Workstation | 66,392 | 29,644 | 29,598 | 22,866 | 22,848 |
| Server | 66,544 | 47,508 | 47,202 | 47,922 | 47,754 |

These [medians](Results/MatchedMedian.csv) include 16 samples per policy per collector. The process working set changes with placement and scheduling. For example, the Server fresh-path median rose by 756 KiB compared with L2, while the [paired median difference](Results/Residency.csv) was −16 KiB after averaging the two copies within each block. Median absolute differences between the two L2 copies reached 2,010 KiB in that run. There is no new persistent data structure. The data cannot give a hard upper bound on OS residency.

## Linked code and instruction paths

[Registers.csv](Results/Registers.csv) records absolute sizes, moves, register destinations and SHA-256 digests for every single-policy binary. [Native.asm.txt](Results/Native.asm.txt) retains the disassembly for each policy. Both M4 copies must match the two production copies within each collector. The method totals from the map cover tracker methods including nested types. The PE .text section spans the entire host.

| Version | GenericRange B | Tracker B | Method instructions | Loop instructions | Loop MOV between registers | Conditional and unconditional branches |
|---|---:|---:|---:|---:|---:|---:|
| Mix1 | 460 | 4,032 | 145 | 61 | 9 | 15 |
| G5 | 622 | 4,194 | 183 | 99 | 10 | 27 |
| L2 | 630 | 4,202 | 184 | 99 | 10 | 27 |
| M4 | 570 | 4,142 | 169 | 84 | 8 | 23 |

The isolated host .text fell 64 B from L2 in both collectors. Production is still larger than Mix1. Mix32 achieved 561 B for the method alone, but adding its helper brought the tracker to 4,177 B. Speed was the selection criterion after correctness.

[RegisterReport](../Registers/Registers.cs) uses the Windows x64 PDB offset, validates code length against the map and decodes the linked PE with Iced. It counts instructions reachable from the item load that can also return to that load, excluding the outer loop through the index initialization. This includes the rotated layouts in P3 and N4. The first and last offsets in the listing bound the instruction set. P1 has three explicit stack references in the item loop. M4 and all three controls have zero. Stack operands are not necessarily spills. In M4 the count is loaded into EDX and the allocated handle into RCX. L2 loads the count into ECX and the first handle into RCX. These field names assume the observed x64 RBX owner and field offsets. Production uses no runtime layout information.

[Paths.ps1](Paths.ps1) follows conditional branches in the linked disassembly for active, undisposed guards and an empty primary array or a valid allocated primary slot below the threshold. It starts at the guard load and stops at the item-loop branch. Calls count as one instruction. These [static paths](Results/Paths.csv) exclude time inside callees, locks and the rest of the method. They are not hardware counters.

| Path | L2 first | M4 first | L2 reuse | M4 reuse |
|---|---:|---:|---:|---:|
| Ordinary synchronous Defer | 38 | 31 | 31 | 31 |
| Ordinary asynchronous Defer | 42 | 35 | 35 | 35 |
| Custom synchronous guard | 50 | 43 | 43 | 43 |

The first registration executes one threshold comparison instead of two in the caller. On a hit, M4 removes the threshold comparison and a conditional branch, but adds a register move and an unconditional jump. This explains why a shorter method alone does not predict the timing of a warm batch. The two exact ordinary Defer tests still precede custom validation.

## Regression and shared-host controls

The main Release [TUnit run](Results/Tests.csv) passed 181/181 on .NET 11. The same 181 tests passed on each of .NET 8, 9, 10 and 11 in the cross-target host. The [Native AOT smoke tests](Results/Smoke.txt) passed on those four runtimes with dynamic code disabled. The speed comparisons use .NET 11 only.

The [three registration trials](Results/TrialsRank.csv) and the [lifecycle checks](Results/Checks.csv) compare Package with L2 in a shared executable. The numbers below are percentage changes in elapsed time. The four JIT configurations provide controls because the production edit only affects the path for runtimes without dynamic code.

| GC | Runtime | First | Plain | P16x32 | Score | Cycle | Sustained | Four writers |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Workstation | JIT PGO off | −0.43 | +1.62 | −0.10 | +0.33 | −0.01 | −1.12 | −0.59 |
| Workstation | JIT PGO on | −0.44 | +1.30 | −0.47 | +0.32 | −4.55 | −3.99 | −2.78 |
| Server | JIT PGO off | +0.19 | +2.03 | +0.52 | +0.19 | −0.40 | −2.75 | +0.97 |
| Server | JIT PGO on | +1.93 | +1.81 | +0.13 | +0.95 | −4.09 | −3.48 | +0.88 |
| Workstation | Native AOT | −1.92 | +5.54 | −3.65 | −0.07 | −0.66 | −1.86 | −2.69 |
| Server | Native AOT | −1.24 | +1.02 | −3.19 | −0.77 | +0.21 | +1.86 | −1.59 |

[BenchmarkDotNet cold pairs](Results/Bench/Paired.csv) cover seven call and input combinations in each JIT setting. Allocated bytes matched for all [252 paired observations](Results/BenchRounds.csv). The time ratios were +2.63% and +1.88% for Workstation PGO off and on, +0.10% and +0.05% for Server, and +1.16% overall. With PGO off, the [trace](Results/ProductionTrace.csv) measured 828 B in the JIT range and 4,655 B across the traced tracker methods for both controls and production. With PGO on, the range measured 1,010 B in both Workstation builds and 1,022 / 998 B for Server Before / Package. Code placement, tiering and scheduling can move results even with identical JIT source. Use the separate single-policy images for Native AOT decisions.

## Candidates

[Generate.ps1](Generate.ps1) only substitutes the Native AOT registration loop and small private helpers. The JIT and scalar paths are held constant.

| Policy | Change from L2 |
|---|---|
| M1 | Try a primary slot before checking the threshold. Keep the original checked fallback. |
| M2 | Check the threshold on a miss and retry reuse only after a scan. |
| M3 | Share the reuse instruction sequence by jumping back after a scan that returns to the primary array. |
| M4 | Call Add directly after a miss and any required scan. |
| N1 | Let generic checks fall through and branch from each ordinary Defer case to the shared append. |
| N2 | Check ordinary asynchronous Defer first. |
| N3 | Move the self case to the loop tail. |
| N4 | Share the owner check for ordinary guards and then select the concrete getter. |
| N5 | Use early continues for all skip cases. |
| P1 | Reload the count on a miss and pass it into an inline checked append. |
| P2 | Move the scan to a non-inlined helper returning the new index or failure. |
| P3 | Combine scanning and insertion in the cold helper. |
| P4 | Increment and continue immediately on a reuse hit. |
| P5 | Join the success paths at a single increment. |
| Mix27, Mix28 | M1 + N1, M2 + N1 + P4 |
| Mix29, Mix30 | M3 + N3, M4 + N1 |
| Mix31, Mix32 | M4 + N3 + P1, M4 + N5 + P2 |
| Mix33, Mix34 | M3 + N1 + P5, M4 + N1 + N3 + P4 |

In Mix31 only the count reload from P1 is needed. Mix33 uses a common fall-through increment. P4 and L2 produced identical linked range bytes, as did N1 and N5. Separate measurements of identical range code help expose launch noise.

## How to read the measurements

* Three references use two independent publishes each. Before and Twin are [L2](L2.cs.txt) from 571efad, G5 and G5Twin are [G5](../Registers/G5.ps1) from 4e479ee, and Legacy and LegacyTwin are [Mix1](../FirstItem/Native/Mix1.cs.txt). Each candidate has a Copy build. Package and Replica use the production file. In the frozen shared screen those last two entries use L2. Every isolated image uses one implementation under the same PackageTracker name with the same call sites.
* [First](../FirstItem/Native/First.cs) is the geometric mean of one-element synchronous and asynchronous TryTrackRange on new trackers after priming the thread cache. Tail31 measures a second call after one untimed item. [Warm Plain](../HintLayout/Native/Matrix.cs) times a batch of 32 alternating synchronous and asynchronous ordinary Defer guards. P16x32 spans 32 distinct synchronous types at inheritance depth 16. Mixed combines P16x32, P32x2, DeepPair and ABThenPair. Cold registers blocks of 128 owners before cleanup.
* [Compare.cs](../CompactRange/Compare.cs) reduces each launch to 32-round medians for 54 cells. The ratio is the geometric mean of the candidate copies divided by the geometric mean of the control copies for the same block, collector and cell. Reported times and ratios use separate medians. A/A, min, max and win counts describe variation. They are not confidence intervals. Score uses the geometric mean of first, Plain, mixed, all 16 warm cases and all 16 cold cases per block. Plain and the mixed cases deliberately contribute again in the wider groups. Size has no weight. Both combines the collectors before taking the block median. The older single-control Summary files use a different score.
* The shared screen used 12 rounds and 40 cells across 30 entries in each of six runtime configurations. The full registration trials used three fresh hosts per configuration. The shared JIT code is identical at source across candidates. Tiered PGO is a JIT setting. The two Native AOT builds select Workstation or Server GC at publish time.
* In the standalone screen, confirmation and independent production comparisons, each GC ran sequential launches in its own lane. Server used affinity 0x154500 and main-thread mask 0x100. Workstation used 0xAA1055 and 0x10. Each process measured memory before timing. The fixed-path and fresh-path holds each ran eight blocks with reversed and rotated order. In the additional balanced comparison both collectors took turns using logical CPU 4, each of the eight images occupied every launch position twice per GC, and fresh copies were hash-checked. The latter run overlapped shared validation on a disjoint processor mask. Shared machine resources can affect both runs.

## Reproduction

Run from the repository root in a fresh PowerShell 7.2+ shell. Measurements used Windows x64, SDK 11.0.101 and .NET 11.0.1. Native publishing requires the Windows SDK, MSVC x64 tools and cached NuGet packages for the target frameworks. Use unused local directories, several GB of free space and affinity masks appropriate to the machine. The scripts reuse the FirstItem projects already in the solution. The publisher discards temporary compiler trees after verifying each standalone executable.

```powershell
$lab='benchmarks/RaiiTracker/SlotReuse'
$settings=@{
    Screen='output/slot-screen-replay'
    Final='output/slot-final-replay'
    Balanced='output/slot-balanced-replay'
    Winner='M4'
    Shortlist='Mix31,P3,Mix30,Mix29,Mix32,M1,P4,M4,Mix34'.Split(',')
}
& "$lab/Replay.ps1" @settings
```

[Replay.ps1](Replay.ps1) accepts a subset of stages via `-Stages`. Run Build, Preview, Rank and Confirm to reproduce selection. Production reconstructs M4 with its [frozen loop](../HotRange/M4.cs.txt). Holdout requires the earlier controls and confirmation hashes. Balanced and Shared use the production builds. Matched normalizes path lengths for the memory-only control. Verify runs the regression and native smoke suites. Evidence collects verification receipts and checks balanced order and binary identity. The sequential replay avoids overlapping the independent and shared workloads. The measurements here overlapped the exploratory screen with compilation and ran the additional same-core and matched-memory checks alongside parts of the shared workload on separate masks. Use [Paths.ps1](Paths.ps1) with this x64 toolchain only. If code generation changes, inspect branch offsets and register assignments before using its results.
