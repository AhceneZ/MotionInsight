import json
import sys

import numpy as np
from sklearn.ensemble import IsolationForest


WINDOW_SIZE = 10
CALIBRATION_QUANTILE = 0.995
EPSILON = 1e-9


def extract_features(rows):
    """Extract instantaneous and temporal motion features."""

    signals = np.asarray(rows, dtype=float)

    if (
        signals.ndim != 2
        or signals.shape[1] != 4
        or len(signals) < WINDOW_SIZE
    ):
        raise ValueError(
            "Expected at least 10 samples "
            "with 4 signals per sample."
        )

    if not np.isfinite(signals).all():
        raise ValueError(
            "Telemetry must contain finite values."
        )

    # Pad the beginning of the sequence.
    padded = np.pad(
        signals,
        ((WINDOW_SIZE - 1, 0), (0, 0)),
        mode="edge"
    )

    # Build causal sliding windows.
    windows = np.lib.stride_tricks.sliding_window_view(
        padded,
        WINDOW_SIZE,
        axis=0
    )

    # Compute temporal statistics.
    rms = np.sqrt(
        np.mean(windows ** 2, axis=-1)
    )

    std = np.std(windows, axis=-1)

    return np.column_stack(
        (signals, rms, std)
    )


def fit_statistical_envelope(features):
    """Estimate robust normal operating boundaries."""

    lower, upper = np.quantile(
        features,
        [0.005, 0.995],
        axis=0
    )

    scale = np.maximum(
        upper - lower,
        EPSILON
    )

    return lower, upper, scale


def envelope_scores(features, lower, upper, scale):
    """Measure deviations outside normal feature ranges."""

    lower_deviation = lower - features
    upper_deviation = features - upper

    deviations = np.maximum(
        np.maximum(
            lower_deviation,
            upper_deviation
        ),
        0.0
    )

    normalized_deviations = deviations / scale

    return np.max(
        normalized_deviations,
        axis=1
    )


def analyze(request):
    """Train, calibrate and apply a hybrid anomaly detector."""

    # Extract features independently for each run.
    training_features = np.vstack([
        extract_features(run)
        for run in request["trainingRuns"]
    ])

    calibration_features = np.vstack([
        extract_features(run)
        for run in request["calibrationRuns"]
    ])

    target_features = extract_features(
        request["samples"]
    )

    # -----------------------------------------
    # Detector 1: Isolation Forest
    # -----------------------------------------

    model = IsolationForest(
        n_estimators=150,
        random_state=42,
        n_jobs=1
    )

    model.fit(training_features)

    calibration_if = -model.score_samples(
        calibration_features
    )

    target_if = -model.score_samples(
        target_features
    )

    # -----------------------------------------
    # Detector 2: Statistical envelope
    # -----------------------------------------

    lower, upper, scale = fit_statistical_envelope(
        training_features
    )

    calibration_envelope = envelope_scores(
        calibration_features,
        lower,
        upper,
        scale
    )

    target_envelope = envelope_scores(
        target_features,
        lower,
        upper,
        scale
    )

    # -----------------------------------------
    # Normalize detector scores
    # -----------------------------------------

    if_scale = max(
        float(np.quantile(
            calibration_if,
            CALIBRATION_QUANTILE
        )),
        EPSILON
    )

    envelope_scale = max(
        float(np.quantile(
            calibration_envelope,
            CALIBRATION_QUANTILE
        )),
        0.01
    )

    # -----------------------------------------
    # Hybrid score fusion
    # -----------------------------------------

    calibration_scores = np.maximum(
        calibration_if / if_scale,
        calibration_envelope / envelope_scale
    )

    scores = np.maximum(
        target_if / if_scale,
        target_envelope / envelope_scale
    )

    # Calibrate the final hybrid threshold.
    threshold = float(
        np.quantile(
            calibration_scores,
            CALIBRATION_QUANTILE
        )
    )

    # -----------------------------------------
    # Generate predictions
    # -----------------------------------------

    predictions = []

    for index, score in enumerate(scores):

        predictions.append({
            "index": index,
            "score": float(score),
            "isAnomaly": bool(score > threshold)
        })

    return {
        "threshold": threshold,
        "predictions": predictions
    }


def main():
    """Receive telemetry as JSON and return predictions."""

    request = json.load(sys.stdin)

    result = analyze(request)

    print(json.dumps(result, allow_nan=False))


if __name__ == "__main__":
    main()