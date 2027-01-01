# Native AOT registration after G5

This experiment freezes L2 at 571efad. See the [subsequent primary slot comparison](../SlotReuse/README.md) for the current implementation.

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [28 candidates](Results/IsolatedRank.csv) · [Finalists](Results/ConfirmRank.csv) · [Production vs both baselines](Results/CombinedComparison.csv) · [Machine code](Results/Registers.csv)

## Decision

Use **L2** for the Native AOT range loop. It ranked first in both the independent screen and the five-block confirmation. It improves the warm mix in the production comparison. Its lead on the selection score did **not** reproduce in the holdout. The evidence supports a trade-off for callers with mixed warm batches. It does not establish a universal speedup or eliminate the P16x32 gap to Mix1.

The sealed tracker derives from AsyncRaiiGuard. A synchronous guard can never be the tracker, so only the asynchronous branch needs a self comparison. A self reference still checks the active state and counts as processed when active. The loop increment advances both indices on continue. Unsupported guards still throw before the state check. Non-self custom guards use their interface getter after validation. The slot count is read after that getter, which can reenter the tracker. No public signature, JIT loop, lock boundary, owner field, retained handle capacity, static state or disposal logic changed.

### Confirmation before the production build

The six leaders in the independent screen were joined by the highest-ranked combination there (Mix21) and the shared native screen leader (Mix24). Each row uses five blocks per collector. Figures are percentage changes in time relative to G5, with each column reduced independently.

| Policy | First | Plain | P16x32 | Mixed | Warm | Cold | Score | Range / tracker B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| L2 | +0.46 | +0.77 | −1.74 | −3.72 | −2.64 | −1.28 | −1.56 | 630 / 4,202 |
| J5 | +0.23 | −0.49 | +3.32 | −2.57 | +0.09 | −0.02 | −1.50 | 622 / 4,194 |
| L4 | +1.27 | +0.12 | +1.06 | −0.54 | −1.08 | +1.01 | +0.33 | 628 / 4,200 |
| J4 | −0.54 | +3.06 | +2.06 | −0.40 | −1.22 | −0.95 | +0.41 | 615 / 4,187 |
| Mix24 | −0.44 | +6.57 | +2.39 | +0.92 | +0.28 | −1.94 | +0.83 | 574 / 4,146 |
| K1 | −0.80 | +5.40 | −0.55 | +0.73 | +2.38 | −2.10 | +1.00 | 646 / 4,218 |
| L1 | +1.64 | +6.00 | −0.45 | −0.63 | −0.90 | +1.46 | +1.19 | 664 / 4,236 |
| Mix21 | −0.47 | +6.93 | +3.72 | +0.29 | +1.09 | −1.36 | +1.41 | 575 / 4,147 |

J5's identical range code and −1.50% score show why the ranking alone is insufficient. L2 reduced P16x32 time in nine of ten collector-block pairs, while J5 won five. L2 was also the fastest in each collector's confirmation score. Its smaller alternatives gave up 3–7% on Plain in this shortlist.

### Independent production builds

[Combined](Results/CombinedRank.csv) pools eight fixed-path and eight fresh-path blocks per collector. [Mix1 ratios](Results/CombinedRankVsMix1.csv) use the same launches. The combined row groups both collectors within each block before taking medians. It can fall outside the two per-collector medians.

| Collector and reference | First | Plain | P16x32 | DeepPair | ABThenPair | Mixed | Warm | Cold | Score |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Workstation vs G5 | +0.71 | +0.78 | −1.36 | −4.87 | −4.79 | −2.08 | −1.36 | −1.01 | −0.25 |
| Server vs G5 | +0.90 | +1.11 | +0.23 | −0.73 | −1.36 | +0.53 | −1.98 | +0.60 | +0.38 |
| Both vs G5 | +1.48 | +0.60 | −0.32 | −2.81 | −2.82 | −1.07 | −1.78 | −0.04 | +0.21 |
| Workstation vs Mix1 | −6.02 | −43.22 | +4.44 | +0.36 | −0.72 | +1.28 | −5.35 | −0.16 | −12.44 |
| Server vs Mix1 | −10.24 | −47.55 | +1.05 | +0.06 | −0.11 | +0.81 | −7.36 | +0.84 | −14.19 |
| Both vs Mix1 | −7.37 | −45.44 | +2.68 | +0.15 | −0.78 | +1.11 | −6.51 | +0.10 | −13.50 |

