# Type identity, unload safety and conflict exit

[Explore all results offline](Results/Report.html) · [Summary](Results/Summary.csv) · [Per-input timings](Results/Timings.csv) · [Executed comparisons](Results/Instructions.csv) · [Code sizes](Results/Code.csv) · [Memory](Results/Memory.csv)

**The package keeps B32.** The strongest conflict-exit experiment was D4. Its overall time improved 6.59%, but it relies on private runtime layout. With PGO enabled, two conflicting synchronous types followed by stable alternating deep guards (`ABThenPair`) cost 33.53% more than B32 on Workstation and 28.09% more on Server. Both forward and reverse sweeps confirmed the loss. D1 lost 31.60% and 29.57% in the same cells. X1 uses ordinary managed checks and came within 0.05% overall, with a 17.19% loss on Workstation PGO-on P1x32. None meets the combined portability, memory and performance goals.

## Comparison

Percent change in registration time relative to B32. Negative values are faster. The 53-input geometric mean weights every input and environment equally. It excludes contention and BenchmarkDotNet. Depth 16 combines one synchronous type, one asynchronous type and alternating families. Shallow covers depth 1 with 2–32 types. Poly covers all 30 heterogeneous depth/width combinations. Changes covers the remaining 12 transition and ordering patterns. Four deep uses four writers sharing a tracker. BDN is the independent eight-input JIT experiment.

| Candidate | Plain | Depth 16 | Shallow | Poly | Changes | Four deep | All 53 | BDN | AOT tracker B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| B32 | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 3487 |
| U1R | -35.27% | -41.22% | +9.34% | +7.93% | -18.97% | -17.10% | -6.93% | -15.73% | 3737 |
| X1 | -37.35% | +0.62% | +4.11% | +2.88% | -5.19% | -0.67% | -0.05% | -3.81% | 3643 |
| A1 | -35.70% | -41.15% | +10.30% | +9.03% | -18.49% | -16.65% | -6.13% | -13.83% | 3867 |
| A2 | -35.26% | -40.38% | +21.71% | +17.03% | -17.02% | -15.21% | -1.84% | -16.29% | 3737 |
| A3 | -35.09% | -41.62% | +9.68% | +8.69% | -19.66% | -17.13% | -6.81% | -20.45% | 3737 |
| A4 | -34.83% | -40.46% | +22.52% | +17.30% | -16.59% | -16.64% | -1.54% | +2.77% | 3737 |
| B1 | -34.32% | -38.39% | +13.57% | +12.34% | +0.72% | -16.00% | +0.55% | +14.37% | 3903 |
| B2 | -34.85% | -40.02% | +4.11% | +3.72% | -0.63% | -17.21% | -4.68% | +2.33% | 4367 |
| B3.1 | -35.86% | -42.47% | +3.23% | +3.17% | -1.05% | -17.65% | -5.74% | +8.37% | 4342 |
| B3.2 | -35.16% | -41.79% | +7.65% | +6.41% | -4.71% | -18.08% | -4.45% | -0.74% | 4520 |
| C1 | -36.04% | -32.67% | -1.06% | +20.80% | -11.26% | -14.87% | +3.32% | +15.69% | 3794 |
| C2 | -33.36% | -37.69% | +11.81% | +10.14% | -16.96% | -15.24% | -4.52% | +11.63% | 3817 |
| D1 | -35.74% | -40.18% | +1.06% | +2.16% | -1.60% | -16.52% | -5.72% | +0.94% | 4342 |
| D2 | -36.26% | -41.53% | +7.21% | +6.53% | -4.91% | -17.00% | -4.56% | -5.49% | 4520 |
| D3 | -35.36% | -39.20% | +6.31% | +5.58% | -4.97% | -13.95% | -4.58% | -10.02% | 4608 |
| D4 | -36.18% | -42.57% | +1.58% | +2.02% | -2.02% | -16.99% | -6.59% | -12.02% | 4342 |
| D5 | -35.75% | -38.58% | +7.15% | +6.00% | -4.48% | -15.76% | -4.06% | -11.49% | 4608 |
| D6 | -36.27% | -33.79% | -1.32% | +4.92% | -1.64% | -15.69% | -2.61% | -4.29% | 4384 |
| D7 | -34.41% | -31.52% | -1.30% | +24.68% | +13.48% | -13.42% | +11.33% | -0.90% | 4649 |

