# RaiiTracker performance and lifetime checks

The [scan dispatch study](ScanDispatch/README.md) compares 44 variants and 14 follow-ups against ten controls. See [changes in input distribution](ScanDispatch/Results/ByShape.csv), [AOT rotations](ScanDispatch/Results/FinalRank.csv), [JIT rotations](ScanDispatch/Results/JitFinalRank.csv), [machine code](ScanDispatch/Results/Sizes.csv) and [reproduction steps](ScanDispatch/Replay.ps1).

The [bulk registration study](BulkScan/README.md) compares 43 candidates and six combinations against nine references. See the [size and scan results](BulkScan/Results/FinalComparison.csv), [JIT rotations](BulkScan/Results/JitFinalRank.csv), [BenchmarkDotNet pairs](BulkScan/Results/Shipping/Bulk.csv) and [machine code](BulkScan/Results/Code.csv).

The [branch and layout study](BranchLayout/README.md) compares C6 with eight baselines on P and E cores. See the [AOT rotations](BranchLayout/Results/FinalRank.csv), [JIT rotations](BranchLayout/Results/JitFinalRank.csv), [paired JIT checks](BranchLayout/Results/Shipping/Pairs.csv) and [layout sensitivity](BranchLayout/Results/LayoutSummary.csv).

The [range dispatch study](RangeDispatch/README.md) tests 31 variants and their follow-ups against seven references. See the [independent releases](RangeDispatch/Results/Release/ProductionRank.csv), [five layouts](RangeDispatch/Results/Tail/Matched/AcrossLayouts.csv), [optimized JIT code](RangeDispatch/Results/Release/Shipping/Sizes.csv) and [Native AOT methods](RangeDispatch/Results/Release/Methods.csv).

The [Native AOT layout study](Footprint/README.md) compares 28 candidates and five follow-ups against six references. See the [layout comparison](Footprint/Results/AcrossLayouts.csv), [shipping measurements](Footprint/Results/ProductionComparison.csv) and [method sizes](Footprint/Results/Methods.csv).

The [overflow and compaction study](Spill/README.md) compares 27 candidates against five baselines. See the [independent production runs](Spill/Results/Shipping/ProductionComparison.csv), [writer order control](Spill/Results/Shipping/WriterOrder.csv) and [shared and private tracker latency](Spill/Results/Shipping/Lanes.csv).

The [hot registration comparison](HotRange/README.md) measures three range APIs on four baselines, 27 candidates and six follow-ups. See the [production timings](HotRange/Results/ProductionComparison.csv), [linked code](HotRange/Results/Linked.csv) and [memory readings](HotRange/Results/Resident.csv).

The [primary slot reuse study](SlotReuse/README.md) compares 22 range loops with L2, G5 and Mix1. See the [independent production builds](SlotReuse/Results/CombinedComparison.csv), [same-core comparison](SlotReuse/Results/Balanced/FreshComparison.csv) and [reentrant failure probe](SlotReuse/Race.cs.txt).

The [G5 and Mix1 comparison](Registers/README.md) covers 28 range loops, eight finalists and two builds per policy and collector. See [production timing](Registers/Results/CombinedComparison.csv), [linked x64 registers](Registers/Results/Registers.csv) and [the disassembly](Registers/Results/Native.asm.txt).

The [Native AOT range study](CompactRange/README.md) compares 28 candidates and two extra combinations with C4. See [independent dual builds](CompactRange/Results/IsolatedRank.csv), [production timing and A/A controls](CompactRange/Results/ShippingComparison.csv) and [linked code sizes](CompactRange/Results/LinkedCode.csv).

The [first registration study](FirstItem/README.md) compares 29 variants, two fallback experiments and the frozen C4 implementation. See [independent Native AOT executables](FirstItem/Results/ShippingSummary.csv), [A/A controls and timings](FirstItem/Results/Comparison.csv) and [paired BenchmarkDotNet results](FirstItem/Results/Bench/Paired.csv).

The [cache sizing comparison](HintLayout/README.md) evaluates 28 ways to preserve the first allocation hint while reusing warm weak handles. See [fresh-process registration](HintLayout/Results/Trials.csv), [stack references and machine code](HintLayout/Results/FinalCode.csv) and [paired BenchmarkDotNet results](HintLayout/Results/Bench/Paired.csv).

