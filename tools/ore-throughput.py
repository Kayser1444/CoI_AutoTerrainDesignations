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
    far_mine: tuple = ()
    far_dump: tuple = ()


SMALL = Excavator("Small", 6, range(2, 6), (10, 1.5, 2), (.6, .04, .06),
                  (10, 2), (33, 69, 60, 73), (1.5, 1, .5), 3)
STANDARD = Excavator("Standard", 20, range(3, 8), (8, 1, 2), (.4, .025, .05),
                     (8, 1), (30, 70, 57, 73), (2, 1.5, 1, .5), 4)
MEGA = Excavator("Mega", 60, range(4, 10), (6, .8, 1.5), (.25, .015, .03),
                 (4, .4), (30, 85, 50, 120), (2, 2, 1.5, 1, .5), 5)
AMPHIBIOUS = Excavator("Amphibious", 16, range(4, 10), (8, 1, 2), (.3, .02, .05),
                       (8, 1), (35, 58, 17, 63), (2, 1.5, 1, .5), 4,
                       (7, 46, 74), (6, 52, 78))


def transit(distance, speed, acceleration, braking):
    ramp = 1 / acceleration + 1 / braking
    peak = min(speed, sqrt(2 * distance / ramp))
    return distance / peak + peak * ramp / 2


def transfers_per_scoop(bucket, capacities):
    costs = []
    for capacity in capacities:
        if capacity <= 0:
            continue
        if bucket > capacity:
            costs.append(ceil(bucket / capacity) - 1)
        else:
            costs.append(bucket / capacity if capacity % bucket else 0)
    return sum(costs) / len(costs) if costs else 0


def simulate(machine, density, capacities=(), cycles=12000):
    """Compare discrete cycles with the inspector's amortized timing."""
    swing = transit(140, *machine.cabin)
    drive = transit(6, *machine.drive) + transit(90, *machine.steering, machine.steering[1])
    volume = 22 * len(machine.reach)
    limit = sum(depth * (1 if radius == 0 else 4 * (radius + 1))
                for radius, depth in enumerate(machine.sweep)) * machine.iterations
    payload = min(machine.bucket, density * limit)
    splits = transfers_per_scoop(machine.bucket, capacities)
    timings = []
    for distance in machine.reach:
        frames = machine.frames
        if machine.far_mine and distance >= machine.far_mine[0]:
            frames = (*machine.far_mine[1:], *frames[2:])
        if machine.far_dump and distance >= machine.far_dump[0]:
            frames = (*frames[:2], *machine.far_dump[1:])
        prepare, mine, unload, dump = (ceil(frame / 3) for frame in frames)
        timings.append((max(swing, prepare) + mine + max(swing, unload) + dump + 9, dump + 9))
    base, handoff = (sum(values) / len(timings) for values in zip(*timings))
    expected = base + handoff * splits + drive * payload / (density * volume)
    elapsed = extra = mined = 0
    for i in range(cycles):
        extra += splits
        mined += payload / density
        elapsed += timings[i % len(timings)][0] + int(extra) * handoff + int(mined / volume) * drive
        extra %= 1
        mined %= volume
    assert abs(elapsed - cycles * expected) <= drive + handoff + .001
    return 600 * payload / expected


def validate():
    density = 368227.27 / 196859.93
    # Build 640, tower 35. Four machines per trial. Mixed fleets held out.
    trials = (
        (SMALL, (20,), 3183), (SMALL, (60,), 3486),
        (STANDARD, (20,), 10620), (STANDARD, (60,), 10500),
        (MEGA, (60,), 22962), (MEGA, (180,), 22501),
        (AMPHIBIOUS, (80,), 8656),
        (STANDARD, (20, 60), 10680), (MEGA, (60, 180), 22337),
    )
    errors = []
    for machine, fleet, total in trials:
        predicted = simulate(machine, density, fleet)
        measured = total / 96
        error = predicted / measured - 1
        errors.append(abs(error))
        print(f"{machine.name:12} {str(fleet):12} {measured:7.2f} {predicted:7.2f} {error:+6.2%}")
        assert abs(error) < .02
    print(f"Mean absolute percentage error {sum(errors)/len(errors):.2%}")
    for machine, fleet, total, months in (
        (SMALL, (60,), 5213, 36), (STANDARD, (60,), 16060, 36),
        (MEGA, (60,), 35160, 36), (AMPHIBIOUS, (80,), 13152, 36),
        (MEGA, (60, 180), 46038, 48),
    ):
        assert abs(simulate(machine, density, fleet) * months * 4 / total - 1) < .04
        assert 0 < simulate(machine, .2) < simulate(machine, 1.5) < simulate(machine, 2) < simulate(machine, 4)
    assert transfers_per_scoop(20, []) == transfers_per_scoop(20, [20, 60]) == 0
    assert transfers_per_scoop(120, [20]) == 5
    assert transfers_per_scoop(25, [20]) == 1
    for n in (1, 4, 8, 15):
        assert abs(transfers_per_scoop(6, [20] * n + [60] * (16 - n)) - .3 * n / 16) < 1e-12


if __name__ == "__main__":
    validate()
