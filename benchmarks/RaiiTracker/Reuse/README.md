# RaiiTracker type validation and reuse

[Interactive comparison](Results/Report.html) · [All policy tables](Results/Report.md) · [BenchmarkDotNet](Results/Benchmarks.csv) · [Actual instruction hits](Results/Duplicates.csv) · [Memory](Results/SoloMemory.csv) · [Machine code](Results/Code.csv)

## Decision

Keep B32 in the package. No public call, production implementation, field or cache changed in this study. The [usage examples](../../../README.md) still apply.

**N4.2 and P3 were the two fastest in both sweeps.** The [repeat after all other experiment processes exited](Results/RepeatScores.csv) placed N4.2 first at −4.42%, followed by P3 at −4.17%. The [repeat grid](Results/RepeatGrid.csv) shows N4.2 at −31.67% for plain Defer and −40.45% for async depth 16, but +20.94% across 32 distinct synchronous types. It cost 218 additional bytes of native tracker code and the two idle working-set medians were higher than B32. The lead over P3 is too small to pick a universal winner. N3.4 led the AOT repeat at −8.61%, with a 9.92% regression on State. [All matched repeat cells](Results/RepeatPairs.csv) are available.

P3 had the best overall time in the initial 30-input sweep, **4.33% less elapsed time than B32**. Its forward and reverse results were −5.31% and −3.41%. Half the inputs deliberately exercise inheritance depth. Giving them that much weight favors a local type record. P3 won on plain Defer (−30.08%) and mixed depth 16 (−27.66%) but lost on round-robin selection among 16 synchronous types (+21.22%). A local type pair solves repeated validation for stable families. It cannot reuse arbitrary runtime dispatch results.

In the [separate .NET 11 build without the internal classification interface](Results/ControlScores.csv), P3 saved 1.06% overall. Its 32-type case took 27.45% longer. P7 and P8 both lost overall. The multi-version AOT sweep favored N3.4 (−8.03%), whose separate .NET 11 result was +1.38%. These are different runtime mixes, training histories, binary layouts and policy sets. Avoid attributing their difference to the interface alone.

## Candidates

[Variants/Generate.ps1](Variants/Generate.ps1) takes the exact loop and storage code from the [shared-call study](../Shared/README.md). B is B32. K3, L2, M2 and M5 are comparison points. C exists in the existing test harness as an unrelated typed control and is excluded from all N scores. The compact IDs N11 through N54 correspond to N1.1 through N5.4.

| IDs | Experiment |
|---|---|
| N11, N12, N13 | Use the object obtained from a type pattern, an `as` expression or a switch arm for the interface getter. |
| N21, N22, N23 | Pass the validated object to an aggressively inlined generic reader, a generic reader with default inlining or two typed helpers. |
| N31, N32, N33, N34 | Inline independent state and getter helpers, outline only the throw, move class validation out of line or move just the async state and getter out of line. |
| N41, N42, N43, N44 | Keep the last type and family, one type per family, require consecutive repeats before reuse or use two managed `RuntimeTypeHandle` values. Each resets inside the 32-entry chunk. |
| N51, N52 | Classify the fallback using a pattern switch or combine classification with state validation. |
| N53 | Add an internal classification interface on the experimental guard bases. This changes type metadata and adds interface dispatch. Experimental only. |
| N54 | Walk both parent chains in one pass using a bounded loop. Includes layout preflight in each range call. Experimental only. |
| P1, P2, P5 | N11, N31 or N13 with the non-inlined N32 throw. |
| P3, P4, P6 | N42, N44 or N41 with separate sync and async interface sites as in L2 plus the N32 throw. |
| P7, P8, P9 | [Confirmation](Control/Generate.ps1) only. P7 and P8 move the async self and getter check out of P3 and P4. P9 runs N54 layout preflight at process startup. |

All fast variants retain both sealed ordinary Defer checks. The regular branch validates null and supported base class before reading tracker state. It reads the user getter via `IRaiiGuard`, checks the async self reference first, and counts the accepted prefix. Neither the disposed state nor a guard instance is memoized. Caching a guard instance could extend a weak target's lifetime. The [explicit getter tests](../Joined/Writers/Native/GetterChecks.cs) cover both base classes and a throwing getter at the first element of a new chunk. The classification interface exists on the lab copies for the whole main matrix. P7–P9 use a separate assembly with that interface compiled out. Treat N53 as unsuitable for production, including where dynamic interface implementations might make interface membership an insufficient base-class check.