The [capacity and release study](LifetimeCost/README.md) measures cold batches, single-item registration, disposal and sustained load through 16,384 guards. See the [paired BenchmarkDotNet results](LifetimeCost/Results/Bench/Paired.csv), [candidate matrix](LifetimeCost/Results/Screen/Summary.csv) and [breakdown by size](LifetimeCost/Results/Confirm/Sizes.csv).

The [recovery study](Recovery/README.md) covers reentrant disposal, retries and weak handle reuse. See the [lifecycle results](Recovery/Results/LifecycleSummary.csv), [batch timings](Recovery/Results/Direct.csv) and [offline report](Recovery/Results/Report.html).

The [previous batch implementation](TailCheck/README.md) shares weak handle reuse across JIT and Native AOT. See the [paired comparisons](TailCheck/Results/Direct.csv), [offline report](TailCheck/Results/Report.html) and [candidate screen](TailCost/README.md).

The [original Duo comparison](ReleaseCheck/README.md) covers the 7b42dc2 batch loop. See [results by runtime](ReleaseCheck/Results/Report.html), [cost by type count](ReleaseCheck/Results/Diversity.csv) and the [candidate screen](AdmissionCost/README.md). Earlier studies use the original B32 as their control.

The [T4 and V1 follow-up](ExitPolicy/README.md) tests a fixed AOT fallback, earlier exit and a separate suffix. See the [offline results](ExitPolicy/Results/Report.html) and [rankings](ExitPolicy/Results/Ranking.md).

The [type specialization study](Specialization/README.md) compares 46 strategies on 171 inputs, including periodic sequences and mismatched PGO training. See the [offline explorer](Specialization/Results/Report.html), [rankings](Specialization/Results/Ranking.md) and [per-element repeat evidence](Specialization/Results/Repeated.csv).

The [loop layout study](LoopLayout/README.md) compares TrackRange and three TryTrackRange scenarios under matched and mismatched PGO training. Explore the [offline results](LoopLayout/Results/Report.html) and [rankings](LoopLayout/Results/Ranking.md).

The [managed type cache study](Transitions/README.md) compares holding the first type, reseeding, independent family budgets and a cache-free Native AOT branch. See the [interactive results](Transitions/Results/Report.html) and [isolated GetType costs](Transitions/Results/TypeCostSummary.csv).

The [cache admission study](Admission/README.md) tests collectible loaders, type diversity and changes after a cache conflict. The [offline comparison](Admission/Results/Report.html) covers both GC modes, JIT with and without PGO, and Native AOT.

The [U–Y dispatch study](Routing/README.md) compares 26 validation strategies with six controls. See [results by GC, PGO and input](Routing/Results/Report.html), [executed comparisons](Routing/Results/Instructions.csv) and [the runtime version control](Routing/Results/PreflightSummary.csv). All experimental code stays outside the package.

The [adaptive validation study](Adaptive/README.md) compares 47 Q, R, S and T variants against B32, L2, N4.2 and P3. Explore [periodic inputs and distribution changes](Adaptive/Results/Report.html), [worst-case search](Adaptive/Results/Search.csv) and the [GetType memory control](Adaptive/Results/Prime.csv).

The [N1–N5 study](Reuse/README.md) compares [inheritance depth and type diversity](Reuse/Results/Report.html), [repeated type comparisons](Reuse/Results/Duplicates.csv) and [independent AOT working sets](Reuse/Results/SoloMemory.csv).

The [M1–M5 study](Shared/README.md) measures shared interface calls, [executed type comparisons](Shared/Results/TypeCounts.csv) and [isolated Native AOT memory](Shared/Results/SoloMemory.csv).

The [combined K1, K3 and I4.1 study](Joined/README.md) isolates the effects of split validation and Add inlining, including [four dedicated writers](Joined/Results/Writers.csv) and an [interactive training grid](Joined/Results/Report.html).

The [I1–K7 study](Inlining/README.md) compares inlining, mismatched training, machine code and working set. Select a policy in the [interactive grid](Inlining/Results/Report.html) or read the [full tables](Inlining/Results/Report.md).

