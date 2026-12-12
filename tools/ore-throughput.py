"""Deterministic working-face simulation. Run with Python 3, no dependencies."""
from dataclasses import dataclass
from math import ceil, sqrt


@dataclass(frozen=True)
class Excavator:
    name: str
    bucket: int
    reach: range
    cabin: tuple
    drive: tuple
    steering: tuple
    frames: tuple
    sweep: tuple
    iterations: int


SMALL = Excavator("Small", 6, range(2, 6), (10, 1.5, 2), (.6, .04, .06),
                  (10, 2), (33, 69, 60, 73), (1.5, 1, .5), 3)
STANDARD = Excavator("Standard", 20, range(3, 8), (8, 1, 2), (.4, .025, .05),
                     (8, 1), (30, 70, 57, 73), (2, 1.5, 1, .5), 4)
MEGA = Excavator("Mega", 60, range(4, 10), (6, .8, 1.5), (.25, .015, .03),
                 (4, .4), (30, 85, 50, 120), (2, 2, 1.5, 1, .5), 5)
AMPHIBIOUS = Excavator("Amphibious", 16, range(4, 10), (8, 1, 2), (.3, .02, .05),
                       (8, 1), (35, 58, 17, 63), (2, 1.5, 1, .5), 4)


def transit(distance, speed, acceleration, braking):
    ramp = 1 / acceleration + 1 / braking
    peak = min(speed, sqrt(2 * distance / ramp))
    return distance / peak + peak * ramp / 2


def transfers_per_scoop(bucket, capacities):
    """Capacities of assigned compatible trucks, one entry per truck."""
    ratios = [bucket / capacity for capacity in capacities if capacity > 0]
    if not ratios:
        return None
    return sum(max(.75 * r, ceil(r) - 1) for r in ratios) / len(ratios)


def simulate(machine, density, capacities=(), cycles=12000):
    """Compare discrete movements/unloads against amortised inspector costs."""
    swing = transit(140, *machine.cabin)
    drive = transit(6, *machine.drive) + transit(90, *machine.steering, machine.steering[1])
    volume = 20 * len(machine.reach)
    limit = sum(depth * (1 if radius == 0 else 4 * (radius + 1))
                for radius, depth in enumerate(machine.sweep)) * machine.iterations
    payload = min(.985 * machine.bucket, density * limit)
    transfers = transfers_per_scoop(machine.bucket, capacities)
    elapsed = expected = extra = mined = 0
    for i in range(cycles):
        distance = machine.reach[i % len(machine.reach)]
        frames = machine.frames
        if machine == AMPHIBIOUS and distance >= 7:
            frames = (46, 74, *frames[2:])
        prepare, mine, unload, dump = (ceil(frame / 3) for frame in frames)
        base = max(swing, prepare) + mine + max(swing, unload) + dump + 10
        split_cost = dump if transfers is None else dump + 10
        splits = machine.bucket / 85 if transfers is None else transfers
        expected += base + split_cost * splits + drive * payload / (density * volume)
        extra += splits
        mined += payload / density
        elapsed += base + int(extra) * split_cost + int(mined / volume) * drive
        extra %= 1
        mined %= volume
    assert abs(elapsed - expected) <= drive + split_cost + .001
    return 600 * cycles * payload / elapsed


def validate():
    # 36-month trial, four machines per fleet. The first three rows provide
    # calibration telemetry. No amphibious data enters parameter selection.
    from statistics import median
    observations = [(SMALL, 847, 33049, 35.028, 33.16),
                    (STANDARD, 736, 34716, 100.750, 95.28),
                    (MEGA, 446, 29507, 181.201, 189.57)]
    angles = []
    for model, scoops, turning_ticks, _, _ in observations:
        speed, accel, brake = model.cabin
        angles.append(speed * (turning_ticks / (2 * scoops) - speed * (1/accel + 1/brake) / 2))
    assert round(median(angles) / 5) * 5 == 140
    # Density is the projected product quantity divided by the cut volume.
    # No material in this fixture reaches the depth limit at standard yield.
    density = 368227.27 / 196859.93
    # Original reference with no compatible assignments.
    for model, _, _, measured, historical in observations + [(AMPHIBIOUS, 0, 0, 85.5625, None)]:
        predicted = simulate(model, density)
        normal = simulate(model, 2)
        reduced = simulate(model, 1.5)
        error = predicted / measured - 1
        print(f"{model.name:12} {predicted:6.2f}/min  error {error:+6.1%}   "
              f"75% pure ore yield {reduced/normal:.3f}")
        assert abs(error) <= (.15 if historical is None else .10)
        if historical:
            assert abs(predicted / historical - 1) <= .10
        assert 0 < simulate(model, .2) < reduced < normal < simulate(model, 4)


def validate_fleets():
    density = 368227.27 / 196859.93
    for model, a, b, observed_a, observed_b, observed_mix in (
        (SMALL, 20, 60, 3111, 3344, None),
        (STANDARD, 20, 60, 8139, 9644, 8984),
        (MEGA, 60, 180, 17558, 20236, 19181),
    ):
        low = simulate(model, density, [a] * 16)
        high = simulate(model, density, [b] * 16)
        mixed = simulate(model, density, [a, b] * 8)
        assert low < mixed < high
        # The average is over seconds per unit. Test unequal counts as well.
        for n in (1, 4, 8, 15):
            predicted = simulate(model, density, [a] * n + [b] * (16 - n))
            assert abs(predicted - 16 / (n / low + (16 - n) / high)) < .02
        assert abs(low * 96 / observed_a - 1) < .10
        assert abs(high * 96 / observed_b - 1) < .10
        interpolated = 2 / (96 / observed_a + 96 / observed_b)
        if observed_mix is not None:
            assert abs(interpolated * 96 / observed_mix - 1) < .05
            assert abs(mixed * 96 / observed_mix - 1) < .05
        print(f"{model.name:12} {a}: {low:.2f}  {b}: {high:.2f}  "
              f"mixed model {mixed:.2f}  interpolated from trials {interpolated:.2f}")
    assert abs(simulate(MEGA, density, [60, 180] * 8) * 192 / 39099 - 1) < .05
    assert transfers_per_scoop(20, []) is None
    assert transfers_per_scoop(120, [20]) >= 5


if __name__ == "__main__":
    validate()
    validate_fleets()
