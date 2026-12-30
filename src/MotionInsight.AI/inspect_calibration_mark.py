"""Replay one acquired synthetic camera mark from the calibration benchmark."""
import argparse
import json
import cv2
import numpy as np
from calibration_benchmark import HALF_MM, GRID_SIZE, NOISE_UM, SCENARIOS, SEEDS, distortion
from visual_calibration import render_mark, measure_mark, CENTER, OUT


def inspect(scenario, seed, x_mm, y_mm):
    axis = np.linspace(-1, 1, GRID_SIZE)
    xx, yy = np.meshgrid(axis, axis)
    grid = np.column_stack((xx.ravel(), yy.ravel()))
    position = np.array([x_mm, y_mm])
    i = int(np.argmin(np.linalg.norm(grid * HALF_MM - position, axis=1)))
    if not np.allclose(grid[i] * HALF_MM, position, atol=1e-7, rtol=0):
        raise ValueError('Requested position is not on the calibration grid')
    truth = distortion(grid, scenario, seed)
    jitter = np.random.default_rng(seed + 1000).normal(0, NOISE_UM, truth.shape)
    image = render_mark(truth[i] + jitter[i], np.random.default_rng(seed * 10000 + i))
    offset, mask, center = measure_mark(image)
    overlay = cv2.cvtColor(image, cv2.COLOR_GRAY2BGR)
    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    cv2.drawContours(overlay, contours, -1, (0, 210, 0), 1)
    cv2.drawMarker(overlay, (round(CENTER), round(CENTER)), (255, 100, 0), cv2.MARKER_CROSS, 13, 1)
    cv2.drawMarker(overlay, tuple(np.rint(center).astype(int)), (0, 0, 255), cv2.MARKER_CROSS, 10, 1)
    folder = OUT / 'inspection'
    folder.mkdir(parents=True, exist_ok=True)
    for name, data in [('camera.png', image), ('mask.png', mask), ('overlay.png', overlay)]:
        if not cv2.imwrite(str(folder / name), cv2.resize(data, (512, 512), interpolation=cv2.INTER_NEAREST)):
            raise OSError(f'Could not save {name}')
    return {'offset_um': offset.tolist(), 'grid_index': i}


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('scenario', choices=SCENARIOS)
    parser.add_argument('seed', type=int, choices=SEEDS)
    parser.add_argument('x_mm', type=float)
    parser.add_argument('y_mm', type=float)
    args = parser.parse_args()
    print(json.dumps(inspect(args.scenario, args.seed, args.x_mm, args.y_mm), allow_nan=False))
