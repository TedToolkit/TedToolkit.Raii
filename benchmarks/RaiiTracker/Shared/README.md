# RaiiTracker shared interface call study

[Interactive training grid](Results/Report.html) · [Complete tables](Results/Report.md) · [Mode summary](Results/Summary.csv) · [Isolated memory](Results/SoloMemory.csv) · [Cache stacks by phase](Results/CacheEvents.csv) · [Executed comparisons](Results/TypeCounts.csv) · [Reproduce](#reproduce)

## Decision

Keep B32 in the library. M2 is the best mixed-workload Native AOT candidate among the five new variants in the paired sweep. M5 has the smallest Native AOT range loop. None eliminates miss regressions across runtimes or guarantees a non-increasing process working set. For example, the isolated Server GC median for 32 polymorphic types increased from 281.2 ns per batch with B to 308.3 ns with M2. Distribution, class mix and process layout matter.

All policies preserve the public array and direct-argument calls. [Public usage](../../../README.md) remains unchanged. Each experimental tracker has the original fields, one weak-handle owner and the existing 32-slot primary cache. The tracker and owner sizes remained 40 and 32 bytes on x64 and 24 and 16 on x86. There is no additional per-type or per-instance cache in the library.

## Candidates

The [generator](Variants/Generate.ps1) starts from [L2](../Joined/README.md). All M policies keep its two Defer probes, fixed 32-entry lock boundary, forced Add inlining and isolated growth/compaction. A synchronous guard cannot be the tracker. Its self check is omitted. Generic getters still dispatch through IRaiiGuard so explicit implementations, exceptions and side effects remain observable.

| Policy | Validation after a miss |
|---|---|
| B | Shipping B32 path, no special Defer checks |
| K3 | Shared state and getter, self comparison for both base types |
| L2 | Separate branches with two interface calls in source |
| M1 | L2 with a shared getter, separate state checks |
| M2 | Shared getter and ordinary state check, separate self branch |
| M3 | M1 plus a cold non-inlined invalid-element throw |
| M4 | M1 plus a non-inlined getter helper |
| M5 | M2 plus the cold throw |

M2 and M5 compare references before reading state in the asynchronous branch. A self reference still reads state and count before accepting or rejecting. Invalid type and null checks precede state reads. No additional user getter runs on a closed tracker. Negative probes cover the accepted prefix, including a throwing getter at index 32, self references, cleanup and explicit interface implementations in both base families.

## Registration and concurrency

Percent change in elapsed time against B, ordered by **0 / 50 / 100%** plain Defer hits for warm 32-element arrays. Negative means faster. The [paired sweep](Results/PerCase.csv) uses 384 inputs with nine rotations on .NET 8–11, both GC modes, both PGO settings and AOT. C is a pretyped control used only in the sweep.

| ID | PGO on | PGO off | Native AOT |
|---|---:|---:|---:|
| K3 | +6.36 / −14.56 / −31.71 | +2.17 / −10.49 / −27.68 | −3.77 / −19.70 / −34.53 |
| L2 | +6.34 / −16.54 / −31.67 | +2.15 / −11.63 / −28.68 | −2.72 / −17.15 / −32.52 |
| M1 | +9.08 / −13.22 / −31.67 | +5.12 / −11.07 / −26.57 | 0.00 / −18.25 / −33.29 |
| M2 | +7.11 / −14.88 / −29.66 | +5.48 / −10.20 / −28.97 | −3.54 / −17.91 / −34.68 |
| M3 | +10.08 / −12.90 / −33.33 | +8.43 / −9.15 / −29.62 | +1.39 / −16.32 / −35.14 |
| M4 | +14.82 / −10.79 / −31.66 | +13.03 / −5.50 / −24.88 | +2.88 / −15.03 / −34.28 |
| M5 | +4.46 / −15.79 / −33.33 | +6.59 / −10.20 / −26.39 | +3.48 / −13.75 / −32.20 |

The [training sweep](Results/Mismatch.csv) uses 7 fresh warmup processes per configuration and 10 actual inputs, 13 rounds each. The repeat reverses policy and input order. Among the 42 mismatched pairs with PGO, M2's median was −1.31% then −3.73%. Its largest slowdown was +15.04% then +7.29%. The time ratios aggregate matched settings. The four timed lanes used logical CPUs 2, 4, 6 and 8. Some training overlapped an isolated pilot build on other cores. Shared hardware, background tasks and scheduling add noise.

The [BenchmarkDotNet suite](../Inlining/Bench/Program.cs) ran 928 cases twice under .NET 11 (29 workloads × 8 implementations × 4 configurations). Each case uses 5 warmups and 12 measurements. [First](Results/Benchmarks.csv) and [repeat](Results/Confirm.csv) show M2 gaining 13.69% and 16.25% on plain registration while losing 6.31% and 10.47% in the Parallel.For mixed test. M5 gained 21.37% and 30.47% on plain registration. Its From times rose by 5.94% and 40.99%. Do not rank close results from these short measurements alone.

The [dedicated-worker control](Results/Writers.csv) starts four persistent threads, each registering 32 batches of 32 on the same tracker per round. Every input has 8 warmups and 32 balanced rotations, including reverse order. For M2 on mixed batches the median paired changes under Workstation were −0.87%, −2.70% and −4.91% for PGO on, off and Native AOT. Server results were +0.07%, −4.05% and −7.02%. The thread intervals include scheduling and overflow. The standard BDN case also includes parallel loop dispatch.

## Executed type checks

A static site count is insufficient. The [instruction probe](Solo/Trace.ps1) launches a separate .NET 11 x64 child under the Windows debugging engine. Each child first warms on mixed Defer and integer state guards. It uses Tier1 method-load addresses, including B's inlined entry and M4's separate getter, or the matching native PDB. It counts instruction hits between markers around one call per input. Timings from these processes are excluded.

[TypeCounts.csv](Results/TypeCounts.csv) contains all 336 batches. `inlineTypeCmp` counts exact-type and PGO guard pointer comparisons. `helperTypeCmp` counts actual target type comparisons inside IsInstanceOfClass, including base-chain traversal. The probe uses return addresses to exclude other callers and checks that the first comparison fires once per class helper call. `typeCmpTotal` adds the two comparison counts. It excludes null tests, reference equality, dispatch stubs, metadata handling and runtime cache lookup internals. `self` and `getterFallback` count self comparisons and unspecialized getter calls separately. The x64 recognizer is specific to the captured .NET 11 instruction shapes. Review the disassemblies when changing SDK or architecture.

| PGO on, 32 entries | Plain | Sync derived | Async derived | Stateful W / S | From | Poly | Stateful getter fallbacks W / S |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 144 | 96 | 256 | 176 / 176 | 176 | 96 | 32 / 16 |
| K3 | 48 | 192 | 352 | 176 / 176 | 272 | 192 | 16 / 16 |
| L2 | 48 | 192 | 352 | 176 / 176 | 272 | 192 | 0 / 0 |
| M1 | 48 | 192 | 352 | 176 / 208 | 272 | 192 | 16 / 16 |
| M2 | 48 | 192 | 352 | 208 / 176 | 272 | 192 | 16 / 16 |
| M3 | 48 | 192 | 352 | 176 / 208 | 272 | 192 | 16 / 16 |
| M4 | 48 | 192 | 352 | 208 / 176 | 272 | 192 | 16 / 16 |
| M5 | 48 | 192 | 352 | 208 / 176 | 272 | 192 | 16 / 16 |

W and S denote Workstation and Server. These are individual training outcomes. Differences between the two processes cannot be attributed to GC alone. The synchronous self comparison count fell from 32 for K3 to zero for all M variants. L2 already saved this comparison. Its two mutually exclusive sites let the JIT specialize both stateful types in this profile. M1–M5 retained one call site and fell back 16 times. In both AOT and PGO-off captures, L2 and the M variants each executed 48, 128, 256, 192, 192 and 128 type comparisons for the first six input columns.

## Machine code

Bytes on .NET 11 Workstation. [JIT totals](Results/Footprint.csv) use latest observed tracker and nested method bodies in a separate exercise. [All versions and per-method sizes](Results/Methods.csv) include other tiers. The [isolated AOT totals](Results/SoloCode.csv) sum tracker and nested MethodCode map entries including cold helpers. [Minimal executable sizes](Results/Images.csv) include runtime and alignment. Comparing the full executable alone can hide small method changes.

| Policy | JIT total on / off | AOT core | AOT total |
|---|---:|---:|---:|
| B | 8271 / 4618 | 601 | 3487 |
| K3 | 6078 / 4646 | 710 | 3596 |
| L2 | 6131 / 4702 | 765 | 3651 |
| M1 | 6099 / 4675 | 739 | 3625 |
| M2 | 6075 / 4674 | 738 | 3624 |
| M3 | 6132 / 4696 | 694 | 3631 |
| M4 | 6094 / 4691 | 728 | 3636 |
| M5 | 6124 / 4691 | 689 | 3626 |

M5 saves 76 bytes in the AOT loop versus L2, but 25 bytes overall. M2 saves 27 bytes overall and still exceeds B by 137 bytes. [Static disassembly](Results/Disassembly.csv) comes from another JIT process, so its core size may vary with tiering and training.

## Native AOT in independent processes

The [solo project](Solo/Native/Program.cs) statically aliases one candidate. Each .NET 11 win-x64 executable was published separately for Workstation and four-heap Server. The report checks the linker map for a single tracker implementation. Nine separate image placements per candidate and GC give 144 sequential processes. A second pass under DbgEng logs every dispatch table allocation with its stack. The two executions agreed on the binary, image base and allocation totals and maxima at every phase. Timing and memory come exclusively from the non-debug executions. No copy of the runtime cache is stored on a tracker.

- Each process starts with a 128-entry table, registers ordinary Defer, then uses a 32-element batch of 32 distinct synchronous derived types. First registration allocated 1,024 bytes in every process. After 32 repeats, the 2,048-batch stable stage had zero measured registration allocations. At that point 5 processes had capacity 128, 131 had 256 and 8 had 512.
- The stress stage cycles through 16 groups of 32 statically rooted types. It measures first use, a second traversal, 1,024 warm batches and a separate 4,096-batch steady period. All 144 reached capacity 4,096. Of those expansions 51 occurred during registration and 93 during disposal. A further 30 reached 8,192 (9 in registration and 21 in disposal). Every stable 512-type registration phase recorded zero bytes. The final ordinary Defer and idle phases did not shrink the tables.
- [CacheEvents.csv](Results/CacheEvents.csv) lists 288 initialization events and 750 expansions. In this runtime an array of capacity N uses `24 + 32 × (N + 1)` bytes. The 4,096 table takes 131,128 bytes and the 8,192 table takes 262,200 bytes. Replacing the former with the latter increases the live array by 131,072 bytes. An allocation reading also includes transient resolution work such as the 32-byte NativeReader objects in the [captured allocation stacks](Solo/Previous/L1-132216.txt). A registration counter alone misses growth during disposal.

The [previous study](../Joined/README.md) measured 132,216 bytes in an L2 block. Three instrumented replays of that same multi-policy binary each show one 131,128-byte CachedInterfaceDispatch array plus 32-byte NativeReader allocations. The [L2 trace](Solo/Previous/L2-132152.txt) has 32 readers (132,152 bytes), [I4.1](Solo/Previous/I41-132184.txt) has 33 (132,184 bytes) and [L1](Solo/Previous/L1-132216.txt) has 34 (132,216 bytes). Run [Verify.ps1](Solo/Previous/Verify.ps1) to check the sums. This accounts for the exact magnitude in a replay. The original L2 block had no stack capture. The debug timings are excluded. This earlier workload accumulated dispatch entries across policies, unlike the single-policy processes here.

The [raw samples](Results/SoloSamples.csv) include bytes within TrackRange, maximum per call, times per batch, GC counts, post-collection managed bytes, process working set and private bytes. Each phase clears its input, calls GC.GetTotalMemory(true), then reads K32GetProcessMemoryInfo. The final idle sample follows 512 ordinary batches and a 50 ms pause. This is a short post-GC snapshot. OS residency can vary independently of live managed allocations. The 512-type workload deliberately exercises more types than the original suite.

| Candidate | W / S stable 32 ns | W / S stable 512 ns | W / S idle working set KiB | W / S runs at 8192, out of 9 each |
|---|---:|---:|---:|---:|
| B | 305.9 / 281.2 | 339.1 / 291.3 | 23184 / 23264 | 0 / 4 |
| K3 | 318.7 / 303.5 | 328.0 / 312.7 | 21796 / 23316 | 3 / 0 |
| L2 | 289.7 / 273.6 | 321.5 / 297.4 | 21732 / 23184 | 1 / 4 |
| M1 | 277.0 / 294.2 | 305.4 / 302.8 | 21892 / 23180 | 2 / 0 |
| M2 | 286.8 / 308.3 | 313.5 / 319.4 | 23172 / 23284 | 0 / 2 |
| M3 | 298.0 / 292.5 | 337.1 / 308.9 | 23148 / 23284 | 4 / 2 |
| M4 | 305.1 / 298.9 | 325.2 / 318.5 | 21636 / 23296 | 4 / 1 |
| M5 | 312.3 / 293.9 | 321.6 / 334.2 | 21600 / 23192 | 2 / 1 |

Each time covers 32 registrations in one array call. The results are medians across placements. Native AOT may already share one dispatch cell between the two L2 calls. Combining the calls can change layout without reducing the number of runtime cache keys. With only nine placements per setting, frequency differences should not be interpreted as reliable policy-specific probabilities. B can reach 8,192 as well. The independent [576-process study](Results/Memory.csv) uses the full matrix executable across .NET 8–11 and is a separate working-set control.

## Validation

Release solution build succeeded with zero warnings or errors. All four production assembly hashes matched the pre-study baseline. The [validation results](Results/Validation.csv) cover 1,856 original and 12,992 candidate TUnit test executions plus 4,608 race, 29,184 boundary and 45,120 schedule checks across the x64 matrix. Additional x86 checks ran on .NET 10 and 11. The four-writer study also runs [both interface getter probes](../Joined/Writers/Native/GetterChecks.cs). Lifetimes deliberately violated by negative tests are isolated from the lifetime analyzer in those test projects. AOT warnings remain enabled. No production source or public call changed.

## Reproduce

Use a fresh output folder, PowerShell 7.2+, Windows x64 with MSVC and Windows SDK, the repository SDK and .NET 8–11 runtimes. Run from the Raii repository root. The build and publish scripts accept `-Offline` for an already populated package cache. Keep separate framework publishes sequential because they share project assets. Run timing, validation and diagnostics serially when repeating the study. The solo diagnostics require Windows dbgeng.dll and local Native AOT PDBs. Keep the copied images in place between Measure and Cache. If the loader changes addresses, collect another matched pair. The build after publishing restores the full list of target frameworks.

```powershell
$lab = 'benchmarks/RaiiTracker/Shared'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/shared-new'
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
& "$lab/Transitions/Run.ps1" $out
& "$lab/Writers/Run.ps1" $out
& "$lab/Resident.ps1" $out -Width 7
& "$lab/Size.ps1" $out
& "$lab/Solo/Build.ps1" $out
& "$lab/Solo/Run.ps1" $out -Stage Measure
& "$lab/Solo/Run.ps1" $out -Stage Cache -Width 4
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 4
& "$lab/Solo/Report.ps1" $out
dotnet build TedToolkit.Raii.slnx -c Release -m:1
& $verify $out -Fallback
& "$lab/Audit.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

The [shared analyzer](../Inlining/Analysis/Program.cs) validates row counts, sample order, masks, environments, test totals, optimized cores and memory coverage. Run the analysis executable with the extracted `measurements` directory to replay a captured study. The supplemental tables use `Disassembly.ps1`, `Solo/Report.ps1` and `Writers/Run.ps1 -AnalyzeOnly` with the same directory. The ZIP also contains generated C# source, the measured managed tracker and replay assemblies, BDN exports, maps and raw evidence. The repository [Results](Results) directory is the frozen comparison. For a new run the new tables remain under the chosen output path.