[Walk.cs](Variants/Walk.cs) uses runtime-private offsets observed on this machine in the class-check helpers (CoreCLR 16, Native AOT 8). These offsets are not a runtime guarantee. The test verifies known parent links on the measured Windows x64 runtimes, bounds the walk, keeps the guard alive, and uses normal classification when disabled. The confirmation executable refuses to execute P9 without successful startup checks. Do not ship or run the raw walk on unverified runtime layouts. No function pointer, dispatch stub or unmanaged type address is cached. The production library has no dependency on this code.

## Depth and type diversity

[Depth.cs](Depth.cs) defines statically rooted classes at 1, 2, 4, 8 and 16 subclass edges below each guard base. Mixed alternates synchronous and asynchronous elements. Values below are first-sweep changes in elapsed time for P3 relative to B32 across 24 environments and two orders.

| Edges | Sync | Async | Mixed |
|---:|---:|---:|---:|
| 1 | +3.65% | −5.41% | +0.32% |
| 2 | +4.28% | −8.71% | −0.67% |
| 4 | +0.66% | −16.22% | −4.16% |
| 8 | −5.72% | −21.90% | −12.45% |
| 16 | −17.37% | −39.76% | −27.66% |

The [grid](Results/Grid.csv) also shows P3 at +6.45%, +21.01%, +20.78%, +20.71%, +21.22% and +19.52% for 1, 2, 4, 8, 16 and 32 round-robin synchronous types. With two distinct synchronous classes the single sync slot is replaced at every step. Plain uses alternating ordinary Defer, State uses explicit integer state, Long uses long state, From uses a concrete resource and Erased uses the disposable interface. Blend shuffles half plain and half stateful. Alternate uses alternating hits against custom classes. Equal combines eight types. [Paired cells](Results/Pairs.csv) include per-batch ns, the round-matched time change and the sum of bytes in the measured registration intervals for each input.

## Counting actual repetitions

[Trace.ps1](Solo/Trace.ps1) runs the .NET 11 x64 images in separate debugger processes. A width of five was used for the first pass. Eight processes that had no optimized body yet were retried with width two. Only successful optimized captures were retained. Each child warms on a 50% stateful mix before 17 marked batches. The resulting 174 launch configurations cover 2,958 batches. Breakpoint timings never enter the performance data.

[Analysis](Analysis/Program.cs) combines instruction addresses with the ordered hit stream. It counts recognized comparisons with constant exact type pointers, then counts repeats against the same pointer within processing of one element. The first ordinary sync check appears exactly 32 times. B has no fast check and uses its two observed cast and getter sites. The analyzer verifies the observed shape. The N54 layout checks and looping parent comparisons are excluded. Class helper internals, dispatch lookups, comparisons of two variable type records, reference equality and null tests are outside this metric. A reduction in this number alone cannot establish a reduction in total instructions. The recognizer depends on the captured SDK and architecture. Recheck instruction shapes before reuse.

With PGO on, L2 executes 64 repeated inline type comparisons on 32 async subclass entries in both GC modes. P3 executes 1 under Workstation and 2 under Server. For stateful Defer the counts go from 32 to 2. For 32 distinct sync types on Workstation they go from 0 to 32. Plain always takes 48 inline comparisons and zero repeats for fast variants. PGO-off and Native AOT do not exhibit the same repeated speculative comparisons. No dependence on GC alone can be inferred from two different training processes.

## Allocation and residency

[Single-candidate binaries](Results/SoloCode.csv) are separately published for .NET 11 and both GC modes. Their maps must contain one tracker. The experiment uses five image placements per GC and implementation, 290 fresh measurement processes followed by 290 debugger replays. [Raw snapshots](Results/SoloSamples.csv) and [dispatch allocations](Results/CacheEvents.csv) must agree on base address and per-phase allocation totals and maxima. StablePoly measures 2,048 batches with 32 types, Stable512 measures 4,096 batches cycling 16 groups. The final idle sample follows 512 plain batches, 50 ms and collection. All sizes in KiB refer to OS working set unless otherwise indicated.

