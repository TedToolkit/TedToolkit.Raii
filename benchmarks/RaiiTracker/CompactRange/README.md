# Native AOT range registration after C4

This study freezes G5 at 4e479ee. See the [follow-up comparison against G5 and Mix1](../Registers/README.md) for the current implementation.

[Production loop](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [All 28 candidates](Results/IsolatedRank.csv) · [Five-block confirmation](Results/ConfirmRank.csv) · [Production comparison](Results/ShippingComparison.csv) · [Linked code](Results/LinkedCode.csv)

## Selection

G5 had the lowest five-group time ratio in both the independent screen and the repeated finalist comparison. Its advantage over C4 was small. G5 keeps the existing ordinary Defer checks and slot reuse. It advances the local index and then the caller's processed count in the loop increment. Each accepted item, including self and already disposed guards, advances both counters. A failure or exception leaves the prefix length intact. Validation, callbacks, weak handles, compaction, 32-item lock boundaries and the JIT loop remain unchanged. No public signature, instance field, static storage or cache capacity changed.

The [shared run](Results/ScreenSummary.csv) and [independent screen](Results/IsolatedComparison.csv) informed the shortlist. The six leading candidates by independent score included E3, which was already measured as C2 in FirstItem. Its isolated range hash matched that earlier build. The repeated set included the other five plus Mix12, the smallest requested implementation by tracker size. Direct and Lean tested combinations suggested by the strong individual F2 and G5 results.

### Five independent blocks per collector

Percentages below compare elapsed time to C4. Each column is reduced separately. Mixed covers four distributions. Plain is a 32-item warm batch of ordinary Defer. Code sizes use the isolated Windows x64 executables.

| Policy | First | Plain | P16x32 | Mixed | Warm | Cold | Score | Range / tracker (B) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| C4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 622 / 4,194 |
| G5 | −0.29% | −0.61% | −3.50% | −0.64% | −1.31% | +0.04% | −0.76% | 622 / 4,194 |
| F2 | 0.00% | +2.14% | −2.91% | −0.08% | −0.92% | −0.50% | −0.02% | 615 / 4,187 |
| E2 | −0.59% | +6.96% | −2.20% | +0.72% | +0.71% | −2.03% | +1.05% | 570 / 4,259 |
| Direct | +0.03% | +1.87% | +0.26% | +0.91% | −0.19% | +0.19% | +1.20% | 615 / 4,187 |
| F4 | +0.88% | +1.66% | −1.76% | +0.05% | −0.75% | +0.14% | +1.27% | 622 / 4,194 |
| Lean | −2.28% | +10.88% | −3.68% | +0.10% | +1.23% | −1.34% | +1.71% | 560 / 4,132 |
| Mix12 | −0.73% | +11.67% | +1.98% | +0.88% | +0.91% | −1.53% | +2.15% | 560 / 4,132 |
| Mix16 | +1.07% | +4.63% | +3.82% | +2.08% | +1.88% | +1.07% | +2.49% | 574 / 4,190 |

In confirmation G5's score was −1.95% on Workstation and +0.43% on Server. The two C4 builds differed by +0.56% across warm inputs and the two G5 builds by +0.61%. For P16x32 the corresponding A/A differences reached several percent. Treat the ranking as a workload choice. It cannot establish a universal speedup.

Mix12 saved 62 B and removed duplicate slot checks, but its ordinary Defer cost was too high for the speed-first criterion. The H variants used 14–15 explicit stack references inside the loop, compared with zero for C4. All four lost on warm registrations in the isolated screen. On both collectors, the 622-byte linked bodies differ only at offsets 0x1D8, 0x1D9, 0x1DA and 0x1DC, which swap the two increment instructions near the back edge. C4 and G5 both retain 99 static instructions in that loop region, including the slow paths. Neither the number of per-item type probes nor the helper call sites decreased.

## Production validation

The [eight-block independent comparison](Results/ShippingRank.csv) uses new builds from the production file. The improvement observed during selection was smaller here. G5's five-group score changed by +0.43% overall, with first at −1.04%, warm Plain at +0.04% and P16x32 at −0.51%. Mixed rose 2.11%. The result does not establish a repeatable overall gain or complete removal of polymorphic regressions. The retained change is the smallest implementation of the winning screen entry. It keeps speed close to C4 and leaves both code size and ownership unchanged.

| Independent AOT | First | Plain | P16x32 | P32x2 | DeepPair | ABThenPair | Warm | Cold |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Workstation | −0.27% | −0.43% | −1.49% | +7.59% | +1.80% | +1.42% | −0.50% | −1.18% |
| Server | −1.03% | +0.34% | −0.45% | +0.16% | +3.37% | +3.15% | +1.30% | +0.55% |

The median warm Plain call took 180.75 ns on Workstation and 171.38 ns on Server for 32 items. Compared to the older Mix1, this was −42.72% and −47.77%, respectively. The same comparison for P16x32 was +3.11% and +4.48%. P16x32 control A/A was −4.81% and +7.29%. The C4 comparison and the Mix1 comparison answer different questions.

### Image placement check

Workstation P32x2 was 7.59% slower in the independent run. The G5 replica was 16.17% slower than the first G5 executable on that input, despite identical linked text. Server DeepPair also had a −5.20% candidate A/A difference. To check sensitivity to file reuse, the [Fresh run](Results/FreshComparison.csv) launches a new, byte-verified copy of each executable for each block and records the [image base](Results/FreshImages.csv). This changes several aspects of process placement together. It does not isolate a causal effect of one address or a CPU predictor.

All 80 launches used distinct image bases. In [eight fresh blocks](Results/FreshRank.csv) the P32x2 slowdown did not reproduce. The G5 A/A difference for Workstation P32x2 fell from +16.17% to −0.20%. These results support measuring with new files as well as repeated launches of a fixed file. Keep both comparisons when making decisions.

| Fresh image AOT | First | Plain | P16x32 | P32x2 | DeepPair | ABThenPair | Warm | Cold | Score |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Workstation | −0.81% | −0.49% | −2.39% | −1.08% | −0.60% | −1.11% | −0.81% | −0.25% | −0.92% |
| Server | −0.86% | +0.06% | −2.18% | −0.83% | −0.44% | −0.73% | −1.57% | −0.66% | −1.44% |

For P16x32 the observed block changes ranged from −6.96% to +5.20% on Workstation and −7.30% to +5.64% on Server. Against Mix1 the P16x32 medians remained +1.12% and +3.14%, while ordinary Defer was −41.74% and −45.55%. The [fresh image footprint](Results/FreshFootprint.csv) showed −36 KiB and +48 KiB in working set respectively. No fixed process-residency delta can be inferred from these measurements.

### Shared hosts

The [three-launch comparison](Results/TrialsRank.csv) used separate policy types in one process. These numbers show the effect of the second measurement design. The JIT loop source never changed. The warm variation in the JIT rows is smaller than at least one corresponding A/A difference in each row.

| Host | First | Plain | P16x32 | Warm | Cold | Warm A/A control | Warm A/A candidate |
|---|---:|---:|---:|---:|---:|---:|---:|
| Workstation PGO off | −1.13% | +3.49% | +0.45% | +1.14% | +0.16% | −2.94% | +2.38% |
| Workstation PGO on | −0.64% | −2.21% | +0.51% | −0.52% | +0.11% | +2.22% | −0.13% |
| Server PGO off | +0.39% | +0.40% | +0.15% | +1.55% | −0.13% | −2.83% | +2.54% |
| Server PGO on | +0.61% | +0.76% | +1.71% | +0.71% | +0.12% | +1.60% | +0.05% |
| Workstation AOT | +1.66% | −3.05% | −0.53% | +1.11% | +0.47% | −1.15% | −1.16% |
| Server AOT | +0.49% | −1.30% | +3.31% | −1.38% | −0.93% | +3.34% | +0.81% |

[BenchmarkDotNet](Results/Bench/Paired.csv) reported −0.485% across the 28 JIT cases. Workstation measured −1.924% with PGO off and −0.509% with PGO on. Server measured +0.372% and +0.136%, respectively. No JIT speedup is claimed.

The [additional checks](Results/Checks.csv) measured +0.41% for the cold API grid, −0.59% across four-writer scenarios, −0.62% for a complete lifetime and −1.48% for sustained load. The single-item and disposal methods were untouched. Their time differences should be treated as controls. Some builds and correctness checks overlapped the wider checks or shared trials on other processors. The independent production and fresh image timing runs were separated from the other benchmark stages.

### Memory and regression coverage

[Independent memory measurements](Results/ShippingFootprint.csv) retained the 72 B owner-plus-holder allocation and zero managed allocation during warm 32-item registration. Post-drain managed heap medians changed by +24 B on Workstation and +16 B on Server. Working set changed by +6 KiB and +24 KiB, and private bytes by −4 KiB and +46 KiB. These process counters include runtime activity. There are no new retained data structures. See [shared-host medians](Results/MemoryMedian.csv) for a separate workload and [method totals](Results/Code.csv) for its last observed JIT bodies. JIT totals for both implementations were 4,972 B with PGO off and 8,356 B with PGO on. Shared AOT totals were 4,194 B for Before and 4,206 B for Package. The standalone builds each reported 4,194 B. Use the independent builds for the size decision because the multi-policy host has different addresses and call layouts.

The [regression cases](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) cover reentrant registration at the 32- and 64-item compaction thresholds, with and without a hole, checking the accepted prefix and release order. All 169 tests passed on each of .NET 8, 9, 10 and 11. [Native AOT smoke tests](../Validation/Smoke/RecoveryChecks.cs) passed on all four, including an invalid element on an inactive tracker and a nested registration during compaction. Performance tests ran on .NET 11 only.

## How to read the measurements

All percentages are changes in elapsed time. Negative values mean faster registration. The baseline is [C4 at 449ef12](C4.cs.txt), published as Before and Twin. Legacy is the earlier [Mix1](../FirstItem/Native/Mix1.cs.txt). It provides historical context and has one binary per GC. The [generator](Generate.ps1) changes only the branch selected when dynamic code is unavailable. The JIT loop is unchanged. Its four configurations serve as controls for timing and layout effects.

* [Screen](Results/ScreenSummary.csv) uses the [FirstItem](../FirstItem/README.md) runner with all 28 candidates, C4 controls and Mix1. Each mode covers 16 hot and cold distributions plus eight split calls, in 12 alternating measurement rounds. Screening overlaps the isolated builds on separate CPU masks. Use it for exploration. The [shared trace](Results/TraceCode.csv) reports optimized JIT bodies, AOT map lengths and static stack operands. Those operands include locals and cannot establish the number of dynamic spills.
* [Isolated](Results/IsolatedRank.csv) uses two independent publishes of **each** candidate plus three controls per GC. Each publish has a fresh object tree, one tracker implementation named PackageTracker, and a map check. Each launch uses a new process, first runs the memory workload and then collects 32 timed rounds per cell. The timed main thread is pinned to logical processor 8 within mask 0x154500, with the remaining processors available to GC. AOT runs under Workstation and four-heap Server GC. Tiered PGO only applies to JIT.
* [Confirm](Results/ConfirmRank.csv) repeats shortlisted pairs in five interleaved blocks. [Shipping](Results/ShippingRank.csv) repeats two fresh builds of the checked-in implementation in eight blocks. The order alternates and rotates. The reporter validates matching ILC range hashes across each pair of replicas and between the selected candidate and production. Machine-code sizes sum tracker methods, including helpers and nested types. This does not measure the size of the complete executable.
* [Dual comparisons](Results/ShippingComparison.csv) take each process's time median within one input. For each launch block the ratio is `sqrt(candidate × replica) / sqrt(before × twin)`. Reported times and ratios are separate medians. The min and max are observed block ratios. Control A/A is Twin divided by Before, candidate A/A is the second build divided by the first. Separate builds may share identical instructions and still differ in timings. A/A deltas are diagnostics, not confidence intervals. The retained Cells and Memory tables include the individual process measurements and binary identifiers.
* The [ranking](Compare.cs) weights five elapsed-time ratios equally on the log scale within a block, then takes the median across blocks. The groups are first registration, warm Plain, four mixed cases, all 16 warm inputs and all 16 cold inputs. The mixed cases are P16x32, P32x2, DeepPair and ABThenPair. Ordinary Defer and mixed cases also appear in the wider groups. Size has no weight in this score. The older Summary tables retain the original four-group score for comparison with FirstItem.
* First is the geometric mean of the synchronous and asynchronous one-element `TryTrackRange` calls on new owners after priming the thread cache. Tail31 times a second call after one untimed item. Warm Plain times 32 alternating ordinary sync and async guards via `TrackRange`. P16x32 covers **32 distinct synchronous types at inheritance depth 16**. BackToPlain switches back to ordinary Defer after two custom guards. The cold test registers blocks of 128 owners before cleanup. See [input construction](../Admission/Cases.cs), [split calls](../FirstItem/Native/First.cs) and [batch measurements](../HintLayout/Native/Matrix.cs).
* [Shared production trials](Results/TrialsRank.csv) repeat five policies in three fresh hosts per configuration, applying the same dual ratio to per-policy medians. TrialsCells also keeps round-paired ratios against a single control. [BenchmarkDotNet](Results/Bench/Paired.csv) measures 28 paired cold API cases on JIT. [Lifecycle checks](Results/FinalChecks.csv) include 28 API cases, 15 sizes through 16,384, 16 four-writer cases and four sustained loads. These additional checks compare Package to Before directly.

## Candidate key

[Generate.ps1](Generate.ps1) operates on the frozen range loop using checked source anchors. The variants share the original guards, storage, lock, scan and cleanup code.

| Policy | Change |
|---|---|
| E1 | On a miss below the scan threshold, call Add directly. Keep the checked helper for scans. |
| E2 | Move scan and subsequent append into a separate method. |
| E3 | Refresh the index after a scan, with a single reuse check and Add site. |
| E4 | Share the increment between direct hits, misses and scans. |
| E5 | Return an index or failure from a separate scan helper. |
| F1 | Omit the self comparison on the synchronous fallback. |
| F2 | Branch directly to the processed count increment for a skipped item. |
| F3 | Test the synchronous base before the asynchronous sealed guard. |
| F4 | Reverse the two sealed type checks. |
| F5 | Share the owner state check for the two ordinary guards. |
| F6 | Isolate general validation in a non-inlined method. |
| G1 | Classify and validate before a common state check. |
| G2 | Handle the inactive owner separately and still reject an unsupported current item first. |
| G3 | Extract the miss path with a common success increment. In E3 combinations use a shared success label. |
| G4 | Prevent inlining of the entire append fallback. In combination with E3 isolate just the scan. |
| G5 | Move accepted prefix accounting to the for-loop increment. |
| H1, H2 | After two or four consecutive misses, skip specialization for eight items. |
| H3, H4 | After one miss skip four items, or after two misses skip eight only if at least four remain. All counters reset at chunk boundaries. |
| Mix11, Mix12, Mix13 | E1 + F1, E3 + F2, E3 + F1 + F2 |
| Mix14, Mix15, Mix16 | E3 + G1 + G3, E3 + F3, E3 + F1 + G4 |
| Mix17, Mix18 | E3 + F2 + H3, E3 + F1 + F2 + G3 + G5 |
| Direct, Lean | Additional finalists. Direct combines F2 with G5 so skips can use continue. Lean also uses the existing inline append helper for the single-check E3 layout. |

## Reproduction

Windows x64, PowerShell 7, SDK 11.0.101, .NET 11.0.1, cached NuGet packages, MSVC and Windows SDK. Use fresh output directories. Set the affinity masks for your CPU topology. Allow space for the independent object trees and PDBs. Run from the repository root in a fresh shell.

```powershell
$env:RAII_COMPACT='1'
$lab='benchmarks/RaiiTracker/CompactRange'
$first='benchmarks/RaiiTracker/FirstItem'
$screen='output/compact-replay'
$final='output/compact-final-replay'
& "$first/Run.ps1" $screen -FrozenScreen -Stages Build,Trace,Screen
& "$lab/Build.ps1" $screen -Jobs 5
$copies=@(& "$lab/Policies.ps1" | ForEach-Object {"Copy_$_"})
& "$lab/Build.ps1" $screen -Ids $copies -Jobs 4 -Affinity 0x55ff00
& "$lab/Dual.ps1" $screen
& "$lab/Build.ps1" $screen -Ids Direct,Copy_Direct,Lean,Copy_Lean
& "$lab/Dual.ps1" $screen -Stage Confirm -Candidates G5,Mix16,F2,E2,F4,Mix12,Direct,Lean -Trials 5
& "$first/Run.ps1" $final -Stages Build,Trace
& "$lab/Build.ps1" $final -Ids Package,Replica
& "$first/Run.ps1" $final -Stages Final -Finalists Before,Twin,Legacy,Package,Replica
& "$lab/Dual.ps1" $final -Stage Shipping -Controls $screen -Trials 8
& "$first/Run.ps1" $final -Stages Trial1,Trial2,Trial3,Bench -Finalists Before,Twin,Legacy,Package,Replica
& "$lab/../LifetimeCost/Inspect.ps1" $final -HostFolder host -ResultsPath "$lab/Results" -Policies Before,Twin,Package,Replica
& "$lab/Dual.ps1" $final -Stage Fresh -Controls $screen -Trials 8
& "$lab/Report.ps1" $screen $final -Winner G5
& "$lab/Inspect.ps1" $screen $final -Winner G5
pwsh -NoProfile -File "$lab/Verify.ps1" -Root $final
Remove-Item Env:RAII_COMPACT
```

The FirstItem projects are already in the solution. Without the environment switch they reproduce the previous C4 study. The compact range generator reconstructs G5 for Package and Replica unless FrozenScreen is used. A missing Tier1 body can be retried with the Trace stage and the affected mode only.
