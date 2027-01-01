# RaiiTracker combined inlining study

[Training grid](Results/Report.html) · [Full comparison](Results/Report.md) · [Summary by mode](Results/Summary.csv) · [Isolated effects](Results/Effects.csv) · [Four dedicated writers](Results/Writers.csv) · [Assembly](Results/Disassembly.csv) · [Working set](Results/Memory.csv)

## Recommendation

Keep the existing B32 implementation in the library. L2 is the most promising combination for high hit rates, but it still loses on some misses and concurrent workloads. A strict limit on additional machine-level type comparisons also excludes it for the observed PGO profile. No production code or API changed in this study. Existing `tracker.TrackRange(first, second, third)` calls stay valid. See the [public API examples](../../../README.md).

### Registration

Time changes versus B32 for warm arrays of 32 guards, in percent. Each entry shows 0% / 50% / 100% ordinary Defer. Negative is faster. The table is from the mixed warmup sweep. The training grid below uses separate processes and a different sampling protocol.

| Policy | Tiered PGO on | Tiered PGO off | Native AOT |
|---|---:|---:|---:|
| K1 | +3.62 / −13.64 / −24.41 | +4.67 / −9.58 / −25.18 | −0.42 / −17.57 / −33.34 |
| K3 | +3.36 / −12.97 / −27.01 | +3.54 / −10.93 / −27.64 | −3.97 / −17.56 / −32.95 |
| I4.1 | +3.16 / −14.94 / −26.99 | +7.74 / −6.45 / −23.84 | +2.88 / −14.11 / −31.65 |
| L0 | +5.97 / −14.03 / −22.12 | +8.88 / −4.92 / −24.84 | −1.42 / −17.22 / −33.00 |
| L1 | +4.08 / −13.27 / −23.24 | +8.11 / −6.81 / −26.97 | 0.00 / −15.44 / −30.13 |
| L2 | +3.01 / −13.95 / −28.03 | +1.41 / −11.25 / −31.27 | +0.68 / −17.61 / −33.48 |

With PGO, L2 reduced the median of 42 mismatched train/actual pairs by 2.33% on the first pass and 4.02% on the second. The slowest pair increased by 7.64% on Blend → Poly and 13.19% on Blend → From respectively. On the second pass the mismatched target medians were +0.44% for stateful Defer, +3.10% for From and +4.98% for custom guards. A good overall median can conceal a regression on every one of these miss families.

### Inlining and comparisons

The .NET 11 Workstation Tier1 [disassembly](Results/Disassembly.csv) shows why dropping a source comparison did not guarantee a smaller loop. With PGO off, L0 and L1 retain one call to Add in the loop. K3 and L2 inline it. With PGO on, all four inline Add. Splitting the miss path gives the JIT two interface sites to specialize. In this capture each specialized site compares a type pointer again before reading state. The two sites are mutually exclusive. A static count does not establish how many comparisons execute per guard. The [counter](Disassembly.ps1) matches the observed x64 pointer-immediate sequence and is sensitive to register allocation.

| Policy | Tier1 core on / off, bytes | PGO pointer comparisons | PGO fallback getter sites | JIT total on / off, bytes | AOT total, bytes |
|---|---:|---:|---:|---:|---:|
| B | 1056 / 655 | 3 | 1 | 8219 / 4618 | 3487 |
| K1 | 2421 / 769 | 5 | 2 | 7544 / 4646 | 3596 |
| K3 | 889 / 769 | 5 | 1 | 6046 / 4646 | 3596 |
| I4.1 | 2421 / 662 | 5 | 2 | 11375 / 4438 | 3612 |
| L0 | 900 / 662 | 5 | 1 | 6015 / 4438 | 3612 |
| L1 | 1000 / 714 | 6 | 2 | 6169 / 4490 | 3667 |
| L2 | 1000 / 825 | 6 | 2 | 6171 / 4702 | 3651 |

[Totals](Results/Footprint.csv) use a separate process and the latest observed JIT method bodies on the tracker and nested types. Different training can produce slightly different cores. AOT totals sum the attributed MethodCode entries in ILC maps. The seven independent [minimal images](Results/Images.csv) each measured 1,474,048 bytes with a PE SizeOfCode of 875,008 bytes. Whole-image sizes can hide differences in method bodies.

### Four writers and memory

On the BenchmarkDotNet mixed contention workload the first and repeat medians for L2 were −20.90% and −24.98%. L1 measured −22.63% then +8.81%. Registration-only BDN results also varied widely, including −20.82% and −0.36% for L2 on plain guards. Avoid extrapolating the paired registration sweep to end-to-end throughput.

| L2 mixed input, four dedicated workers | Workstation | Server |
|---|---:|---:|
| PGO on | +3.78% | −5.24% |
| PGO off | −4.22% | −4.55% |
| Native AOT | −5.59% | −1.54% |

In this second protocol L2 won only 11 of 28 Workstation PGO-on rounds for mixed inputs. Custom guard results ranged from −0.93% to +7.81% across the six environments. This does not support a general concurrency guarantee.

The measured tracker and handle owner remained 40 and 32 bytes on x64, 24 and 16 bytes on x86. The cache still holds at most one 32-slot primary array per thread with no retained overflow. Across 504 process measurements L2 median paired final working-set deltas versus B were −56 KiB with PGO, −488 KiB without and −574 KiB native. The corresponding median within-environment ranges for L2 were 1,014, 2,458 and 1,050 KiB. These ranges, concurrent sample collection and build activity limit precision. The measurements cannot guarantee unchanged resident memory.

In the paired sweep one of 72,192 warm case medians at 32 entries or fewer had a nonzero maximum allocation reading (K3, .NET 10 Server PGO-on, asynchronous From). In the separate training runs 636 of 23,520 cells had nonzero readings, all in Native AOT, including baseline B. See [all such rounds](Results/Allocations.csv).

