# Ore throughput benchmark

## 0.8.9 calibration

The December 24 rerun used build 640, the same save hash, tower 35 and start tick 183411 as the original trials below. Each observation is the sum of positive changes in bucket contents across four excavators over 24 months, divided by 96. This counts mined units, including cargo still in the bucket. Mixed fleets had eight trucks of each size. The amphibious fleet had 12 trucks and the other fleets had 16. The incompatible Standard / haul control delivered zero and is excluded from fitting and error calculations.

| Excavator | Truck capacity | Mined | Measured/min | Model/min | Error |
| --- | --- | ---: | ---: | ---: | ---: |
| Small | 20 | 3183 | 33.16 | 33.22 | +0.20% |
| Small | 60 | 3486 | 36.31 | 36.68 | +1.00% |
| Standard | 20 | 10620 | 110.63 | 109.59 | −0.93% |
| Standard | 60 | 10500 | 109.38 | 109.59 | +0.20% |
| Mega | 60 | 22962 | 239.19 | 235.40 | −1.59% |
| Mega | 180 | 22501 | 234.39 | 235.40 | +0.43% |
| Amphibious | 80 | 8656 | 90.17 | 90.52 | +0.39% |
| Standard | 20 + 60 | 10680 | 111.25 | 109.59 | −1.49% |
| Mega | 60 + 180 | 22337 | 232.68 | 235.40 | +1.17% |

Run `python tools/ore-throughput.py` to reproduce the offline predictions. Mean absolute percentage error is 0.82% with equal weight per row. The two mixed rows were excluded from parameter selection. All four 36-month controls and the 48-month mixed Mega run fall within 4%. These windows overlap the 24-month trials. All measurements come from one face. Actual inspector values can differ slightly because the offline fixture uses aggregate density and rounded motion parameters.

The model samples both dig and dump animations across level reach. It retains a 140-degree swing and allows nine transition ticks per cycle and 22 cubic tiles per reachable distance before repositioning. Assume a full bucket up to the material sweep limit. For bucket B and effective truck capacity C, charge zero extra dumps when C is divisible by B, B/C when C is larger with a remainder, and ceil(B/C) − 1 when B exceeds C. Average by compatible assigned truck count. With no compatible trucks, use zero extra dumps for planning. Only one uneven combination was measured. Oversized buckets and uneven fleet weights have offline checks only.

### Live inspector check on build 640

At tick 183411 a temporary probe called the inspector's `ExcavationRate.For` and `FormatTotalRate` on the full landslide forecast for tower 35. The scan covered 196,859.93 cubic tiles and 368,227.30 units. The table shows raw rates per excavator and formatted totals for four machines. Each mixed fleet had eight trucks of each listed capacity.

| Excavator | Fleet capacities tested | Offline | Live | Tower display |
| --- | --- | ---: | ---: | ---: |
| Small | 20 | 33.223 | 33.223 | 132.9/min |
| Small | 60 | 36.675 | 36.675 | 146.7/min |
| Standard | 20, 60, mixed | 109.593 | 109.604 | 438.4/min |
| Mega | 60, 180, mixed | 235.395 | 235.336 | 941.3/min |
| Amphibious | 80 | 90.517 | 90.506 | 362/min |

All four individual rates agreed in each trial. Tower totals matched their sum before rounding. Switching Small from 60 to 20 and back restored its initial rate on the same scan. Standard with only 180-unit trucks had zero compatible trucks and retained the 109.604 planning estimate. The check covered the calculation and formatting paths only. Panel rendering was not inspected.

## Historical benchmark before 0.8.9

The sections below preserve the original measurements and superseded model for comparison.

### Method

The December 12, 2026 test used the cleared level approach at mine tower 35 in ATD test 2, starting each run at simulation tick 183411. The original save and its separate backup have SHA-256 `04512A5CBCA3A5775D1FAB0432640B2B37A013E66DC70011400312FFDCE42E07`. No test progress was saved over the baseline.

Each run used four excavators of one model. Conventional fleets used 16 standard trucks. The amphibious fleet used 12 amphibious trucks. The sorter fed loose sinks. Temporary Debug instrumentation sampled each excavator every simulation tick. The benchmark counted positive changes in bucket contents, including partial loads, and sampled the material breakdown in a second 18-month pass. One month is 600 ticks. Rates below are units per excavator per game minute. Averages include initial travel.

| Model | 12 months | 24 months | 36 months | Adjusted 36 months | Mean bucket fill | Reference forecast |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Small | 34.46 | 34.83 | 35.03 | 35.88 | 99.3% | 35.10 |
| Standard | 99.31 | 100.46 | 100.75 | 103.15 | 98.6% | 101.24 |
| Mega | 188.56 | 182.90 | 181.20 | 185.00 | 97.5% | 193.17 |
| Amphibious | 84.94 | 84.94 | 85.56 | 87.73 | 98.3% | 87.60 |

Cumulative monthly rates at 24 and 36 months differed by less than 1% for each model. Adjusted rates exclude ticks spent waiting with the shovel and cabin already positioned or with a fuel or speed penalty. These counters approximate unconstrained throughput. Turning, shovel activity and motion can overlap and should never be summed as exclusive states. The game logged dump-target distance assertions during the initial run. Results describe this setup only.

### Paired truck comparison

The additional trials changed the 16 assigned trucks in memory, using the original truck positions for the replacement fleet. Each trial ran 24 months. The repeat controls used the original standard trucks. A partial unload is a decrease in bucket quantity with some material left in the bucket. An excavator may perform several per scoop.

