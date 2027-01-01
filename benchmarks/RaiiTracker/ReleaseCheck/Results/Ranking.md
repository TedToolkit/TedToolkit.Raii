# Batch registration results

Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Duo | -24.28% | -16.12% | +2.72% | -15.08% | -14.36% | -5.53% | -8.62% | -5.59% | -3.62% | -12.64% |
| EarlyInline | -23.24% | -15.31% | +1.56% | -13.52% | -13.93% | -3.47% | -8.14% | -9.47% | -4.23% | -7.74% |
| Package | -22.54% | -14.76% | +3.36% | -11.49% | -13.91% | -4.47% | -8.00% | -8.30% | -4.21% | -16.43% |
| Exit2Split | -21.51% | -16.70% | +3.01% | -16.52% | -7.93% | +0.04% | -3.94% | -7.08% | -0.90% | -6.80% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| EarlyInline | -17.40% | -17.18% | -16.91% | -1.50% | -13.50% | 96 | 0 | 3472 | 5697 |
| Duo | -17.49% | -16.88% | -16.68% | -1.27% | -13.33% | 96 | 0 | 3472 | 5697 |
| Package | -16.39% | -16.33% | -16.41% | -1.27% | -12.83% | 96 | 0 | 3487 | 5712 |
| Exit2Split | -8.37% | -7.80% | -8.36% | -0.68% | -6.36% | 69 | 0 | 3472 | 5697 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 64 | 0 | 3487 | 5730 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| Duo | -4.26% | -24.63% | -10.21% | -16.96% | -3.43% | 4 | 152 | server on Cross3 | +46.89% |
| EarlyInline | -5.39% | -22.91% | -9.97% | -16.42% | -4.85% | 5 | 142 | server on Cross2 | +49.53% |
| Package | -6.87% | -21.45% | -11.36% | -15.29% | -3.14% | 5 | 163 | server on Cross3 | +48.56% |
| Exit2Split | +0.90% | -1.55% | -13.75% | -16.14% | -0.87% | 5 | 171 | server on Recover6 | +52.17% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 2232 | 440 | 348 | 993 | 797 | 6710 | 7570 |
| Duo | 2790 | 38 | 38 | 56 | 468 | 5954 | 6657 |
| EarlyInline | 2776 | 19 | 19 | 62 | 640 | 7009 | 7756 |
| Exit2Split | 2372 | 10 | 10 | 546 | 438 | 7157 | 8305 |
| Package | 2776 | 19 | 19 | 62 | 640 | 6315 | 7066 |