The [H1–H5, B-X04 and Z1–Z3 experiments](ProbePolicy/README.md) compare periodic inputs, adversarial arrangements, machine code and working set. Explore the [heatmap](ProbePolicy/Results/Report.html) or the [detailed tables](ProbePolicy/Results/Report.md).

The [G1–G5 experiments](HotPath/README.md) compare registration, full lifecycle, code size and measured working set. Explore the [offline comparison](HotPath/Results/Report.html) or the [full results](HotPath/Results/Report.md).

The [F1–F5 study](Fallback/README.md) compares hit rates, ordering and weak lifetimes across JIT and Native AOT. Open the [offline heatmap](Fallback/Results/Fallback.html) locally to inspect individual configurations.

See [registration validation and Native AOT](Validation/README.md) for E1 through E6, PGO and GC comparisons. See [direct argument overloads](Overloads/README.md) for D3 and D4, including source compatibility and results by argument count. See [batch registration](Batch/README.md) for the API comparison and per-chunk data. For the BenchmarkDotNet suite, paired CAS experiments and contention results, see [Tracker synchronization](Sync/README.md). The older `C` variant below is an array cache baseline. The synchronization variant is named `CasC`.

[Measured results](Results/README.md) Â· [Production tracker](../../src/TedToolkit.Raii/RaiiTracker.cs) Â· [Regression tests](../../tests/TedToolkit.Raii.Tests/RaiiTrackerTests.cs)

Use PowerShell 7.2+, the repository SDK and the .NET runtimes being measured. Reports use the .NET standard library. Run one benchmark at a time from the Raii repository root. Benchmark projects are grouped in the solution and excluded from the package. Run Sync and HandleCosts through their drivers to select generated sources.

~~~powershell
# Check report calculations and invalid input rejection without running benchmarks.
dotnet run --project benchmarks/RaiiTracker/Reports -c Release -f net11.0 -- test

# Smoke test the current code, then compare short registration batches.
./benchmarks/RaiiTracker/Run.ps1 -Validate

# All frameworks, both GC modes, both tracker finalizer settings.
./benchmarks/RaiiTracker/Run.ps1 -Profile Full -Framework net11.0,net10.0,net9.0,net8.0 -Validate

# Larger batches to investigate noisy four-worker results.
./benchmarks/RaiiTracker/Run.ps1 -Profile Parallel

# Separate the cost of the synchronization object from the cost of segmented storage.
./benchmarks/RaiiTracker/Run.ps1 -Variants D3,Lock,Current

# Compare the first overflow allocation and the previous single-array policy.
./benchmarks/RaiiTracker/Run.ps1 -Variants C,D2,D3 -Profile Full

# Earlier storage designs, using the same callbacks and measurement protocol.
./benchmarks/RaiiTracker/Run.ps1 -Variants Reference,Cwt,Hybrid
./benchmarks/RaiiTracker/Run.ps1 -Variants Weak,Typed,C

# Isolate handle release from callbacks and iteration on .NET 11.
./benchmarks/RaiiTracker/HandleCosts/Run.ps1
~~~

Use `-Pin` to reproduce the Windows affinity settings on a machine with CPU indices 2, 4, 6 and 8 available. The single worker runs on CPU 4. Use `-Offline` with a populated package cache. The main runner disables tiered compilation by default. Add `-Tiered` to investigate JIT warm-up and dynamic PGO. A machine with at least two available processors is needed for Server GC. Each run checks the actual GC mode. Server GC requests four heaps with dynamic adaptation disabled.

## What each comparison measures

