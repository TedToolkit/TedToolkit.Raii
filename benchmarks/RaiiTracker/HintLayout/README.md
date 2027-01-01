# Batch registration with a cached primary array

The historical Package slot is frozen at [1e12685](../FirstItem/Native/Mix1.cs.txt). The [first registration study](../FirstItem/README.md) covers the subsequent AOT specialization.

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [All candidates](Results/ScreenSummary.csv) · [Finalists](Results/Selection/Race.csv) · [Fresh processes](Results/Trials.csv) · [Machine code](Results/FinalCode.csv) · [Memory](Results/MemoryMedian.csv)

## Decision

Ship **Mix1**, the delayed capacity calculation from E2 with the zero-based JIT loop from F1. Keep the loop index and length live and compute their difference only inside the failed-reuse branch. This removes the AOT countdown and shortens the lifetime of the capacity hint in JIT code. On a cache miss the first live item can still reserve space for the rest of the chunk.

Both main loops use the current zero-based position. On transition to the generic suffix, pass the current guard and the span starting at `index + 1`. The suffix reconstructs its inclusive length as `guards.Length + 1`. Single registration supplies 1. All paths still read one element at a time under the same monitor. Reentrant disposal, prefix counts, partial failure, compaction, cleanup and cache ownership are unchanged. The public call remains `owner.TrackRange(a, b)` or `owner.TryTrackRange(items, out var processed)`.

## How we picked the loop

`Before` is the [3dcff69 control](../LifetimeCost/Native/Before.cs.txt) before reservation. `Prior` is [3733a5d](Native/Prior.cs.txt), including speculative reservation and trimming. `Package` means the source under evaluation in each build. It was a second copy of Prior during the [screen](Results/ScreenCases.csv), E2 in [Selection](Results/Selection/) and Mix1 in the final production measurements. All named variants are generated from frozen sources.

The screen includes 16 shapes per path, including deep inheritance, 32 types, periodic inputs and distribution changes. Mix1 led warm registration, with a weaker PGO-on result. F5 shortened the hot loop but increased cold time by 7.39% against Prior. E3 increased cold time by 2.43%. G5 saved code in AOT yet added 2.52% to warm time with PGO enabled.

The first [five-way run](Results/Selection/FinalSummary.csv) favored E2, with −0.79% cold and −2.01% warm relative to Prior. To prioritize speed, we repeated the five-way comparison in three new processes per configuration. The following [repeat ranking](Results/Selection/Race.csv) gives equal weight to cold and warm elapsed-time ratios, with no code-size penalty. Negative percentages mean faster.

| Candidate | Cold | Warm | Equal weight | Warm Plain | Warm P16x32 |
|---|---:|---:|---:|---:|---:|
| Mix1 | −0.89% | −2.96% | −1.93% | −4.42% | −2.21% |
| H1 | −0.24% | −1.41% | −0.83% | −3.46% | −1.66% |
| E2 | −0.12% | +0.07% | −0.03% | −0.16% | −2.67% |

Mix1 beat E2 on the combined score in all six configurations. H1 and E2 still win individual cells. Mix1 and E2 share the same AOT loop. Differences between their AOT runs can reflect code placement, neighboring methods, workload history and measurement variation. No AOT advantage can be attributed to the JIT-only cursor change.

## Production timings

After applying Mix1, we rebuilt the real source in the Package slot. The [three-way confirmation](Results/FinalSummary.csv) measured −1.01% cold and −3.29% warm against Prior. Warm registration improved in all six configurations in that run. The slowest individual warm cell was +8.77%. Plain alternates synchronous and asynchronous stateless Defer.

Each cell uses the median of per-round elapsed-time ratios, followed by geometric means across inputs and configurations. The following [three fresh-process trials](Results/Trials.csv) take the median of each aggregate across three runs. A warm operation uses a fresh owner after the previous owner has returned the cached primary. Cold blocks register 128 owners before cleanup. Only one can take the cached array. Neither term describes JIT startup.

