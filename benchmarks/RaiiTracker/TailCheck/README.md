# Batch registration in the shipping tracker

[Production source](../../../src/TedToolkit.Raii/RaiiTracker.cs) · [Regression tests](../../../tests/TedToolkit.Raii.Tests/TrackRangeTests.cs) · [Candidate screen](../TailCost/README.md) · [Replay](../TailCost/README.md#replay) · [Offline report](Results/Report.html)

## Decision

Package had the lowest geometric mean elapsed time across the 171 serial inputs in this [six-way comparison](Results/Ranking.md). We prioritized those inputs and JIT code size. Duo still wins on four writers and the separate BenchmarkDotNet suite. For workloads dominated by contention or fresh registrations, use the results for those cases.

The JIT loop keeps Duo's two local type slots and one replacement per chunk. The next miss transfers the current guard to the suffix before the collectibility check. The suffix validates that guard and the rest in one loop, before checking owner state. It reads each next element only after processing the previous one. Native AOT retains generic validation. Both runtimes now inline a bounds check and reuse an allocated weak handle. The cold path handles compaction, growth, overflow and allocation. It checks the slot again after compaction or borrowing the existing thread-local array.

X3 and X8 came from the screen. Y1 keeps validation in the prefix and gates inline reuse on dynamic code support. The [earlier gated package](Gated/README.md) lost time on Native AOT. The final code shares one append implementation across runtimes.

## Results on Windows x64 with .NET 11.0.1

[Direct comparisons](Results/Direct.csv) use each reference separately. Negative values mean lower elapsed time. The first seven rows combine Workstation and Server GC with JIT PGO off, JIT PGO on and Native AOT. BenchmarkDotNet covers the four JIT configurations.

| Workload | vs Duo (7b42dc2) | vs B32 |
|---|---:|---:|
| Serial, 171 shapes | −1.64% | −18.47% |
| 4, 8, 16 or 32 types | −0.97% | +1.75% |
| Plain Defer | −2.00% | −28.89% |
| Deep inheritance | −1.52% | −28.67% |
| Periodic | −2.25% | −25.98% |
| ABThenPair | −1.52% | −25.57% |
| Four writers | +4.56% | −2.21% |
| BenchmarkDotNet | +3.55% | −1.00% |
| BenchmarkDotNet, wide | +7.98% | +3.09% |

Duo's wide cost relative to B32 was +2.95% in this run. The package's wide change against Duo was −2.15% with PGO off, +0.75% with PGO on and −1.49% under Native AOT. The [paired sweep](Results/Depth.csv) recycles the owner more often than the [BenchmarkDotNet iterations](Results/Bdn.csv). Keep those measurements separate. Some runs overlapped builds on separate CPU masks. Small differences can move with load and JIT layout. See [Workstation](Results/Trials.csv) and [Server](Results/ServerTrials.csv) PGO-on repeats and [training mismatches](Results/Api.csv).

## Code, memory and behavior

* [Latest tracker code](Results/Code.csv) with PGO off fell from 4,860 to 4,366 bytes. With PGO on across both training profiles the range fell from 6,304–7,019 to 5,206–5,942 bytes. [Recognized exact type comparisons](Results/Instructions.csv) in those traces fell from 2,776 to 2,762, with five repeated comparisons for Duo and zero for Package. These counts cover the observed batches only.
* Native tracker methods grew from 3,487 to 3,573 bytes. The executable code section grew by 96 bytes. Image size was unchanged on Workstation and grew by 512 bytes on Server.
* [Checks](Results/Checks.csv) report unchanged 40-byte tracker and 32-byte entries layouts on x64 JIT. There are no added fields or retained arrays. [Steady allocation medians](Results/Memory.csv) were zero. The idle working-set median varied by −1,036,288 to +1,884,160 bytes relative to Duo. Native idle managed medians differed by +128 KiB on Workstation and −128 KiB on Server. [36 independent native traces](Results/CacheTrials.csv) all reached 4,096 cache entries. These measurements do not establish a fixed process memory ceiling.
* Tests cover the handoff at chunk boundaries, changes to later elements during a getter, partial progress and disposal. [Loader checks](Results/Loader.csv) exercise collectible types. Public signatures and the cache lifetime are unchanged from Duo.
