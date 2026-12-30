import numpy as np

from anomaly_detection import analyze


rng = np.random.default_rng(42)

time = np.arange(1000) / 100.0


def generate_normal_run():
    """Generate independent synthetic normal signals."""

    phase = rng.uniform(0, 2 * np.pi, 4)

    signals = np.column_stack([
        3.0 * np.sin(7 * time + phase[0]),
        2.0 * np.cos(5 * time + phase[1]),
        1.0 * np.sin(3 * time + phase[2]),
        0.02 * np.sin(9 * time + phase[3])
    ])

    noise = rng.normal(
        0,
        [0.04, 0.04, 0.04, 0.001],
        signals.shape
    )

    return signals + noise


# Independent training and calibration sequences.
training_runs = [
    generate_normal_run()
    for _ in range(12)
]

calibration_runs = [
    generate_normal_run()
    for _ in range(4)
]

# Independent test sequence.
test_run = generate_normal_run()

# Inject an abnormal position error.
test_run[300:500, 0] += 50.0

request = {
    "trainingRuns": training_runs,
    "calibrationRuns": calibration_runs,
    "samples": test_run
}

result = analyze(request)

flags = np.array([
    item["isAnomaly"]
    for item in result["predictions"]
])

scores = np.array([
    item["score"]
    for item in result["predictions"]
])

normal_mask = np.ones(1000, dtype=bool)

# Exclude the fault and its temporal window tail.
normal_mask[300:510] = False

fault_detection_rate = flags[300:500].mean()

false_alarm_rate = flags[normal_mask].mean()

print("MotionInsight AI Engine")
print("-----------------------")
print(f"Samples: {len(flags)}")
print(f"Threshold: {result['threshold']:.4f}")
print(f"Detected samples: {flags.sum()}")
print(f"Fault detection rate: {fault_detection_rate:.2%}")
print(f"Normal flag rate: {false_alarm_rate:.2%}")

assert len(flags) == 1000
assert np.isfinite(scores).all()
assert fault_detection_rate > false_alarm_rate

print("Smoke test passed.")