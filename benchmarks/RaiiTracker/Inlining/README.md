# RaiiTracker inlining and training study

[Interactive training grid](Results/Report.html) · [Full tables](Results/Report.md) · [Mode summary](Results/Summary.csv) · [Protocol](#reproduce) · [Method bodies](Results/Methods.csv) · [Working set](Results/Memory.csv) · [Measurements by training process](Results/Training.csv)

## Decision

Keep the shipping B32 implementation. K3 is the code-size candidate. K1 has the better ordinary Defer registration result in the main JIT grid. I4.1 has a particularly low first-pass p95 under mismatched training. All three leave some slower inputs. The measured working set also rules out a claim that any replacement is guaranteed to use the same resident memory.

No production switch, instance field, type dictionary, extra retained handle or runtime code generation was added. The public call stays the same.

```csharp
using TedToolkit.Raii;

List<int> log = [];
using var first = RaiiGuard.Defer(() => log.Add(1));
using var second = RaiiGuard.Defer(log, static items => items.Add(2));
await using var third = AsyncRaiiGuard.Defer(() =>
{
    log.Add(3);
    return ValueTask.CompletedTask;
});
await using (var tracker = new RaiiTracker())
{
    tracker.TrackRange(first, second, third);
}
Console.WriteLine(string.Join(",", log)); // 3,2,1
```

Use strong references for the intended lifetime. Existing arrays can still be passed to `TrackRange` and `TryTrackRange`. See the [public API guide](../../../README.md).

## Inlining and machine code

In .NET 11 Workstation with tiered PGO, the three registration methods of H34 occupied 6,188 bytes in total. Limiting inlining at the outer call boundary reduced the wrappers to 49 and 6 bytes in K1. Preventing compaction, primary growth and overflow from expanding into the caller further reduced the core from 2,417 bytes to 900 in K3. This separated the cost of the call per batch from the cost of calling a helper per element.

| .NET 11 Workstation | TrackRange | TryTrackRange | Private core | Tracker and nested types | Native AOT total |
|---|---:|---:|---:|---:|---:|
| B | 968 | 983 | 1,041 | 8,213 | 3,487 |
| H34 | 2,159 | 1,603 | 2,426 | 11,577 | 3,619 |
| H52 | 745 | 744 | 794 | 8,059 | 3,738 |
| I12 | 2,144 | 1,427 | 2,410 | 11,119 | 3,596 |
| K1 | 49 | 6 | 2,417 | 7,572 | 3,596 |
| K3 | 49 | 6 | 900 | 6,031 | 3,596 |

First four numeric columns are JIT bytes with dynamic PGO. [Footprint.csv](Results/Footprint.csv) includes separate sums over all observed JIT versions. [MethodSizes.cs](../HotPath/Bench/MethodSizes.cs) collects method-load events on a separate exercise including overflow and compaction. Totals use the last body per method ID, plus a distinct-address sum across versions. Uncalled methods, library code outside the tracker, other call sites and shared framework code are outside this attribution. Each optimized core was checked. Tier promotion, PGO and inlining may differ in other processes.

Native totals sum the ILC MethodCode entries of the tracker and its nested types, excluding the typed C methods from B. I12, K1, K2 and K3 have identical [core hashes](Results/NativeCores.csv) within each of the eight AOT builds. Small timing differences between these versions cannot establish a native advantage from those hints. All 42 independent [minimal .NET 11 Workstation programs](Results/Images.csv) had the same 1,474,048-byte file size and 875,008-byte PE SizeOfCode. Linker layout and alignment can conceal small differences.

## Registration results

Elapsed time changes relative to B32, with the earlier blend warmup. The JIT columns combine both PGO settings. Each entry gives the 0% / 50% / 100% ordinary Defer results for 32-guard arrays. Negative is faster.

| Version | JIT | Native AOT |
|---|---:|---:|
| H34 | +0.67% / −10.57% / −26.16% | −4.50% / −19.37% / −35.76% |
| H52 | +4.23% / −8.38% / −24.96% | −5.87% / −19.89% / −32.80% |
| I12 | −0.57% / −13.04% / −25.89% | −6.16% / −19.02% / −36.24% |
| J31 | −4.33% / −15.99% / −24.70% | −10.82% / −25.65% / −35.56% |
| K1 | +0.57% / −12.58% / −27.77% | −2.35% / −20.10% / −37.01% |
| K3 | +2.83% / −11.60% / −26.77% | −3.61% / −19.27% / −32.20% |

In the first pass with tiered PGO enabled, J31 reduced time on int-state targets across the six other training profiles by 28.23%. Long state increased time by 3.63%. J32 saved 27.85% on interface-typed From but added 2.81% for concrete resource types. These probes target particular closed types, so rankings can change with the application's generic arguments.

In the PGO-on mismatch grid, sharing the state check in K5 increased median time by 5.21%. Moving the validation and disposal check into the K6 helper added 8.29%. The isolated K7 getter cost 4.71%. K1 saved 5.63% and K3 saved 3.27%. Keeping an outer boundary avoids making every miss call a separate method. The controls show why a reduction in machine code alone is insufficient.

Working set deltas for K1 vs B were −30 KiB on, −132 KiB off and −208 KiB native. The K3 values were +116, −66 and +60 KiB. Median within-configuration ranges for K3 were 954, 694 and 1,480 KiB. Use the actual configuration tables to evaluate deployment risks.

### What held up on a second pass

For each target distribution, first divide the elapsed time by that of B in the same process. Below, each cell of the 7 × 7 grid takes the median over four runtimes and two GC modes. The table summarizes its 42 off-diagonal cells with PGO enabled.

| Candidate | First median | Repeat median | First maximum | Same pair on repeat | Repeat maximum |
|---|---:|---:|---:|---:|---:|
| H34 | −4.45% | −1.28% | +6.69% | +8.47% | +9.94% |
| I4.1 | −4.88% | +0.19% | +3.72% | +5.85% | +7.89% |
| J3.1 | −11.23% | −11.67% | +20.02% | +13.97% | +22.08% |
| K1 | −5.63% | −1.09% | +5.90% | +10.13% | +10.13% |
| K3 | −3.27% | −1.09% | +9.44% | +8.10% | +10.05% |

For K3, Blend to From was the first-pass maximum. The repeat maximum came from Blend to Poly. The Blend to From ratio relative to B increased by 10.12% versus training on From itself, measured on the first pass. PGO-off and AOT controls yielded −0.50% and −2.50% on that comparison. The observed gap is consistent with type-sensitive optimization. It cannot identify the causal effect of PGO independently of runtime, placement, case order and noise. K3's PGO-off mismatch median moved from −4.76% to +2.19%. The native mismatch median moved from −5.88% to −4.39%.

K3 cut the PGO-on median attributed total from 9,148 bytes for H34 to 6,231.5 bytes, below B at 7,414 bytes. K1 retained 6,797 bytes. The corresponding Native AOT totals for K1 and K3 were 3,695.5 bytes versus 3,579.5 for B. Median totals can end in a half byte when there are eight observations.

All nonzero allocation readings in both training passes were in the first two measured rotations on .NET 11 Native AOT. There were 1,809 such rounds at index zero and 148 at index one, including 49 positive readings on B overall. The 1,957 positive rounds affected 1,812 of 141,120 policy/target/process groups. None persisted in rotations 2–12. The thread allocation counter alone cannot identify the allocating method.

### BenchmarkDotNet cross-check

The first run covered 4,872 cases. The independent run covered 1,740 cases for 15 selected policies. The rows below give median changes against B across the four .NET 11 JIT settings. Both runs used short monitoring iterations. The machine was shared with other work. Several results changed sign, including H34 on mixed registration and K3 on derived guards. A registration-only gain does not predict the full lifecycle ranking.

| Workload | K1 first | K1 repeat | K3 first | K3 repeat |
|---|---:|---:|---:|---:|
| Ordinary registration | −15.13% | −23.18% | −22.89% | −17.59% |
| Mixed registration | −31.18% | −13.42% | −28.50% | −10.26% |
| Derived registration | −9.45% | −10.11% | +39.63% | −12.84% |
| Ordinary lifecycle | +1.07% | +2.96% | +14.66% | −1.99% |
| Mixed lifecycle | −3.22% | −1.25% | −7.58% | −9.03% |
| Four writers with mixed input | −17.62% | −12.98% | −23.87% | −17.43% |

Use the complete tables for cold storage, overflow, previously disposed guards, direct calls and periodic inputs. Four-writer timings include thread-pool scheduling, lock contention, capacity changes and append work.

## Implementation key

[Generate.ps1](Variants/Generate.ps1) starts with the previous [H implementations](../ProbePolicy/README.md). Each version has its own compiled tracker. Selection happens in the harness. [Policies.ps1](Policies.ps1) lists all 43 IDs. I11 is the base for I2 and I3. I12 is the base for I4, I5, J and K. Thus I21 and K1 test the same outer boundary with and without a private chunk-size parameter.

| ID | Isolated change |
|---|---|
| B, C | B32 production algorithm, plus a pre-typed control sharing B storage. C is only present in the original registration grid. |
| X04, BX, H34, H52 | Previous checked-slot implementation, its generic-dispatch control, merged slow paths, and span foreach with outlined slow paths. |
| I11, I12, I13 | H34 with H52 traversal, then a fixed private 32-item chunk length, then a single rejection exit. |
| I21 | NoInlining on TryTrackRangeCore. |
| I22 | Put the loop in TryTrackRange, remove the private core and prevent inlining of the public method. The loop uses the original constant 32. |
| I23 | Call a non-inlined private core directly from each public entry point. |
| I31, I32, I33 | Prevent inlining of Compact, GrowPrimary or AddOverflow, respectively. |
| I34, I35 | Prevent inlining of both capacity helpers, then of all three cold methods. |
| I41–I45 | AppendLiveLocked / Add hints in order are aggressive/default, default/aggressive, default/default, never/aggressive and aggressive/never. |
| I51 | Outline the unsupported-guard exception. |
| I52 | Join the tracker-state checks after validation, keeping both exact wrapper results in locals. |
| I53 | Use Unsafe.Add only after an unsigned check against the current array length and keep checked fallback access. |
| I54, I55 | H34 already uses a shared post-success count increment. I54 puts fresh allocation first and keeps that shared update. I55 also applies I51 and I52. |
| J11, J12, J13 | Move only validation, validation through the disposal check, or the complete miss into a non-inlined method. |
| J21, J22 | Use a negative validation guard on misses, or a local integer discriminator with a single tracker-state test. |
| J31 | Specialize sealed synchronous and asynchronous DeferredGuard&lt;int&gt;. Test long as an unseen state type. |
| J32 | Specialize sealed RaiiGuard&lt;IDisposable&gt; and AsyncRaiiGuard&lt;IAsyncDisposable&gt;. From with a concrete resource type exercises the fallback. |
| J41, J42 | Isolate the interface disposal getter behind a helper with default inlining or NoInlining. |
| K1, K2, K3 | Apply the outer boundary, the three cold boundaries, or both to I12. |
| K4, K5, K6, K7 | Add I51, I52, J12 or J42 individually to K3. |

J31 and J32 deliberately bound the specialization to statically known closed types. They illustrate the benefit and the cost of adding probes. Each reads the input once. General guard subclasses keep interface dispatch, including reimplemented getters. The tracker still validates null and unsupported elements before checking active state, accepts self and disposed elements in the prefix, and increments the registration count only after a successful append. There is no speculative lookahead across getters or chunk locks.

## Timing protocol

Windows x64, .NET 8.0.34, 9.0.23, 10.0.16 and 11.0.1. Each runtime uses one Workstation heap or four Server heaps, with tiered compilation enabled and Tiered PGO on and off. Eight separately published Native AOT configurations check the actual GC mode. Native code has no Tiered PGO switch.

### Training and mismatch

[Shift.cs](Shift.cs) starts with one training distribution per fresh process. [Patterns.cs](Patterns.cs) constructs the real guards. The two main axes use the same seven distributions.

| Name | 32-item input |
|---|---|
| Plain | Ordinary Defer callbacks |
| State | Explicit int state and a static callback |
| From | Resource wrapped with its concrete generic type |
| Custom | One synchronous and one asynchronous derived type |
| Equal | Eight guards per family across those four families, with both sync and async |
| Poly | 32 closed types of a synchronous user subclass, rooted statically for AOT. This also changes the sync ratio and uses the default finalizer policy. |
| Blend | Seeded 16 ordinary and 16 int-state guards, matching the earlier registration warmup |
| Erased | Holdout with resources wrapped using IDisposable or IAsyncDisposable as the generic argument |
| Long | Holdout with long state |
| Alternate | Holdout alternating ordinary and derived guards at 50% hits |

The main grid contains 7 matched and 42 mismatched training/actual combinations. All 21 holdouts are separate. [Matrix.ps1](Matrix.ps1) runs the full 7 × 10 grid for 42 trackers in every configuration. Five training passes each perform 448 calls per tracker with a pause for tier promotion. Then two untimed rotations and 13 measured rotations mix all ten target inputs, rotating target and policy order. One recorded value covers 32 batch calls on separate trackers, normalized to ns per guard. The construction, disposal and verification of guards happen outside each timed call. The test measures behavior after training with interleaved targets. Later JIT decisions may still adapt. It does not time only the first call after a switch.

[Confirm.ps1](Confirm.ps1) launches an independent process per training profile in reverse policy and target-list order. [Training.csv](Results/Training.csv) contains all 141,120 medians with quartiles, extrema of managed allocation and matched comparisons. [Cells.csv](Results/Cells.csv) groups the ratios across environments for each mode. [Mismatch.csv](Results/Mismatch.csv) reports median, nearest-rank p95 and maximum across 42 cell medians. [Repeat.csv](Results/Repeat.csv) follows the same pair across runs. [Penalty.csv](Results/Penalty.csv) holds the target fixed, normalizes each run to its own B, then measures the effect of changing training. A high relative cost compared with B alone does not identify a training penalty. Compare the controls with PGO off and native code to estimate variability.

### Additional registration and lifecycle measurements

- [Study.cs](Study.cs) retains the earlier 384-case grid, using the same statically compiled calls on JIT and AOT. There are 159 regular cases and controls plus 174 periodic inputs, 45 adversarial schedules and six boundary cases. The grid includes 1, 2, 3, 4, 8, 16 and 32 direct arguments. [Schedules.cs](Schedules.cs) reproduces earlier adversarial masks. No I, J or K version skips elements based on those schedules. Mixed int-state training precedes the main grid. Nine timed rotations follow three warmups, with max(1, floor(512 / length)) repetitions per value.
- [Rates.csv](Results/Rates.csv) collapses the three seeded shuffles per family and configuration before pooling. The score is the geometric mean of relative times at 0%, 50% and 100% ordinary callbacks. [PerCase.csv](Results/PerCase.csv) preserves 396,288 case medians, quartiles, bytes and comparisons with B, X04 and BX. See [Controls.csv](Results/Controls.csv), [Placement.csv](Results/Placement.csv), [Phases.csv](Results/Phases.csv) and [Tails.csv](Results/Tails.csv) for other views.
- [BenchmarkDotNet 0.15.8](Bench/Program.cs) runs 42 trackers × 29 workloads × four .NET 11 JIT settings with MemoryDiagnoser, plus 15 trackers in a separate confirmation. One host per setting uses InProcessEmit, Monitoring, five warmups, 12 retained measurements and no outlier removal. [Benchmarks.csv](Results/Benchmarks.csv) and [Confirm.csv](Results/Confirm.csv) report ns per batch and managed bytes. Warm registration adds 31 guards after one real registration. Cold adds 32 to fresh trackers without priming. Overflow adds 64 after one. Lifecycle includes creation through release. Four writers share one tracker in the contention workload. ProbeOnly measures real calls on already disposed guards. BDN controls its own warmup. The separate training harness keeps the requested pretraining sequence explicit and runs unchanged in Native AOT.
- Some primary timings overlapped diagnostics, validation, image builds or other timing processes. The primary grid used up to six processes on distinct logical CPUs. The independent training passes used different CPU placement with two or four processes. The .NET 11 reverse pass used a restricted processor set where thread pinning may be skipped. BDN primary and confirmation ran under different affinity masks. BDN flagged short iterations. Shared hardware, host load, GC, compilation timing, timer resolution and switch order limit precision. Treat small differences as inconclusive and inspect settings separately.

## Correctness and memory

- The production binaries for net8.0 through net11.0 matched their pre-experiment SHA-256 values. The existing 116 tests passed on all 16 JIT configurations. The 37 new implementations passed all 4,292 generated tests in each configuration. [Validation.csv](Results/Validation.csv) records the counts. [MatrixChecks.cs](MatrixChecks.cs) tests registration, accepted count and cleanup. The shared checks cover ownership, reverse disposal, failures and retry, finalization on/off, mutable input, interface getter effects, and concurrent admission.
- The full set of 42 trackers ran in 24 x64 configurations plus x86 on the installed .NET 10 and .NET 11 runtimes. The combined checks covered 26,208 races, 165,984 boundary cases and 256,620 additional schedules. The measured JIT tracker and weak-entry owner stayed at 40 / 32 bytes on x64 and 24 / 16 on x86. The retained primary array had 32 slots with zero retained overflow capacity.
- The [transition probe](../Fallback/Transitions/Program.cs) removes the previous guard's last external reference during another getter. [Liveness.csv](Results/Liveness.csv) includes 16,800 attempts across ten positions and eight Workstation JIT configurations. Zero previous targets survived the collections in these observations. Exact collection timing depends on the runtime.
- [Resident.ps1](Resident.ps1) starts a new process per policy and round. The 3,024 processes cover 42 trackers × 24 configurations × three launches. Up to seven ran at a time. [Diagnostics.cs](../HotPath/Diagnostics.cs) records initial, warm and post-collection working set, private bytes and managed heap. The summary pairs each configuration's median final working set with its own B. The median paired difference generally differs from subtracting two pooled medians. See [Memory.csv](Results/Memory.csv) for individual configurations, initial-working-set adjustment and ranges. Measurements include process overhead and shared pages.
- The original registration grid recorded zero managed bytes during the timed operations for all 388,032 rows at lengths up to 32. [Allocations.csv](Results/Allocations.csv) retains every positive thread allocation counter reading in the training runs, including the baseline. Each reading spans 32 calls. Guard setup, native allocations and disposal are outside this measure.

## Reproduce

Use a fresh output folder, PowerShell 7.2+, Windows x64 with MSVC and Windows SDK, the repository SDK and .NET 8–11 runtimes. Run from the Raii repository root. The build and publish scripts accept `-Offline` for an already populated package cache. Keep separate framework publishes sequential because they share project assets. Run timing, validation and diagnostics serially when repeating the study. The build after publishing restores the full list of target frameworks.

```powershell
$lab = 'benchmarks/RaiiTracker/Inlining'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/inlining-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Snapshot
& "$lab/Run.ps1" $out -Stage Build
& "$lab/Publish.ps1" $out -Stage Build
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& "$lab/Validate.ps1" $out
& $verify $out -Fallback
& "$lab/Matrix.ps1" $out -Stage Check -Modes native
& "$lab/Matrix.ps1" $out -Stage Pairs
& "$lab/Matrix.ps1" $out -Stage Shift
& "$lab/Run.ps1" $out -Stage Bench -Framework net11.0
& "$lab/Confirm.ps1" $out
& "$lab/Run.ps1" $out -Stage Disasm -Framework net11.0 -GCMode workstation
& "$lab/Transitions/Run.ps1" $out
& "$lab/Resident.ps1" $out -Width 7
& "$lab/Size.ps1" $out
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Fallback
& "$lab/Audit.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

[Analysis/Program.cs](Analysis/Program.cs) validates row counts, sample order, masks, environments, test totals, optimized cores and memory coverage. Run the analysis executable with the extracted `measurements` directory to replay a captured study. The ZIP also contains generated C# source, the measured managed tracker and replay assemblies, BDN exports, maps and raw evidence. The repository [Results](Results) directory is the frozen comparison. For a new run the new tables remain under the chosen output path.
