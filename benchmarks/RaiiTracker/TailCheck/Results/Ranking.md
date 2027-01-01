# Batch registration results

Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Package | -28.89% | -28.67% | -1.63% | -25.57% | -25.98% | -14.96% | -18.47% | -9.29% | -2.21% | -1.00% |
| X3 | -27.32% | -27.75% | -1.79% | -24.58% | -24.94% | -14.47% | -17.83% | -9.44% | -3.02% | +3.94% |
| Duo | -27.39% | -27.85% | -0.53% | -24.16% | -24.24% | -14.04% | -17.09% | -10.88% | -6.36% | -4.39% |
| X8 | -26.81% | -26.39% | -1.36% | -24.16% | -23.74% | -13.48% | -16.71% | -11.49% | -5.41% | -1.96% |
| Y1 | -25.02% | -26.94% | +2.49% | -24.09% | -22.84% | -12.54% | -15.32% | -9.93% | -2.93% | -1.67% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| X8 | -17.98% | -17.92% | -17.78% | -0.88% | -13.93% | 96 | 0 | 3553 | 5778 |
| Package | -17.79% | -17.96% | -17.64% | -0.61% | -13.80% | 96 | 0 | 3573 | 5798 |
| Y1 | -17.96% | -17.87% | -17.12% | -0.90% | -13.75% | 98 | 0 | 3513 | 5738 |
| X3 | -17.99% | -17.88% | -17.36% | -0.50% | -13.73% | 96 | 0 | 3573 | 5798 |
| Duo | -17.21% | -17.92% | -17.25% | -1.13% | -13.65% | 98 | 0 | 3487 | 5712 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 32 | 0 | 3487 | 5730 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| Package | -20.75% | -32.90% | -23.61% | -26.09% | -13.52% | 6 | 87 | server on Cross3 | +38.93% |
| X3 | -19.60% | -31.86% | -22.99% | -24.77% | -13.27% | 6 | 96 | server on Cross3 | +41.38% |
| Duo | -19.35% | -31.28% | -22.14% | -23.63% | -12.87% | 6 | 92 | workstation on Cross4 | +40.89% |
| X8 | -17.76% | -30.71% | -20.93% | -24.92% | -11.88% | 6 | 69 | server on Cross3 | +40.18% |
| Y1 | -16.78% | -32.12% | -20.24% | -21.34% | -9.79% | 4 | 12 | workstation native Mix8 | +42.93% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 1976 | 0 | 0 | 1165 | 969 | 5568 | 7169 |
| Duo | 2776 | 5 | 5 | 70 | 757 | 6304 | 7019 |
| Package | 2762 | 0 | 0 | 68 | 695 | 5206 | 5942 |
| X3 | 2762 | 0 | 0 | 68 | 812 | 5413 | 6119 |
| X8 | 2762 | 10 | 10 | 68 | 702 | 5415 | 6169 |
| Y1 | 2781 | 5 | 5 | 69 | 702 | 5455 | 6372 |