| GC and runtime | Cold vs Prior | Warm vs Prior | Warm Plain vs Prior | Cold vs Before | Warm vs Before |
|---|---:|---:|---:|---:|---:|
| Workstation PGO off | +0.27% | +1.99% | −4.65% | −4.83% | −0.63% |
| Server PGO off | −0.17% | −3.66% | −5.47% | −5.07% | −0.84% |
| Workstation PGO on | −0.93% | −2.34% | −6.69% | −5.03% | −1.18% |
| Server PGO on | −0.16% | −0.65% | +0.80% | −4.57% | −0.65% |
| Workstation Native AOT | −1.10% | −1.94% | +0.23% | −6.47% | −2.03% |
| Server Native AOT | −2.74% | −3.72% | +1.03% | −7.87% | −1.99% |
| All | −0.82% | −1.63% | −2.74% | −5.65% | −1.36% |

Workstation PGO off still has a warm slowdown relative to Prior in the repeats. The hot AOT P16x32 input improved 6.06% across the two GCs. AOT Plain is close to Prior in these trials and slower than Before by 3.59% on Workstation and 4.70% on Server. The [dedicated warm-only comparison](Results/RepeatSummary.csv) against Before measures +2.71% on Workstation AOT and +5.41% on Server AOT. The [previous run](../LifetimeCost/README.md) reported +12.11% and +11.04%. These are separate builds. Against Prior, the repeated AOT Plain changes were +0.23% and +1.03%. The evidence supports reducing spill pressure, without establishing that all Plain regressions have disappeared.

* [Paired BenchmarkDotNet](Results/Bench/Paired.csv) measured seven cold cases per JIT configuration. The aggregate against Before was −4.87%. A full 32-item Plain block averaged 277.8125 B per owner during registration, down from 571.5 B and unchanged from Prior. The [warm medians](Results/FinalCases.csv) were 0 B in all 96 Package cells.
* The [28 API cases, 15 sizes, four pressure sizes and four writers](Results/FinalChecks.csv) include TrackRange, TryTrackRange with and without the out value, partial acceptance, single-item registration and cleanup through 16,384 items. See the [aggregate checks](Results/ChecksSummary.csv). The API grid changed by −0.73% vs Prior. Single-registration lifecycle time changed by +0.52% and sustained time by +1.55% (+2.81% including drain). The 4,096-item disposal changes ranged from −1.08% to +0.12%. Four writers changed by +0.33% vs Before. Small shifts can reverse between processes.
* The [isolated process measurements](Results/Memory.csv) retained the same 72 B allocation for tracker and holder, one thread-local primary of at most 32 slots and no retained overflow. No fields or persistent pools were added. Seven launches per policy and mode gave median post-drain managed heap deltas of +8 to +16 B vs Prior. Median process working set varied from −647,168 to +315,392 B. These process-wide samples include the runtime and test harness and cannot establish a zero RSS difference.

## Generated code and register pressure

| Runtime | Prior range → Package range | Static stack references | Isolated tracker bodies |
|---|---:|---:|---:|
| PGO off, both GCs | 837 → 828 B | 33 → 31 | 4,962 → 4,972 B |
| PGO on, Workstation | 1,042 → 1,022 B | 34 → 31 | 8,349 → 8,356 B |
| PGO on, Server | 1,024 → 1,009 B | 34 → 31 | 8,349 → 8,356 B |
| AOT, both GCs | 482 → 460 B | 7 → 0 | 4,066 → 4,044 B |

[Range and candidate totals](Results/FinalCode.csv) come from an independent training process. The [isolated totals](Results/Code.csv) count the last observed JIT body of each method under the memory workload or all tracker methods in the ILC map, including the holder and state machine. JIT coverage depends on which methods reach Tier1. These counts exclude shared runtime helpers, padding and unrelated executable code.