| Variant | Implementation and reason for keeping it |
|---|---|
| Reference | One managed short weak reference per registration. Historical baseline. It may lose the wrapper during finalization even when the child is still rooted. Use Quick for this version. |
| Cwt | Share the managed wrapper through a ConditionalWeakTable. Compare unique registrations against four trackers sharing the same guards. |
| Hybrid | Use local weak handles only when tracker finalization is disabled. Compare the on and off rows. |
| Weak | One GCHandleType.Weak per registration with explicit release. |
| Typed | Use WeakGCHandle on .NET 10+, with GCHandle on older frameworks. No caching. |
| C | Cache one array per thread up to 32 slots. Growth beyond 32 prevents that whole array from returning to the cache. |
| D2 | Keep the primary array, allocate 32 overflow slots on the first spill. Generated from D3. |
| D3 | Keep the primary array, start with four overflow slots. Frozen before the registration optimization. |
| Lock | D3 with a separate System.Threading.Lock on .NET 9+. Includes its extra object and reference. |
| Current | The Release build of the library in this checkout. |

[Baselines](Baselines) contains historical tracker snapshots. Each baseline compiles with the **current** guard classes so changes to the surrounding library affect all variants. These are isolated experiments. The production package contains none of the snapshots or benchmark switches. To compare a future change, keep one snapshot fixed and place the candidate last. The script takes exactly three distinct labels and rotates all six orders. The measured change is relative to the first two variants individually.

## Reading the measurements

- [Probe](Probe/Program.cs) roots the children during measurement. The full cycle includes constructors, Track and synchronous completion of DisposeAsync. The phase experiment creates guards before Track timing and records disposal separately. Timers add a visible fixed overhead to one-item phases. Gen 0 counts for Track and Dispose cover the same combined sample, so do not add them.
- Async uses an already completed ValueTask. Shared registrations count each Track call. Churn disposes each child early to trigger compaction. Retry duplicates one failing guard and reports time per group, including the successful retry. Fallback includes forced collection and a wait for finalizers.
- [Runner](Runner/Program.cs) checks assembly identity in separate load contexts, warms each case for six rounds and records 24 rounds on .NET 11 and 12 on earlier runtimes. Forced GC uses six rounds. A four-worker sample uses independent trackers with dedicated threads and includes a barrier pair. Wall time divided by total items measures throughput. Parallel mode increases the total per round from about 16,384 to 65,536 items and collects 60 rounds.
- [HandleCosts](HandleCosts/Program.cs) measures unpooled handle loops with a fixed shuffle seed. Four trackers share 4,096 guards. The first releases live guards, three skip them. Timed variants isolate the final free loop. Bare measurements time the runtime handles alone. Compare loop order and typed handles within the same run. Instrumentation changes code generation.
- Allocation counts cover managed bytes on the calling thread or the entire process for four workers. They exclude native handle-table memory. The finalizer setting belongs to the tracker. Child guard configuration stays fixed.
- [Summary.cs](Reports/Summary.cs) rejects missing cases, incomplete pairs and duplicate rounds. It reports time and bytes as medians, time quartiles, total Gen 0 counts, the ratio of medians, median paired changes and paired wins. Inspect raw samples when the two changes disagree. Timing thresholds are deliberately excluded from unit tests.

## Verification and artifacts

`-Validate` runs the actual test sources against Current on each requested framework and GC mode. [Layout](Layout/Program.cs) checks public and protected signatures against the other variants, object sizes, slot capacities, primary-array identity, cleared targets, abandoned trackers, thread exit and failed-registration reuse. It also prints observed ArrayPool rental sizes. The x86 layout check runs when the corresponding Windows x86 runtime is present. [Stress](Stress/Program.cs) uses genuinely suspended async cleanup and verifies rooted children, disabled finalization and collectible orphans. Only the diagnostic programs that intentionally violate normal ownership patterns disable project analyzers. Normal library and test builds retain their checks.

For Native AOT on Windows, run from a developer shell with the C++ toolchain installed.

~~~powershell
dotnet publish benchmarks/RaiiTracker/Stress/Stress.csproj -c Release -f net11.0 -p:TargetFrameworks=net11.0 -p:PublishAot=true -r win-x64
./benchmarks/RaiiTracker/Stress/bin/Release/net11.0/win-x64/publish/Stress.exe
~~~

Each invocation prints its unique directory under `output/`. Keep the emitted tracker sources, hashes, runtime configuration, environment logs and raw CSVs together. Start with `Overview.md` for changes by scenario. Open `Tables.md` for navigation or `Comparison.csv` for analysis. The compact results in [Results](Results) are retained in the repository. Large raw outputs and generated binaries are local.