L2 won 11 of the 16 warm distributions in each collector by median ratio against G5. P16x32 moved from +1.01% on fixed paths to −0.95% on fresh paths. Its Workstation candidate A/A delta was +5.67% in the pooled comparison. On Server, P32x2 was +3.97% against G5 and P1x32 was −5.56%. The first registration trade-off is small in absolute terms. Median synchronous times on Workstation were 33.88 ns for G5 and 34.67 ns for L2, and on Server 33.74 and 33.88 ns. These tiny calls include timestamp overhead.

### Allocation and residency

All isolated builds measured 72 B for owner plus holder. Every production warm cell had a median of 0 B allocated during registration. [Fixed-path working sets](Results/ShippingFootprint.csv) differed from G5 by +2 KiB on Workstation and 0 on Server. [Fresh-path medians](Results/FreshFootprint.csv) differed by +8 and −42 KiB respectively. These are process measurements, subject to page placement and GC. The change adds no retained data structure. The samples cannot guarantee identical OS residency on every launch.

### Balanced launch order

As a sensitivity check after the first two runs disagreed on P16x32, [12 additional fresh-path blocks](Results/Balanced/FreshRank.csv) ran both collectors in sequence on logical CPU 4, affinity mask 0xAA1055. Each executable occupied each of the six launch positions exactly twice per GC. This run overlapped shared validation on a different processor mask. Keep these results separate from the earlier holdout.

Relative to G5, P16x32 fell by 2.39% on Workstation and 1.28% on Server. The combined changes were −1.15% for P16x32, −0.67% for mixed, −0.72% for warm, +0.82% for cold, +0.10% for first, +0.01% for Plain and +0.04% on the selection score. [Against Mix1](Results/Balanced/FreshRankVsMix1.csv), P16x32 still cost 2.53% more, while Plain cost 44.76% less and first cost 7.16% less.

[Balanced working sets](Results/Balanced/FreshFootprint.csv) changed by −74 KiB on Workstation and +580 KiB on Server. The Server managed heap medians were both 68,848 B. The two production copies alone had Server working-set medians of 48,818 and 47,666 KiB. The magnitude and sign vary across image placements and runs. There is no evidence of a new retained cache, but a strict zero-increase bound on process memory is unverified.

## Linked code and register allocation

[RegisterReport](Registers.cs) decodes the published Windows x64 PE with Iced, uses the PDB for the method address, checks the map length and executable hash, and compares the linked range bytes between replicas and between L2 and production. [Registers.csv](Results/Registers.csv) contains per-image measurements. [Native.asm.txt](Results/Native.asm.txt) gives all distinct policy names and offsets by GC. The range column counts one method, tracker sums tracker and nested method lengths from the isolated map, and .text is the section in the entire host.

| Variant | Range B | Tracker B | Range instructions | Loop instructions | Register moves | Explicit stack operands |
|---|---:|---:|---:|---:|---:|---:|
| Mix1 | 460 | 4,032 | 145 | 61 | 9 | 0 |
| G5 | 622 | 4,194 | 183 | 99 | 10 | 0 |
| L2 | 630 | 4,202 | 184 | 100 | 10 | 0 |

G5 and L2 use RBX for the tracker, R12 for the current guard, R13D for the index, R15D for chunk length and RSI for the processed-count address. Their count loads target ECX then EDX, entries loads target RAX then RCX, and handle slot loads target RCX then RAX. In L2, the successful synchronous base-type check at +0B1 branches directly to the owner state check at +0D0. It skips the self comparison at +0CB. G5 branches to +0CB and then compares the guard to the tracker at +0D8. L2 also tests the interface result directly. The separate self path accounts for additional code. Neither needs a new register or stack slot in the loop. The .text section stays at 1,576,152 B on Server and 1,327,416 B on Workstation.