| Excavator | Truck capacity | Units/min | Partial unloads per 100 scoops | Dump ticks per scoop | Waiting |
| --- | ---: | ---: | ---: | ---: | ---: |
| Small | 20 | 32.41 | 22.7 | 29.3 | 2.3% |
| Small | 60 | 34.83 | 4.8 | 25.1 | 2.5% |
| Mega | 60 | 182.90 | 76.2 | 68.3 | 2.1% |
| Mega | 180 | 210.79 | 27.4 | 49.4 | 2.0% |

These results support a truck-size effect even with sufficient hauling capacity. Fleet changes also change movement, access and the sequence of mined tiles. This comparison cannot isolate every cause. The reference forecast above predates truck weighting. It still applies when no compatible truck is assigned.

### Assigned truck model and mixed-fleet validation

Each comparison ran for 24 months from the same paused save. Four unpaused excavators worked with 16 trucks. In the mixed trials every other truck was replaced in memory to keep the starting positions comparable. The forecast uses the game's `ExcavatorProto.IsTruckSupported` check per excavator type and reads each compatible truck's effective capacity. A paused truck still counts as assigned. Live cargo, temporary delays, route length and available sorting capacity do not enter the calculation.

For a truck with capacity C and a bucket of size B, the estimated extra transfers per scoop are the larger of `0.75 × B / C` and `ceil(B / C) − 1`. The latter accounts for buckets larger than an empty truck. The first coefficient approximates the observed frequency of partial transfers. A fit through the origin across the five compatible single-type cases with partial transfer counts gives 0.734. Each extra transfer costs a dump animation and ten transition ticks. The result is averaged by truck count, then the forecast converts total cycle time to units per minute. A missing compatible fleet uses the previous reference allowance for planning.

| Excavator | Assigned trucks | Mined units per minute | Inspector estimate |
| --- | --- | ---: | ---: |
| Small | 16 pickups | 32.41 | 33.10 |
| Small | 16 standard | 34.83 | 34.80 |
| Standard | 16 pickups | 84.78 | 86.20 |
| Standard | 16 standard | 100.46 | 98.81 |
| Mega | 16 standard | 182.90 | 183.89 |
| Mega | 16 haul | 210.79 | 211.28 |

The Standard fleet with pickups made 291 partial transfers across 417 scoops. With 16 haul trucks, the game's compatibility check returned false. Each excavator mined one 20-unit bucket and then waited. No material reached the trucks. This incompatible control is excluded from calibration.

For an even split of two compatible truck types, the interpolation from measured single-type rates A and B is the harmonic mean `2 / (1/A + 1/B)`. This tests the weighting rule independently of the mechanical model. Both mixed runs were held out. Rates are per excavator per minute.

| Excavator | Trucks | Interpolated | Inspector estimate | Measured | Model error |
| --- | --- | ---: | ---: | ---: | ---: |
| Standard | 8 pickups, 8 standard | 91.96 | 92.08 | 93.58 | −1.6% |
| Mega | 8 standard, 8 haul | 195.86 | 196.64 | 199.80 | −1.6% |

The extended Mega trial reproduced the first 24 months exactly. Its second half averaged 207.48 units/min and the full 48 months averaged 203.64. The cumulative average at 36 months was 202.86. The 48-month result puts the mechanical prediction 3.4% low. The table retains equal 24-month windows for comparison.

The table uses the offline model for consistency. The running game reported 92.09 for a Standard Excavator and 368.34 for the four-machine tower. With the same cached terrain scan, removing pickups raised the individual estimate to 98.82, using only pickups lowered it to 86.21, and removing all trucks returned the reference 101.25. Restoring the mix restored 92.09.

Truck counts approximate how often each truck type participates. Queues and trip times can change that distribution. Only the two even splits were measured in-game. The offline checks exercise uneven weights as well.

### Forecast

The baseline contained approximately 320,862 product units within designated cuts and 368,227 units including projected landslides. The projected cut volume was 196,860 cubic tiles. Direct and projected volumes come from one scan with the same per-tile target heights. The forecast reuses the material-aware world hazard projection with a tower-specific layout. The lowest cut ceiling per tile supplies the stable envelope. Each column contributes only once per mode. The predictor estimates the final shape, so the extra volume is an approximation. The benchmark excavated only part of the site and did not verify the entire landslide quantity.

The earlier C# model amortized the same travel and transfer cycles. Cabin preparation overlaps turning. The level face uses a six-tile drive, 90-degree steering change, a five-tile dump distance, 20 cubic tiles per reachable distance and ten transition ticks. The shared fill fraction is 98.5%. The fallback allowance of one extra dump per 85 units approximates observed dumping time under standard hauling. No vanilla model ID enters the runtime calculation.

An initial 125-degree swing predicted 90.74/min for the held-out Amphibious Excavator before its result was reviewed. The final 140-degree swing comes from the median inferred angle for Small, Standard and Mega rounded to five degrees. Their approximate angles were 137, 141 and 164 degrees. The Amphibious measurement was excluded from calibration. The reference prediction is within 2.4% of its measured rate. No custom excavator was available for independent testing.

The runtime adds digging and travel times separately for each material. World yield is already part of the material's mined quantity per cubic tile. Applying another difficulty multiplier would double-count it. At 75% yield on pure ore the simulated relative rates range from 0.970 to 0.996. These are milder losses than the historical 0.92 observation of unknown origin. No reduced-yield world was benchmarked, so difficulty scaling remains unverified.
