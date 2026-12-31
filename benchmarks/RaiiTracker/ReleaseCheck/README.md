# Batch registration in the library

[Ranking](Results/Ranking.md) · [Interactive report](Results/Report.html) · [All timings](Results/Timings.csv) · [Source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Tests](../../../tests/TedToolkit.Raii.Tests/TrackRangeTests.cs)

## Decision

Use Duo's two local type slots and one replacement on dynamic runtimes. Use fixed-size generic validation when dynamic code is unavailable. Keep the 32-item lock boundary, existing single-guard route and public signatures. Callers continue to use `tracker.TrackRange(a, b)` and `tracker.TryTrackRange(items, out var processed)`.

The [screen](../AdmissionCost/README.md) narrowed the alternatives. The [release generator](Variants/Generate.ps1) compiles the shipping tracker source under the name PackageTracker beside the historical B32, Exit2Split, Duo and EarlyInline. The production variant uses sealed type patterns and a structured loop. All five use the same guard implementations. The [B32 block](../Batch/RangeBaseline.cs.txt) restores the registration source from d4ab0f1 for earlier generators. The separate [native smoke application](../Validation/Smoke/Program.cs) references the actual library.

| Elapsed time vs B32 | Package | Duo prototype | EarlyInline | Exit2Split |
|---|---:|---:|---:|---:|
| All 171 serial inputs | −8.00% | −8.62% | −8.14% | −3.94% |
| Ordinary Defer | −22.54% | −24.28% | −23.24% | −21.51% |
| Deep inheritance | −14.76% | −16.12% | −15.31% | −16.70% |
| Periodic | −13.91% | −14.36% | −13.93% | −7.93% |
| ABThenPair | −11.49% | −15.08% | −13.52% | −16.52% |
| Distribution changes | −4.47% | −5.53% | −3.47% | +0.04% |
| Polymorphic | +3.36% | +2.72% | +1.56% | +3.01% |
| Four writers | −4.21% | −3.62% | −4.23% | −0.90% |
| Mismatched PGO training | −12.83% | −13.33% | −13.50% | −6.36% |
| BenchmarkDotNet, JIT | −16.43% | −12.64% | −7.74% | −6.80% |

The production loop gave the largest BenchmarkDotNet improvement, near-best four-writer time and smaller PGO-on code than EarlyInline. The prototype led the paired serial sweep by 0.62 percentage points. That margin is small compared with run-to-run variation. The case for adopting the change rests on ordinary callbacks, deep inheritance, repeated pairs and mixed workloads. A workload dominated by many unrelated guard types can favor B32.

## Costs and variation

* [Type count](Results/Diversity.csv) separates two-type reuse (−4.38%) from 4–32 types (+5.39%). The latter cost +10.41% with PGO on. Four distinct types can pay the entire probe and transition cost before the generic suffix. In the original sweep the largest single regression was Server PGO-on Cross3 (+48.56%). [Order sensitivity](Results/Stability.csv) shows 163 of 1,026 serial cells changed sign between orders.
* [Summary](Results/Summary.csv) gives −15.48% with PGO off, −6.84% with PGO on and −1.11% for Native AOT across collectors. Workstation PGO-on measured 512.5 → 352.1 ns for 32 ordinary Defer registrations. Server PGO-on measured 497.9 → 372.9 ns. Registration excludes construction and disposal. Percentages use paired ratios, so dividing separate timing medians can give a different percentage.
* [Workstation](Results/Trials.csv) and [Server](Results/ServerTrials.csv) repeat each PGO-on sweep in two more processes. These tables weight the two order medians equally. The main report pools all 32 rounds per input. With equal order weights the three Workstation results were −18.27%, −24.47%, −23.68%. Server gave +6.21%, −17.85%, −23.38%. The first Server result stays in the main figures. Highly diverse inputs cost more in all six PGO-on processes.
* [API profiles](Results/Api.csv) cover four calling conventions, sixteen actual inputs, ten individual warmups and a mixed warmup. Under mismatched training, TrackRange, discarded count, consumed count and partial progress changed by −16.39%, −16.33%, −16.41% and −1.27%. [Four-writer overlap](Results/OverlapSummary.csv) gives −3.69% for the 39 cells with at least eight rounds of four-way overlap on both sides. Filtering for overlap can favor longer operations.