The largest observation was 132,216 bytes in one block of 32 calls on .NET 11 Server Native AOT. It appeared for L2 with 32 distinct derived types in the first timed round after Plain, State or Blend warmup. A [separate replay](Results/AllocationReplay.csv) of the identical executable in 24 fresh processes reproduced the large reading in 12/12 forward runs at zero-based position 39 and 0/12 reversed runs. The reversal changes both policy and input order. The thread allocation counter cannot identify the allocating code or retained bytes. This evidence establishes order sensitivity and leaves the cause unresolved.

## Design

The [earlier experiment](../Inlining/README.md) found a useful batch boundary in K1, cold storage boundaries in K3 and competitive mismatched training results for I4.1. K3 already includes K1. This study varies the remaining two choices independently. All L candidates inherit the same private non-inlined range loop, inlined append and non-inlined compaction, primary growth and overflow as K3. They all retain exactly the same two explicit ordinary Defer probes as K3. C is a pretyped control in the paired matrix only.

| Validation after both Defer probes miss | Force GuardEntries.Add inline | Let the compiler choose as in I4.1 |
|---|---|---|
| Shared interface call | K3 | L0 |
| Separate synchronous and asynchronous calls | L2 | L1 |

In the [generator](Variants/Generate.ps1), the synchronous branch omits the self comparison because a sealed tracker derives from AsyncRaiiGuard. Each branch retains IRaiiGuard dispatch. A derived class can reimplement that getter, throw or have side effects. The invalid input check precedes tracker state validation. The asynchronous branch still skips self before reading the getter. Only a live entry reaches the original storage logic. All variants preserve chunk size, locking, processed prefix, weak handles, cleanup ordering and finalizer policy. No field, cache, type registry, unsafe layout assumption or dynamic code generation was introduced into the trackers.

The [additional getter tests](Writers/Native/GetterChecks.cs) run after the contention workload. They check both branches with a getter that lies about disposal or throws at index 32, self entries, accepted prefix, cleanup and a closed tracker. The [shared checks](../Validation/Checks.cs), [boundary cases](../Fallback/Boundaries.cs) and [schedule checks](../Inlining/MatrixChecks.cs) also run with each measured tracker.

## Reading the measurements

The scripts share the [inlining protocol](../Inlining/README.md) and [C# benchmark workloads](../Inlining/Bench/Program.cs). The paired matrix uses all 384 inputs, 9 timed rotations, .NET 8–11 x64, Workstation and four-heap Server GC, with Tiered PGO on and off and Native AOT. Training uses seven separate initial profiles and ten actual inputs, 13 timed rounds each, with a second pass in reversed order. Timed threads in the paired matrix and training runs used logical CPUs 2, 4, 6 and 8 in four concurrent processes. This leaves shared hardware and scheduler noise. Native AOT does not use tiered PGO.

[Effects.csv](Results/Effects.csv) reports pairwise elapsed-time changes in percent for each target and GC mode over the training processes. `defaultAddShared` compares L0/K3, `defaultAddSplit` L1/L2, `splitDefault` L1/L0 and `splitForced` L2/K3. Each ratio uses the same input in one process before taking medians. Pass 0 is forward, pass 1 reversed. Both include matching and mismatched warmups. [Mismatch.csv](Results/Mismatch.csv) separately summarizes the 42 off-diagonal pairs from the seven common profiles.

BenchmarkDotNet uses .NET 11, two runs of 29 workloads per candidate per GC/PGO configuration. The short monitoring iterations are useful for comparisons and have substantial variance. The standard contention case uses Parallel.For. The [additional harness](Writers/Native/Program.cs) synchronizes four dedicated threads, each appending 32 batches of 32 entries to one shared tracker. The timer covers earliest worker start to latest worker finish divided by 128. Setup, coordinated release and cleanup are outside the measured interval. This includes contention, allocation of overflow storage and scheduling. Each policy runs 7 warmups and 28 timed rounds per input. `pairedVsB` is the median of per-round changes from B, `wins` counts faster rounds, `overlap` counts rounds where the four worker time intervals intersected. Interval overlap does not establish simultaneous CPU execution. Results include every round. This separate test uses .NET 11 in all six GC/runtime combinations.

## Reproduce

Use a fresh output folder, PowerShell 7.2+, Windows x64 with MSVC and Windows SDK, the repository SDK and .NET 8–11 runtimes. Run from the Raii repository root. The build and publish scripts accept `-Offline` for an already populated package cache. Keep separate framework publishes sequential because they share project assets. Run timing, validation and diagnostics serially when repeating the study. The build after publishing restores the full list of target frameworks.

```powershell
$lab = 'benchmarks/RaiiTracker/Joined'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/joined-new'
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
& "$lab/Disassembly.ps1" $out
& "$lab/AllocationReplay.ps1" $out
& "$lab/Transitions/Run.ps1" $out
& "$lab/Writers/Run.ps1" $out
& "$lab/Resident.ps1" $out -Width 7
& "$lab/Size.ps1" $out
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Fallback
& "$lab/Audit.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

The [shared analyzer](../Inlining/Analysis/Program.cs) validates row counts, sample order, masks, environments, test totals, optimized cores and memory coverage. Run the analysis executable with the extracted `measurements` directory to replay a captured study. The supplemental tables use `Disassembly.ps1`, `AllocationReplay.ps1 -AnalyzeOnly` and `Writers/Run.ps1 -AnalyzeOnly` with the same directory. The ZIP also contains generated C# source, the measured managed tracker and replay assemblies, BDN exports, maps and raw evidence. The repository [Results](Results) directory is the frozen comparison. For a new run the new tables remain under the chosen output path.