| Policy | Idle Workstation KiB | Idle Server KiB | Managed B Workstation / Server | AOT tracker bytes |
|---|---:|---:|---:|---:|
| B | 21,660 | 23,000 | 157,552 / 157,720 | 3,487 |
| L2 | 22,688 | 23,792 | 157,552 / 157,728 | 3,651 |
| N42 | 22,700 | 23,852 | 157,720 / 157,896 | 3,705 |
| N53 | 23,480 | 23,340 | 288,624 / 288,800 | 3,604 |
| P3 | 22,712 | 25,148 | 157,720 / 157,896 | 3,741 |
| P4 | 22,732 | 24,028 | 157,720 / 157,896 | 3,749 |

Of the 290 runs, 218 stopped at 4,096 entries, 71 at 8,192, and one P4 Server run reached 16,384 during disposal (524,344-byte array). N53 reached 8,192 in all ten placements. B reached 8,192 once. The runtime's table stayed allocated during the idle sample. The [separate matrix-image study](Results/Resident.csv) covers 2,088 fresh processes, three samples per policy in each configuration. These are short snapshots with OS noise and overlapping ranges. They cannot prove non-increasing memory for a new policy.

All stable independent registrations recorded zero bytes except N54. The [allocation stack probe](Solo/WalkAllocation.ps1) found one 32-byte `System.Version` allocated by the experimental runtime check. An independent P9 startup check removed this cost. [All 360 confirmation cells](Results/Control.csv) for P9 had zero median allocation. P9 still took 30.18% longer overall, including 79.78% longer for Sync16.

[Code totals](Results/Code.csv) include the tracker and nested methods, excluding the C-only TrackEntries control. JIT totals sum the last observed bodies for each method ID in a separate diagnostic exercise. AOT totals sum MethodCode map entries. [Per-method bytes](Results/Methods.csv) distinguish core, cold and helper code. Whole runtime libraries, interface maps and code on unrelated classes are outside the total.

## Validation and interpretation

The Release solution built with zero warnings or errors. [Validation](Results/Validation.csv) covers 1,856 original and 51,968 adapted test executions, 16,704 race, 105,792 boundary and 163,560 schedule checks across the x64 matrix. Additional x86 checks ran on .NET 10 and 11. Production DLL hashes for all four frameworks matched the pre-study snapshot.

The first parallel .NET 9 Server check and a separate confirmation check reported unexpected size from a single allocation window. Both original logs are in the archive. A full serial rerun of the 16 JIT checks passed unchanged. [Inspect](Inspect/Program.cs) measures seven windows of 4,096 uninitialized instances per type and also checks that an assembly load context containing a registered subclass unloads. [All 928 groups](Results/Layout.csv) had at least five exact-size windows, including 232 with seven exact matches. Even B showed occasional excess bytes in a single window. Thread allocations include runtime work. No permanent growth was found. x64 tracker / owner sizes remained 40 / 32 B, x86 24 / 16 B. Only the primary 32-entry array survives recycling. The separate confirmation check now records all seven windows and requires five exact matches.

[The paired sweep](Sweep.cs) covers .NET 8–11 on Windows x64, Workstation and four-heap Server, PGO on, off and Native AOT. PGO applies to JIT only. Each pass uses a fresh process per configuration. After five warmup blocks, a batch holds 32 inputs and each round measures 48 separate registrations. Creation and disposal are outside the timing interval. The 29 policies rotate through every position, then the second pass reverses input and policy order. The median of matched round ratios is computed within each cell. Per-input ratios then take the median across matched cells. Overall, depth, polymorphic and miss scores are geometric means of their input ratios. Miss includes State, From, Custom, Erased and Long. The mixed-depth cases are part of the depth group. The no-marker run uses 15 policies, 15 rounds and .NET 11. [Shifted training](Results/Training.csv) has seven training profiles, ten actual inputs, 13 rounds and two orders. The [mismatch summary](Results/Mismatch.csv) includes only the 63 unequal pairs per policy, order and environment.

