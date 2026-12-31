# Batch registration results

Times are relative to the original B32. Negative values mean less time. Columns through All 171 summarize six runtime configurations. Four deep and Four all use the four-writer suite. BDN covers four JIT environments.

| ID | Plain | Deep | Poly | ABThenPair | Periodic | Changes | All 171 | Four deep | Four all | BDN |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| EarlyInline | -25.10% | -31.46% | -2.28% | -27.10% | -25.82% | -14.64% | -18.39% | -7.68% | -4.91% | -25.64% |
| KeysFirst | -16.10% | -31.93% | -1.39% | -27.69% | -24.66% | -15.95% | -17.90% | -8.20% | -4.94% | -22.43% |
| Duo | -22.40% | -29.58% | -1.45% | -26.77% | -24.83% | -15.26% | -17.81% | -7.18% | -3.73% | -16.30% |
| EarlyGate | -23.68% | -29.54% | -1.08% | -24.21% | -24.56% | -13.25% | -17.08% | -5.02% | -3.38% | -15.87% |
| Early | -24.65% | -28.89% | -1.20% | -25.95% | -24.07% | -13.42% | -16.88% | -8.15% | -4.07% | -16.08% |
| Two | -26.43% | -28.94% | -1.47% | +7.32% | -23.49% | -4.31% | -14.57% | -9.08% | -2.19% | -7.79% |
| Exit2Split | -21.28% | -30.54% | +2.18% | -26.38% | -15.01% | -4.57% | -9.36% | -8.77% | -0.57% | -7.45% |
| Outline | -22.50% | -30.23% | +2.52% | -25.74% | -14.80% | -4.18% | -9.09% | -9.64% | -0.12% | -5.37% |
| Slim | -22.67% | -27.90% | +1.71% | -24.90% | -13.77% | -3.81% | -8.60% | -7.69% | -0.31% | -2.09% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |

## PGO-on training mismatch and code costs

The four API columns use all sixteen actual inputs across both GC modes, excluding mixed and identical training. Exact and repeated comparisons are observed counts of recognized constant type tests for TrackRange on Period3 in the independent Workstation PGO-on diagnostic. Native bytes include all tracker methods, then tracker plus the measurement caller. See [measurement details](../README.md) for scope.

| ID | Track | Discard | Count | Partial | Four APIs | Exact | Repeats | AOT tracker B | AOT with caller B |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| KeysFirst | -17.45% | -16.74% | -17.06% | -0.95% | -13.32% | 34 | 0 | 3472 | 5697 |
| EarlyInline | -17.66% | -16.78% | -16.48% | -0.98% | -13.24% | 96 | 0 | 3472 | 5697 |
| Early | -16.85% | -16.33% | -16.01% | -0.87% | -12.76% | 96 | 0 | 3472 | 5697 |
| EarlyGate | -16.68% | -15.96% | -16.15% | -0.82% | -12.64% | 96 | 0 | 3472 | 5697 |
| Duo | -16.75% | -15.69% | -15.71% | -1.16% | -12.55% | 96 | 0 | 3472 | 5697 |
| Two | -10.58% | -10.17% | -10.68% | -0.52% | -8.09% | 96 | 0 | 3472 | 5697 |
| Exit2Split | -5.87% | -5.63% | -6.46% | +0.23% | -4.47% | 69 | 27 | 3472 | 5697 |
| Slim | -6.37% | -5.77% | -5.90% | +0.53% | -4.42% | 72 | 27 | 3472 | 5697 |
| Outline | -6.02% | -5.32% | -5.18% | +0.78% | -3.97% | 69 | 27 | 3472 | 5697 |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 64 | 0 | 3487 | 5730 |

## Periodic families and robustness

Each periodic family contains 20 cases per runtime configuration. Wins count configurations with a lower geometric mean across all 171 inputs. Flips count sign changes between the two orders out of 1,026 paired cells. Peak identifies the single slowest relative input across configurations. Small changes near zero can easily reverse sign.

| ID | Sync | Async | Mixed | Defer | Stress | Wins | Flips | Peak | Increase |
|---|---:|---:|---:|---:|---:|---:|---:|---|---:|
| EarlyInline | -21.84% | -32.83% | -25.49% | -22.59% | -13.96% | 6 | 199 | workstation on Cross3 | +37.04% |
| Duo | -20.02% | -32.85% | -23.34% | -22.43% | -13.01% | 6 | 157 | workstation on Cross8 | +50.24% |
| KeysFirst | -20.75% | -34.40% | -24.39% | -18.04% | -13.03% | 5 | 167 | workstation on Cross4 | +37.72% |
| EarlyGate | -21.25% | -30.40% | -23.71% | -22.55% | -13.10% | 5 | 186 | workstation on Cross3 | +42.71% |
| Early | -19.26% | -32.64% | -22.66% | -20.99% | -12.04% | 5 | 191 | workstation on Cross8 | +42.40% |
| Two | -19.29% | -31.07% | -22.21% | -20.82% | -12.50% | 5 | 213 | server on Cross2 | +44.42% |
| Exit2Split | -7.23% | -6.80% | -24.84% | -19.72% | -5.54% | 5 | 219 | workstation on Cross4 | +41.84% |
| Outline | -6.35% | -6.62% | -24.37% | -20.32% | -5.18% | 5 | 215 | workstation on Cross3 | +41.78% |
| Slim | -5.44% | -6.01% | -21.71% | -20.55% | -4.69% | 5 | 248 | workstation on Cross8 | +44.33% |
| B | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0 | 0 | workstation off Plain | 0.00% |

## Observed PGO-on tests and JIT method bytes

Totals over two collectors, two diagnostic training profiles and eight batches of 32 items each. A repeat is an extra recognized comparison against the same target in one item. JIT sizes are the minimum and maximum total latest tracker bytes across those four diagnostic processes.

| ID | Exact | Repeats | Items with repeats | Class calls | Interface calls | Min JIT B | Max JIT B |
|---|---:|---:|---:|---:|---:|---:|---:|
| B | 2324 | 184 | 184 | 1172 | 969 | 6710 | 7519 |
| Duo | 2776 | 19 | 19 | 62 | 523 | 5918 | 6654 |
| Early | 2762 | 0 | 0 | 68 | 812 | 5921 | 6624 |
| EarlyGate | 2776 | 14 | 14 | 62 | 695 | 5924 | 6605 |
| EarlyInline | 2762 | 0 | 0 | 68 | 695 | 6989 | 7744 |
| Exit2Split | 2529 | 295 | 225 | 382 | 346 | 7230 | 8419 |
| KeysFirst | 982 | 0 | 0 | 68 | 695 | 5884 | 6598 |
| Outline | 2442 | 162 | 127 | 459 | 374 | 5873 | 6859 |
| Slim | 2576 | 279 | 209 | 411 | 591 | 6666 | 6849 |
| Two | 2650 | 12 | 12 | 251 | 716 | 5847 | 6539 |