## Code and storage

* The fast path recognizes the sealed ordinary Defer classes. Other types enter a slot only after validation, and collectible types are excluded. The third distinct cacheable type replaces slot two. The next miss on a non-collectible type hands the current item and remaining span to generic validation. No read ahead, cached disposal flag, private runtime layout or new field is needed. Every item still checks owner state. The generic route preserves self checks and user-defined interface getters. Exceptions leave the accepted prefix intact.
* [Code sizes](Results/Code.csv) cover independent processes. With ABThenPair training, latest tracker method bodies fell from 7,518 to 7,023 B on Workstation and 7,570 to 7,066 B on Server with PGO on. The sum over all generated tiers grew by 2,425 and 2,416 B. PGO-off latest code grew from 3,843 to 4,860 B. Native AOT retained 3,487 B of tracker methods, reduced tracker plus measurement caller by 18 B and left the PE code section unchanged. The generic branch avoids the [AOT type materialization cost](../Transitions/Results/TypeCostSummary.csv).
* [Observed comparisons](Results/Evidence.csv) across 1,024 PGO-on registrations show 440 → 19 repeated constant-type comparisons, 2,232 → 2,776 total recognized comparisons and 993 → 62 class checks. These counts exclude local slot comparisons and the internals of runtime helpers. Training can change the emitted sites substantially.
* [Layout and behavior](Results/Checks.csv) cover all six configurations. JIT layout remained 40 B for the tracker and 32 B for its storage owner. All [loader cases](Results/Loader.csv) unloaded after the test. Some assemblies remained alive during the callback, including the same Workstation PGO-on async case for B and Package.
* [Memory](Results/Memory.csv) uses five independent launches per candidate and configuration. Stable allocation medians were zero. Package idle process working-set medians relative to B ranged from −784 to +188 KiB. The tracker holds no extra persistent storage. Exact process residency depends on code generation and runtime caches.
* [AOT dispatch table](Results/CacheTrials.csv) tracks a separate 512-type stressor under a debugger. Run zero grew to 8,192 slots for Package and 4,096 for B on both collectors. Eight more launches per binary and collector reached 4,096 for Package on both, 4,096 for B on Workstation and 8,192 for B on Server. The larger table costs 131,072 B more. This process-wide growth varied across launches of identical binaries. All 36 stable phases allocated zero bytes.

## Reproduction

Follow the [shared prerequisites](../Specialization/README.md#replay) on Windows x64 with .NET 11.0.1. From the repository root, use PowerShell 7.2+ and a fresh output directory. The timing sweep includes 6,290 summaries including 560 BenchmarkDotNet cases. Separate hosts cover 8,320 API profiles and 320 traced batches. Reports use geometric means of time ratios. The two studies use different candidate sets, so compare policies inside their own cohort.

```powershell
$shared = 'benchmarks/RaiiTracker/Specialization'
$lab = 'benchmarks/RaiiTracker/ReleaseCheck'
$out = 'output/release-replay'
& "$shared/Run.ps1" $out -Lab $lab -Jobs 5
& "$lab/Repeat.ps1" $out
& "$lab/CacheTrials.ps1" $out
& "$shared/Test-Report.ps1" -Lab $lab
& 'benchmarks/RaiiTracker/Validation/Publish.ps1' "$out/shipping" -Framework net11.0 -Offline
dotnet build src/TedToolkit.Raii -c Release -m:1
dotnet run --project tests/TedToolkit.Raii.Tests -c Release -f net11.0
```