[Code.cs](Analysis/Code.cs) reads x64 Tier1 text and decodes AOT instructions with Iced. The AOT count covers the inner loop up to its conditional back edge, including branches to the slow path within that interval. JIT counts cover the entire OptimizedRange body. Both count explicit RBP/RSP memory operands and exclude LEA. Compare within a runtime. These are static indicators of register pressure, including locals and exception handling, and give no dynamic instruction count. Prior stored and reloaded the AOT countdown at `[rbp-40h]` and the guard at `[rbp-50h]`. Mix1 kept the loop values in registers. With PGO disabled the previous JIT hint used `[rbp-0x48]` across the reuse check. Mix1 removes that store and reload for the hint. The JIT can use the same frame offset for other locals.

## Candidate key

[Generate.ps1](Native/Generate.ps1) uses checked source substitutions on the frozen baseline. All experiments stay out of the package.

| Family | Changes in order |
|---|---|
| E1–E5 | Indexed AOT loop, deferred difference, difference inside Add, reverse counter with forward indexing, advance the outer span before locking |
| F1–F3 | Zero-based JIT and AOT loops, consuming AOT slice, early advance with explicit AOT size local |
| F4–F6 | Split cold append, split with delayed hint, separate AOT chunk helper with indexed JIT and delayed hint |
| G1–G5 | Move trim checks into helper, compute size in caller, localize slots, isolate resize, move trim checks and clear via the owner field |
| H1–H4 | Inline successful reuse, separate first allocation, test hint need at chunk entry, separate AOT chunk helper |
| Mix1–Mix4 | E2 + F1, E2 + E5, E2 + F3, E3 + split cold append |
| Mix5–Mix8 | F2 + G1, E2 + F3 + G2, H1 + H2, H4 + G1 + G3 |

## Reproduce

Windows x64, SDK 11.0.101, runtime 11.0.1, PowerShell 7, MSVC x64 and cached NuGet packages. Use the repository root. The machine used affinity 0x154500 and four Server heaps. Adjust the mask for other hosts. Native AOT has no tiered PGO toggle.

```powershell
$lab = 'benchmarks/RaiiTracker/HintLayout'
$old = 'benchmarks/RaiiTracker/LifetimeCost'
$out = 'output/hint-layout-replay'
& "$lab/Run.ps1" $out -Stages Build,Trace,Screen,Final,Trial1,Trial2,Trial3,Bench -Finalists 'Before,Prior,Package'
& "$old/Recheck.ps1" $out -HostFolder host -OutputFile "$lab/Results/Repeat.csv"
& "$old/Inspect.ps1" $out -HostFolder host -ResultsPath "$lab/Results" -Policies Before,Prior,Package
& "$lab/Report.ps1" $out
```

For the archived five-way selection, use a separate output directory, build with `-Package E2`, omit `-Finalists` and include `Race1,Race2,Race3` in the stage list. Set the output paths of Recheck, Inspect and Report to the same separate results folder. The Race stages compare all five policies again using only the matrix workload. For a literal replay of the original screen, build that host with `-Package Prior`.

Use `-ScreenRoot` on Report.ps1 for a separately frozen screen. Trace uses delayed tier promotion to limit overlapping disassembly output. If the collector detects incomplete output, rerun the Trace stage for the reported mode before rebuilding the reports. Keep the matching Windows PDB, map and native executable together. Run.ps1 checks the runtime mode and runs behavioral checks for every candidate before Screen and Final. The checks include prefix semantics, async suspension, duplicate failure and LIFO retry.

BenchmarkDotNet 0.15.8 uses 3 warmups and 9 measured iterations with 192 alternating pairs of 128 owners per iteration. The outer measurement includes cleanup and verification. The paired CSV uses the nested registration timestamps. The shared C# harness also runs under AOT, alternates candidate order, rotates the first candidate, and verifies cleanup outside registration timing. The screen uses 12 measured rounds per cell and 64 warm registrations per round. Final, Trial and Race use 32 rounds and 128 warm registrations. The API grid uses 48 rounds. Pressure uses three windows of 131,072 requested items per size.