The loop interval runs from the target of the first long backward conditional branch through that branch. Stack counts exclude LEA. Register moves count register-to-register MOV only. Field labels use this build's x64 offsets and RBX owner assignment. These are static observations, including mutually exclusive paths. They cannot establish dynamic spill or retired instruction counts. The library uses no layout offsets. [Production trace](Results/ProductionTrace.csv) measured identical JIT range and tracker sizes with PGO off (828 / 4,655 B). With PGO on, the four control and production copies span 1,006–1,030 B across collectors. The JIT path is unchanged.

## Regression evidence and shared-host results

The [TUnit reports](Results/Tests.csv) contain 171 passes in the main Release project and 171 per runtime in the .NET 8–11 cross-target build. [Trimmed Native AOT smoke](Results/Smoke.txt) passed for all four versions with linker and ILC warnings treated as errors. [Recovery tests](../../../tests/TedToolkit.Raii.Tests/Recovery/TrackerRecoveryTests.cs) and [public API smoke checks](../Validation/Smoke/RecoveryChecks.cs) exercise a getter occupying the final slot at 32 and 64 entries. The outer batch must preserve nested and later guards, progress and release order. A self reference after disposal starts must fail with zero progress, including while an asynchronous release is pending. Every independent executable also ran the existing correctness checks before timing.

[Shared trials](Results/TrialsRank.csv) use three hosts per configuration. Rank is the same five-group score. The other three columns use [single-control checks](Results/Checks.csv) across sizes and inputs. Each value is a time delta in percent versus G5.

| Runtime | Rank | Lifecycle | Four writers | Sustained |
|---|---:|---:|---:|---:|
| Workstation JIT, PGO off | +1.34 | −0.34 | −1.27 | −0.81 |
| Workstation JIT, PGO on | +0.23 | −3.20 | +0.95 | −3.43 |
| Server JIT, PGO off | +1.55 | −0.18 | −0.66 | +1.81 |
| Server JIT, PGO on | +0.04 | −3.88 | −2.19 | −4.41 |
| Workstation AOT | −1.19 | −0.07 | −0.98 | +0.70 |
| Server AOT | −0.75 | −0.68 | −2.34 | −1.16 |

The 4,096-item disposal segment measured +1.48% on Workstation AOT and +0.22% on Server AOT. The disposal code is unchanged. JIT, lifecycle and writer timings are useful controls for variance. The balanced experiment overlapped part of the shared runs, and the final regression build overlapped part of Trial3 and the start of BenchmarkDotNet. The independent shipping and fresh-path measurements carry more weight for the production decision.

The [BenchmarkDotNet comparison](Results/Bench/Paired.csv) gave +0.522% and −0.026% on Workstation with PGO off and on, +0.267% and −0.057% on Server, and +0.176% overall. Each of the [252 measured pairs](Results/BenchRounds.csv) recorded identical allocation counts. Seven fresh processes per policy and runtime supplied [memory medians](Results/MemoryMedian.csv). The separate [memory workload trace](Results/Code.csv) covered 23 JIT methods, totalling 4,972 B for both versions with PGO off. Server PGO on recorded 7,934 B for Before and 8,356 B for Package in that trace. Different promotion histories can change these measurements even with the same JIT source. Use the single-policy linked bodies for AOT size comparisons.

## Candidate definitions

[Generate.ps1](Generate.ps1) changes only the fallback range loop and its private helpers. Every variant keeps the public guard contract, 32-item chunks and weak handle ownership. Generated source is for experiments only.