[BenchmarkDotNet](Results/Benchmarks.csv) covers 29 policies × 39 inputs × 4 GC/PGO configurations (4,524 reports). Each .NET 11 in-process Monitoring job uses 5 warmups and 12 measured iterations. Registration batches usually contain 31 timed entries after a one-entry seed. Cold and overflow use 32 and 64. Lifecycle includes creation and disposal. Contention uses four Parallel.For writers. ProbeOnly measures already disposed inputs. The [summary](Results/BenchSummary.csv) weights all inputs of each suite equally. The [serial repeat](Results/Confirm.csv) covers B, L2 and P3 in 468 additional cases.

In the serial check, P3 took 34.95–53.32% less time for A16 across four configurations, but 15.74–41.89% more for Poly. For plain Defer the changes were −20.06%, −21.74%, −19.61% and +0.28% in Workstation on/off and Server on/off order. The four-writer case saved 4.00%, 17.19%, 8.46% and 5.11% in that order. This is a scheduling-sensitive case with a single mixed workload.

The broad sweep and the first BenchmarkDotNet pass shared the machine with other builds, diagnostics or memory processes. Sweep threads used CPUs 2, 4, 6 and 8. The two BenchmarkDotNet lanes used distinct CPU masks. Training ran on 18, 22 and 24. Diagnostics use separate processes. Environmental load, scheduling and process layout affect timings. Inspect the median, minimum and maximum before acting on a single result. The serial confirmation ran after the other jobs exited, on the same four logical processors for each environment. It carries more weight for the three finalists. The evidence does not establish a universally fastest policy.

## Reproduce

Use the repository SDK, .NET 8–11, PowerShell 7.2+, MSVC, Windows SDK, local dbgeng.dll and AOT symbols on Windows x64. Run from the Raii root with a fresh output folder. The measured machine exposed 28 logical processors. Select available CPUs on other systems. The scripts accept `-Offline` for a populated local package cache. Complete builds before timed runs, and avoid rebuilding while the benchmark DLLs are loaded.

```powershell
$lab = 'benchmarks/RaiiTracker/Reuse'
$verify = 'benchmarks/RaiiTracker/Validation/Verify.ps1'
$out = 'output/reuse-new'
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& $verify $out -Snapshot
& "$lab/Run.ps1" $out -Stage Build
& "$lab/Publish.ps1" $out -Stage Build
& "$lab/Solo/PublishAll.ps1" $out -Width 4
dotnet build TedToolkit.Raii.slnx -c Release -m:3
& "$lab/Run.ps1" $out -Stage Check
& "$lab/Validate.ps1" $out -Stages Tests,Regression,Events
& "$lab/Inspect/Run.ps1" $out
& $verify $out -Fallback
& "$lab/Matrix.ps1" $out -Stage Check -Modes native
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 2,4,6,8
& "$lab/Matrix.ps1" $out -Stage Pairs -CPU 8,6,4,2 -Reverse
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 18,22,24
& "$lab/Matrix.ps1" $out -Stage Shift -Framework net11.0 -CPU 24,22,18 -Reverse
& "$lab/Control/Run.ps1" $out
& "$lab/Bench/Run.ps1" $out -Width 2
pwsh -NoProfile -File "$lab/Bench/Confirm.ps1" $out
& "$lab/Resident.ps1" $out -Runs 3 -Width 5
& "$lab/Solo/Run.ps1" $out -Stage Measure -Runs 5
& "$lab/Solo/Run.ps1" $out -Stage Cache -Runs 5 -Width 3
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 5
& "$lab/Solo/Run.ps1" $out -Stage Count -Width 2 -Resume
& "$lab/Solo/WalkAllocation.ps1" $out
& "$lab/Solo/Report.ps1" $out
& "$lab/Repeat.ps1" $out
dotnet "$lab/Analysis/bin/Release/net11.0/Analysis.dll" $out
& "$lab/Pack.ps1" $out
```

Keep the image copies in place through cache replay. Repeat incomplete debugger captures with `-Resume`. The report checks image bases, allocation signatures, source policy names, counts and input coverage. The checked-in Results directory holds this run. Fresh runs write to the chosen output. [Replay.ps1](Replay.ps1) unpacks an archive and compares each regenerated file with the frozen Results snapshots. Use it on the supplied archive or after updating the snapshots for a new run.