The previous U1R result of +12% used other runtimes and a different workload mix. Use the U1R row above for paired comparisons. B3.1 and D1 share the same algorithm, as do B3.2 and D2. They have separate methods, code placement and profiles. Their differences show why small margins should be treated cautiously. D4 and D1 have equal AOT code sizes.

## What the candidates do

The [generator](Variants/Generate.ps1) reuses the Routing controls. B is the production 32-element loop. U1R is the unsafe negative control. X1 uses plain Defer fast paths and a volatile active-state check. C is a reserved entry for the shared call generator, excluded from every sweep. All caches are local to a locked chunk. On a split, the current element has already passed class validation. It finishes through TryTrackLocked exactly once. The tail continues with the next element under the same lock.

| Candidate | Admission and exit |
|---|---|
| A1 | Keep each representative guard alive through a finally block. Changes observable lifetime. |
| A2 | Check the concrete type's IsCollectible on admission. Raw object-header keys still depend on the runtime. |
| A3 | Check the private collectible flag with the current object live. Bypass this check in the verified AOT host. |
| A4 | A2 on CoreCLR, skip admission on the fixed Native AOT host. |
| B1 | A2 with one disabled flag after the first same-family conflict, retaining plain probes. |
| B2 | A2, skip comparisons against empty slots and switch to the B32 tail. Slot emptiness represents the current phase. |
| B3.1 / B31 | A2 with a separate B32 tail. |
| B3.2 / B32Tail | A2 with a separate X1 tail. |
| C1 | Try a single parent lookup before A2. |
| C2 | Remember an untrusted observation. Validate again before admitting a repeat via A2. Replace observations on changes. |
| D1 / D2 | A2 with B32 / X1 tails respectively. |
| D3 | C2 with an X1 tail on the first differing observation in a family. |
| D4 | A3 with a B32 tail. |
| D5 | Delayed A3 with an X1 tail. |
| D6 | One parent lookup before D4. |
| D7 | One parent lookup before D5. |

These experiments are specific to Windows x64 .NET 11.0.1. [Probe.cs](Variants/Probe.cs) reads a private bit and parent offsets. A runtime capability flag alone does not identify a runtime. The two hosts check their execution mode, and the loader test checks real collectible types. This is a controlled environment, with no compatibility guarantee for other builds. Never distribute the experimental assembly. The production library uses ordinary class checks and does not call Probe.

## Correctness and lifetime

* [Checks](Results/Checks.csv) summarize 120 policy/configuration combinations. Each includes 152 prefix and boundary cases, 24 registration/disposal races, getter and exception checks, retry, duplicate and weak ownership tests, and 53 workload checks. Layout checks in all four JIT environments measured 40 B for the tracker and 32 B for its entries object. Returning from overflow kept the 32-element cache and no overflow array. AOT columns for layout are intentionally blank.
* [Loader](Results/Loader.csv) uses actual collectible contexts for sync, async and closed generics with a collectible type argument. A reentrant getter replaces the array and forces collections. All 240 contexts died after the call. 216 died during the callback. A1 held all 12 until return. JIT liveness varies, so a context surviving the callback alone does not prove a leak. Native AOT has no dynamic loader trial.
* [Collision](Results/Collision.csv) injects equality for an invalid item against a real collectible grandchild's previous identity. Only comparisons change. No synthetic pointer is dereferenced. Across both families and prefixes 1–3, U1R incorrectly read the invalid getter in all six cases. The other 18 tested policies rejected all 108 cases with the correct prefix. A1's live witness prevents this scenario and is covered separately. This fault injection does not claim the allocator naturally reused an address.
* [Instrumented loop](Audit/Instrument.ps1) and [probe counts](Results/Probes.csv) run independently of timing. Cache counts cover equality probes against trusted slots. Observations count seen-key comparisons. Null, self and state checks are separate. For P1x32 U1R issued 64 slot probes, B2 issued one and D4 issued four. D4 reduced plain probes from 64 to four. For DeepPair, D4 still hits 30 times. D3 hits 28 times.

## Machine code and memory

[Debugger traces](Results/Instructions.csv) cover 2,520 batches of 32 items on a separate 21-input witness set. Each trace uses one compiled candidate. The debugger records executed inline type comparisons, class helper calls and actual comparisons inside the helper, filtered by return PC. The script checks that first comparison hits match call counts. JIT parent comparisons are included in inline hits. Native parent comparisons have their own column. Variable key comparisons are in the separate audit. Helper calls and their internal comparisons should never be added together as type tests.