| Family | Variants |
|---|---|
| Slot reuse | I1 re-reads the count on a reuse miss after one threshold check. I2 also reloads the holder through a non-inlined helper. I3 moves insertion on miss into a helper. I4 continues on a reuse hit. I5 combines I4 with the I1 reload. I6 splits reuse before and after scanning. |
| Guard validation | J1 skips self and disposed custom guards early. J2 separates synchronous and asynchronous custom checks. J3 handles self before testing the two base types. J4 continues directly in each skip case. J5 inverts the ordinary synchronous test. |
| Compaction | K1 delegates only threshold crossings to the checked append. K2 isolates the scan check. K3 returns an index or failure sentinel from the scan. K4 shares one check and increment. K5 moves the scan after the hot path and branches back to reuse. |
| Shared continuations | L1 gives synchronous custom guards an early skip. L2 limits the self check to the asynchronous branch and shares both state and getter checks for other guards. L3 shares the getter only. L4 moves the unsupported-type throw out of the loop. |
| Combinations | Mix19 = I1 + J1, Mix20 = I2 + J4, Mix21 = I4 + J1 + L3, Mix22 = I5 + K3, Mix23 = I6 + J4, Mix24 = I4 + K5 + L2, Mix25 = I1 + J3 + L3, Mix26 = I5 + J4 + K3 + L3. |

Different C# variants can lower to identical code. On this toolchain I4 and K4 share a range hash, as do I1, I5 and K5. J5 matches the G5 control. We retained the separate timing rows as extra same-code checks.

## Measurement design

All deltas refer to elapsed time. Negative means faster. [G5](G5.ps1) reconstructs 4e479ee from the C4 snapshot. Before and Twin use G5, Legacy and LegacyTwin use [Mix1](../FirstItem/Native/Mix1.cs.txt), and each candidate has a Copy build. Package and Replica are fresh builds of production. The shared benchmark names distinguish policies. Each independent image contains one policy under the same PackageTracker name.

* [Shared screening](Results/ScreenSummary.csv) runs 34 entries in each of four JIT and two Native AOT configurations, with 12 alternating rounds over 40 cells. Compilation overlapped this exploratory screen. [TraceCode](Results/TraceCode.csv) covers these shared bodies. Tiered PGO applies only to JIT. The profiled registration loop is unchanged across policies.
* [Isolated](Results/IsolatedRank.csv) runs 120 independent publishes in one block, 60 per collector. [Confirm](Results/ConfirmRank.csv) rotates the eight finalists and their copies with both control pairs over five blocks. [Shipping](Results/ShippingRank.csv) uses the original executable paths for eight blocks. [Fresh](Results/FreshRank.csv) copies each executable to a fresh path, verifies its SHA-256 and records the image base for another eight blocks. Each launch uses a new process, measures memory, then times 54 cases in 32 rounds. The first two stages also use fresh paths. Server and Workstation run concurrently on disjoint affinity masks 0x154500 and 0xAA1055 with timed threads pinned to logical CPUs 8 and 4 respectively. They share machine resources. Compare each collector with its own controls.
* [Compare.cs](../CompactRange/Compare.cs) takes the geometric mean of two process medians for each policy, divides by the corresponding G5 or Mix1 pair within the same block, then reports the median of block ratios. A/A compares replicas within one policy. These diagnostics and min/max ranges do not give confidence intervals. The time columns are separate medians. The [score](Results/ConfirmRank.csv) equally weights five ratios on a log scale within a block, then takes the median over blocks. These are first, Plain, mixed, all 16 warm cases and all 16 cold cases. Plain and mixed are deliberately also represented in the larger groups. Size has zero weight. Summary tables preserve the older four-group, single-control metric.
* [First](../FirstItem/Native/First.cs) combines synchronous and asynchronous one-item TryTrackRange calls on new trackers after priming the thread cache. Tail31 starts after one untimed item. [Plain](../Admission/Cases.cs) alternates ordinary synchronous and asynchronous Defer over 32 items. Mixed covers P16x32 (32 types at inheritance depth 16), P32x2, DeepPair and ABThenPair. [Cold](../HintLayout/Native/Matrix.cs) registers 128 owners before cleanup. See [individual cells](Results/FreshComparison.csv) for per-input times, allocations, A/A and block wins against each reference.
* [Three shared trials](Results/TrialsRank.csv) compare six policies per configuration. [BenchmarkDotNet](Results/Bench/Paired.csv) provides 28 paired cold API cases on JIT. [Checks](Results/FinalChecks.csv) include 28 API cases, 15 lifecycle sizes up to 16,384, 16 four-writer loads and four sustained workloads. The checks use a single Before control.

