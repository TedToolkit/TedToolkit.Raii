# Tracker comparisons

Negative percentages indicate lower elapsed time against 3dcff69. [Method and candidate definitions](../README.md).

## Screen across all six configurations

| Candidate | Lifetime 0–32 | Lifetime 64+ | Release 4,096 | Lifetime 4,096 | Cold batch | Sustained | With drain |
|---|---:|---:|---:|---:|---:|---:|---:|
| A1 | +0.03% | -0.48% | -1.22% | -0.44% | -0.16% | -0.17% | -0.15% |
| A2 | +0.05% | +0.37% | -1.38% | -0.14% | -0.15% | +0.44% | -0.43% |
| A3 | +0.27% | +0.15% | -0.51% | -0.48% | -0.62% | -0.50% | -0.93% |
| A4 | +0.03% | -0.26% | -1.88% | -0.61% | -0.28% | +0.92% | +0.85% |
| A5 | +0.42% | +0.02% | -0.88% | -0.61% | -0.25% | -0.28% | -1.03% |
| B1 | +0.21% | -0.97% | -1.57% | -1.91% | +0.24% | -0.53% | -2.64% |
| B2 | -0.74% | -1.51% | -2.02% | -2.15% | +0.03% | -0.78% | -2.40% |
| B3 | +0.11% | -0.55% | -0.51% | +0.05% | +0.07% | +0.05% | -2.00% |
| B4 | +0.29% | -0.35% | -0.38% | -0.22% | +0.27% | -0.31% | -1.37% |
| Before | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% | 0.00% |
| C1 | +0.97% | -0.17% | -1.15% | -1.07% | -4.32% | -0.26% | -1.52% |
| C2 | +0.12% | -0.87% | -1.89% | -1.42% | -4.21% | -0.50% | -0.19% |
| C3 | +0.73% | -0.93% | -1.81% | -1.66% | -0.15% | -0.82% | -1.34% |
| C4 | +0.77% | -0.19% | -1.86% | -0.91% | -3.85% | -1.24% | -1.76% |
| D1 | +0.53% | -0.20% | -1.93% | -1.65% | +3.12% | -0.03% | -1.14% |
| D2 | +0.25% | -0.75% | -1.07% | -1.17% | -0.20% | +0.22% | -1.24% |
| D3 | +0.51% | -0.62% | -0.75% | -0.45% | +0.88% | -0.73% | -1.86% |
| D3N | +0.95% | -0.41% | -2.18% | -1.01% | +3.15% | +0.04% | -1.58% |
| D4 | +0.02% | -0.82% | -2.41% | -2.20% | -0.33% | +0.69% | -0.28% |
| Development | +34.90% | +1.71% | -54.04% | -13.27% | — | +44.53% | +68.55% |
| Drop | +0.38% | -0.27% | +0.15% | +0.28% | -3.92% | +0.13% | +0.66% |
| Mix1 | +0.13% | -0.43% | -1.15% | -0.52% | -4.27% | +0.31% | +0.01% |
| Mix2 | +0.44% | -0.59% | -2.13% | -1.64% | -4.35% | -0.01% | -1.85% |
| Mix3 | +0.05% | -0.05% | -0.49% | +0.03% | -0.86% | +0.97% | +0.45% |
| Mix4 | -0.62% | -0.81% | -1.72% | -1.58% | -5.08% | +0.63% | -0.51% |
| Mix5 | +0.73% | -0.36% | -0.60% | -0.21% | -4.68% | -0.41% | -0.25% |
| Mix6 | +0.21% | -0.31% | -1.35% | -0.50% | -4.68% | -0.17% | -0.72% |
| Mix7 | +0.07% | -0.58% | -1.53% | -1.45% | -4.58% | -0.70% | -2.41% |
| Mix8 | +0.29% | -0.49% | -1.26% | -1.05% | -4.49% | +0.01% | -1.07% |
| Mix9 | -0.54% | -1.30% | -1.37% | -1.15% | -4.38% | -2.20% | -3.18% |
| Package | -0.26% | -0.89% | -0.87% | -0.91% | -4.81% | +0.77% | -0.69% |

## Paired cold registration

The inner clock covers the 128-owner blocks. Partial includes cleanup initiated by a getter. Each row aggregates the same input across four JIT configurations.

| Input | Discard spare array | Trim spare array (Package) | Trim and split synchronous release (Mix9) |
|---|---:|---:|---:|
| all | -0.73% | -6.78% | -7.53% |
| Count_Plain | -7.14% | -5.92% | -5.28% |
| Discard_ABCCCC | -4.52% | -3.71% | -4.38% |
| Discard_P16x32 | -7.47% | -10.19% | -8.61% |
| Discard_Period3 | -3.80% | -3.62% | -4.82% |
| Discard_Plain | -8.21% | -8.52% | -11.01% |
| Partial_P16x4 | +38.18% | -7.02% | -7.40% |
| Track_Plain | -5.07% | -8.28% | -10.97% |

## Fresh processes

Warm and writers use the median across three launches of each 16-shape comparison. Working set and heap differences are differences of seven post-drain medians. The JIT column uses observed bodies and AOT uses the method map. All memory and body sizes are bytes.

| Configuration | Warm | Four writers | Owner + holder | Heap delta | Working set delta | Before bodies | Package bodies |
|---|---:|---:|---:|---:|---:|---:|---:|
| server-native | +1.97% | +0.52% | 72 | 0 | -270336 | 3796 | 4066 |
| server-off | +4.62% | +0.36% | 72 | 8 | 212992 | 4802 | 4962 |
| server-on | +0.85% | +0.57% | 72 | 0 | -499712 | 8060 | 8349 |
| workstation-native | +2.64% | +0.12% | 72 | 8 | -12288 | 3796 | 4066 |
| workstation-off | +3.06% | +1.08% | 72 | 0 | 57344 | 4802 | 4962 |
| workstation-on | +1.81% | -0.91% | 72 | 8 | 32768 | 8060 | 8349 |