With Workstation PGO off, AltDeep took 48 class calls and 848 helper comparisons on B32, three and 53 on D4, six and 106 on D3. For Poly, B32, U1R and D4 all used 32 calls and 64 helper comparisons. D6 removed those calls but used 96 inline comparisons. The parent shortcut helped shallow cases and added overhead deeper in the hierarchy.

[Code](Results/Code.csv) sums the last recorded body of each observed JIT method ID, including nested tracker methods, and separately reports cumulative bytes across tiers. Tier 1 can inline the core into TrackRange. AOT totals use each candidate's linker map and the whole PE .text virtual size. D4 grew from 3,487 to 4,342 tracker bytes and added 832 bytes to .text under both GCs. Workstation JIT tracker bytes went from 3,843 to 4,989 without PGO and 7,383 to 6,603 with PGO. The latter still emitted more bytes across all tiers.

[Memory samples](Results/Samples.csv) contain 600 fresh processes, five per cell and 12 phases each. Each AOT binary runs at the same path. Stable512 median registration allocations were zero for all 120 cells. The median idle AOT managed heap was 160,744 B on Workstation for all policies. On Server it was 160,936 B for 16 policies including B32 and D4. X1, A1, B2 and D7 measured 292,008 B. Runtime table expansion and address placement can affect this difference. Heap samples alone cannot establish causality. D4's median Server working set was 24,150,016 B versus 23,076,864 B for B32. OS working sets fluctuate. Identical field layouts and steady allocations do not establish a resident-memory bound.

## Measurement and replay

Windows x64, SDK 11.0.101, .NET 11.0.1, Workstation and four-heap Server GC. Each GC uses tiered JIT with PGO on and off, plus Native AOT. AOT has no tiered PGO toggle. The package also passed the independent Native AOT smoke host on .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1. Only the production package targets all four versions.

* [Cases](Cases.cs) statically roots 1, 2, 4, 8, 16 and 32 types at each of the same six inheritance depths. P16x2 denotes two synchronous types at depth 16. Plain alternates sync and async Defer. Boundary and Reset span 64 elements, with a median 336 B overflow allocation for all candidates. The other 51 inputs use 32 elements and have zero median allocation in the paired run.
* Single-batch timings rotate policy order for 16 rounds of 24 registrations in both directions. The time column is a median. The percentage is the median of 32 same-round ratios to B32. The two passes are shown separately. Input setup and cleanup are outside the timer.
* Four persistent threads register 128 batches per round in 32 measured rounds per input. Timing spans the first start to the last finish. Only 14,394 of 30,720 rounds overlapped across all four worker intervals. All rounds remain in the report. This measures four submitted writers under the observed scheduler, with no guarantee of simultaneous execution.
* [BenchmarkDotNet samples](Results/Bdn.csv) cover 640 JIT cases and 7,680 measured iterations. The in-process Monitoring job pretrains all policies, then uses six warmups and 12 iterations of 256 registrations. The time ratio uses separate medians. Owners coexist until cleanup so storage allocations differ from the single-batch run. BDN runs are short and sensitive to placement. The same paired harness covers JIT and AOT. Keep the suites separate.

Run these commands from the repository root in PowerShell 7 with the pinned runtime, restored NuGet cache, MSVC, Windows SDK and debugger installed. The scripts use the measured machine's processor masks. Adjust those masks if the available CPU set differs. Use a fresh output directory when changing the generator.

```powershell
$lab = 'benchmarks/RaiiTracker/Admission'
$out = 'output/admission-replay'
pwsh -NoProfile -File "$lab/Run.ps1" $out
pwsh -NoProfile -File "$lab/Solo.ps1" $out
pwsh -NoProfile -File "$lab/Observe.ps1" $out memory
pwsh -NoProfile -File "$lab/Observe.ps1" $out trace
pwsh -NoProfile -File "$lab/Finish.ps1" $out
```

Run.ps1 builds and checks the hosts, runs the paired and four-writer workloads, and runs BenchmarkDotNet. Solo builds 40 native images and 20 JIT hosts. Observe records isolated memory and debugger data. Finish reruns the unmeasured audit and rebuilds the CSVs and offline report. Full machine-dependent logs remain under the output directory.