## Reproduction

Use a fresh PowerShell 7.2+ process from the repository root. This run used Windows x64, SDK 11.0.101, .NET 11.0.1, the MSVC toolchain and cached NuGet packages. Adjust the affinity masks to your machine in [Pairs.ps1](Pairs.ps1) and the shared scripts. Start with unused output directories. The single-policy publisher discards each temporary compiler directory after verification. Keep the published PE, PDB and map together through analysis.

```powershell
$ErrorActionPreference='Stop'
$env:RAII_REGISTERS='1'
$root='benchmarks/RaiiTracker'
$lab="$root/Registers"
$first="$root/FirstItem"
$compact="$root/CompactRange"
$screen='output/registers-replay'
$final='output/registers-final-replay'
$dest="$lab/Results"
$all=@(& "$lab/Policies.ps1")
$ids=@('Before','Twin','Legacy','LegacyTwin')+$all+@($all | ForEach-Object {"Copy_$_"})
& "$first/Run.ps1" $screen -FrozenScreen -Stages Build,Trace,Screen
& "$compact/Build.ps1" $screen -Ids $ids -Jobs 7 -Affinity 0xFEABAFF
& "$lab/Pairs.ps1" $screen
& "$lab/Pairs.ps1" $screen -Stage Confirm -Candidates L2,J4,L1,L4,J5,K1,Mix21,Mix24 -Trials 5
& "$first/Run.ps1" $final -Stages Build,Trace
& "$compact/Build.ps1" $final -Ids Package,Replica
$policies='Before,Twin,Legacy,LegacyTwin,Package,Replica'
& "$lab/Pairs.ps1" $final -Stage Shipping -Controls $screen -Trials 8
& "$lab/Pairs.ps1" $final -Stage Fresh -Controls $screen -Trials 8
& "$first/Run.ps1" $final -Stages Final,Trial1,Trial2,Trial3,Bench -Finalists $policies
& "$root/LifetimeCost/Inspect.ps1" $final -HostFolder host -ResultsPath $dest -Policies Before,Twin,Package,Replica
& "$compact/Report.ps1" $screen $final -Results $dest -Winner L2
dotnet "$screen/analysis/Analysis.dll" $screen Registers $dest $final L2
if($LASTEXITCODE){throw 'Register validation failed'}
dotnet "$screen/analysis/Analysis.dll" $final Trace "$final/results"
if($LASTEXITCODE){throw 'Production trace failed'}
Copy-Item "$final/results/TraceCode.csv" "$dest/ProductionTrace.csv"
$check='output/registers-balanced-replay'
$folder="$dest/Balanced"
New-Item -ItemType Directory -Path "$check/single" | Out-Null
foreach($id in 'Package','Replica'){
    Copy-Item -LiteralPath "$final/single/$id" -Destination "$check/single/$id" -Recurse
}
& "$compact/Dual.ps1" $check -Stage Fresh -Controls $screen -Trials 12 -Affinity 0xaa1055 -ThreadMask 0x10
& "$compact/Report.ps1" $screen $check -Results $folder -Stages Fresh -ShippingTrials 12
pwsh -NoProfile -File "$compact/Verify.ps1" -Root $final
if($LASTEXITCODE){throw 'Regression tests failed'}
& "$lab/Evidence.ps1" $final
Remove-Item Env:RAII_REGISTERS
```

The FirstItem host, analysis and BenchmarkDotNet projects are already in the solution. The screen uses frozen G5 for Package and Replica. The final build reconstructs L2 from the [frozen range loop](../SlotReuse/L2.cs.txt). The earlier CompactRange lab continues to use G5 even if production changes. If tier promotion misses the trace window, repeat Trace with the affected mode before reporting.
