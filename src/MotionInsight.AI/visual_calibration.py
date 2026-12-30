"""Virtual camera calibration benchmark. Requires calibration_benchmark.py.
Synthetic, aligned local camera; no external motion hardware or proprietary SDK required.
"""
from calibration_benchmark import (HALF_MM, GRID_SIZE, NOISE_UM, BUDGETS,
    METHODS, SCENARIOS, SEEDS, uniform_indices, distortion, fit_gp,
    choose_batch, evaluate)
import json
from pathlib import Path
import cv2
import numpy as np
from scipy.interpolate import LinearNDInterpolator, RBFInterpolator

SIZE = 128
UM_PER_PIXEL = 2.0
CENTER = (SIZE - 1) / 2
OUT = Path(__file__).with_name('visual_calibration_output')


def render_mark(offset_um, rng):
    """Render a local camera crop centered on the nominal mark position.
    Synthetic image coordinates increase in the same directions as machine XY.
    Only the renderer receives the true displacement.
    """
    x, y = np.meshgrid(np.arange(SIZE), np.arange(SIZE))
    cx, cy = CENTER + np.asarray(offset_um) / UM_PER_PIXEL
    if min(cx, cy) < 10 or max(cx, cy) > SIZE - 11:
        raise ValueError('Mark outside usable camera field')
    background = 195 + rng.uniform(-20, 20) + rng.uniform(-.22, .22)*(x-CENTER) + rng.uniform(-.22, .22)*(y-CENTER)
    radius = rng.uniform(4.0, 6.0)
    distance = np.hypot(x-cx, y-cy)
    darkness = rng.uniform(90, 135) / (1 + np.exp(np.clip((distance-radius)/.8, -60, 60)))
    image = background - darkness + rng.normal(0, 4, (SIZE, SIZE))
    return np.clip(image, 0, 255).astype(np.uint8)


def measure_mark(image):
    """Segment a dark mark and estimate its subpixel centroid using pixels only."""
    if image.shape != (SIZE, SIZE) or image.dtype != np.uint8:
        raise ValueError('Expected a 128 x 128 grayscale uint8 image')
    smooth = cv2.GaussianBlur(image, (5, 5), 0.9)
    # Remove slowly varying illumination before finding the dark mark.
    background = cv2.GaussianBlur(smooth, (0, 0), 12)
    contrast = background.astype(np.float32) - smooth.astype(np.float32)
    peak = float(contrast.max())
    if peak < 25:
        raise ValueError('Insufficient mark contrast')
    binary = (contrast > max(18, .40*peak)).astype(np.uint8)
    n, labels, stats, _ = cv2.connectedComponentsWithStats(binary, 8)
    if n <= 1:
        raise ValueError('No mark detected')
    label = 1 + int(np.argmax(stats[1:, cv2.CC_STAT_AREA]))
    area = int(stats[label, cv2.CC_STAT_AREA])
    if not 20 <= area <= 250:
        raise ValueError(f'Unexpected mark area: {area}')
    mask = (labels == label).astype(np.uint8)
    # Intensity weighted centroid over the component and its immediate vicinity.
    support = cv2.dilate(mask, np.ones((3, 3), np.uint8))
    weights = np.maximum(contrast, 0) * support
    moments = cv2.moments(weights)
    if moments['m00'] <= 0:
        raise ValueError('Empty centroid support')
    center = np.array([moments['m10']/moments['m00'], moments['m01']/moments['m00']])
    return (center-CENTER)*UM_PER_PIXEL, mask*255, center


def save_preview(image, mask, center):
    OUT.mkdir(exist_ok=True)
    overlay = cv2.cvtColor(image, cv2.COLOR_GRAY2BGR)
    contours, _ = cv2.findContours(mask, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    cv2.drawContours(overlay, contours, -1, (0, 210, 0), 1)
    cv2.drawMarker(overlay, (round(CENTER), round(CENTER)), (255, 100, 0), cv2.MARKER_CROSS, 13, 1)
    cv2.drawMarker(overlay, tuple(np.rint(center).astype(int)), (0, 0, 255), cv2.MARKER_CROSS, 10, 1)
    for name, im in [('camera_image.png', image), ('segmentation_mask.png', mask), ('measurement_overlay.png', overlay)]:
        if not cv2.imwrite(str(OUT/name), cv2.resize(im, (512,512), interpolation=cv2.INTER_NEAREST)):
            raise OSError(f'Cannot save {name}')


def run():
    axis = np.linspace(-1, 1, GRID_SIZE)
    xx, yy = np.meshgrid(axis, axis)
    grid = np.column_stack((xx.ravel(), yy.ravel()))
    rows, vision_errors, total_errors, measurements = [], [], [], []
    # Verify the direction and scale with an independent camera smoke test.
    offsets = np.random.default_rng(890).uniform(-65, 65, (100, 2))
    smoke = []
    for i, truth in enumerate(offsets):
        image = render_mark(truth, np.random.default_rng(990+i))
        estimate, _, _ = measure_mark(image)
        smoke.append(np.linalg.norm(estimate-truth))
    smoke_rms = float(np.sqrt(np.mean(np.square(smoke))))
    print(f'Camera smoke test: RMS centroid error = {smoke_rms:.3f} um (100 marks)', flush=True)
    if smoke_rms > 1:
        raise RuntimeError('Camera measurement smoke test failed')
    for scenario in SCENARIOS:
        for seed in SEEDS:
            # Shared simulated stage/acquisition jitter, identical across methods.
            truth = distortion(grid, scenario, seed)
            jitter = np.random.default_rng(seed+1000).normal(0, NOISE_UM, truth.shape)
            cache = {}
            def acquire(indices):
                for index in indices:
                    i = int(index)
                    if i not in cache:
                        mark = truth[i]+jitter[i]
                        image = render_mark(mark, np.random.default_rng(seed*10000+i))
                        estimate, mask, center = measure_mark(image)
                        cache[i] = estimate
                        vision_errors.append(float(np.linalg.norm(estimate-mark)))
                        total_errors.append(float(np.linalg.norm(estimate-truth[i])))
                        if scenario == 'localized' and seed == 11 and i == int(uniform_indices(4)[5]):
                            save_preview(image, mask, center)
                return np.array([cache[int(i)] for i in indices])
            test = np.random.default_rng(seed+2000).uniform(-.99,.99,(1500,2))
            chosen = list(uniform_indices(4))
            for budget in BUDGETS:
                uniform = uniform_indices(int(np.sqrt(budget)))
                p, y = grid[uniform], acquire(uniform)
                linear = LinearNDInterpolator(p, y)
                rbf = RBFInterpolator(p, y, kernel='thin_plate_spline', smoothing=1e-4)
                gp = fit_gp(p, y)
                while len(chosen) < budget:
                    model = fit_gp(grid[chosen], acquire(chosen))
                    chosen.extend(choose_batch(model, grid, chosen, min(4,budget-len(chosen))))
                adaptive = fit_gp(grid[chosen], acquire(chosen))
                for method, predict in zip(METHODS, (linear, rbf, gp.predict, adaptive.predict)):
                    rows.append(dict(scenario=scenario, seed=seed, points=budget, method=method,
                                     **evaluate(predict,test,scenario,seed)))
                measurements.append(dict(scenario=scenario, seed=seed, points=budget,
                    uniform_xy_mm=(grid[uniform]*HALF_MM).tolist(),
                    adaptive_xy_mm=(grid[chosen]*HALF_MM).tolist(),
                    uniform_offsets_um=y.tolist(), adaptive_offsets_um=acquire(chosen).tolist()))
            print(f'Completed: {scenario}, seed {seed}', flush=True)
    vision_rms = float(np.sqrt(np.mean(np.square(vision_errors))))
    total_rms = float(np.sqrt(np.mean(np.square(total_errors))))
    print(f'\nCamera-only measurement RMS: {vision_rms:.3f} um')
    print(f'Total measurement RMS (camera + jitter): {total_rms:.3f} um')
    print('\nMean RMS residual error (um), across 9 synthetic cases')
    print(f'{"Points":>6}'+''.join(f'{m:>15}' for m in METHODS))
    for budget in BUDGETS:
        print(f'{budget:6d}'+''.join(f'{np.mean([r["rms_um"] for r in rows if r["points"]==budget and r["method"]==m]):15.3f}' for m in METHODS))
    print('\nMean RMS by scenario at 49 points')
    for scenario in SCENARIOS:
        print(f'{scenario:>10}'+''.join(f'{np.mean([r["rms_um"] for r in rows if r["scenario"]==scenario and r["points"]==49 and r["method"]==m]):15.3f}' for m in METHODS))
    print('\nCases reaching RMS <= 1 um (of 9)')
    for budget in BUDGETS:
        print(f'{budget:6d}'+''.join(f'{sum(r["rms_um"]<=1 for r in rows if r["points"]==budget and r["method"]==m):15d}' for m in METHODS))
    OUT.mkdir(exist_ok=True)
    output = OUT/'visual_calibration_results.json'
    output.write_text(json.dumps(dict(plate_mm=2*HALF_MM, camera_um_per_pixel=UM_PER_PIXEL,
        camera_crop_pixels=SIZE, camera_smoke_rms_um=smoke_rms, camera_measurement_rms_um=vision_rms,
        total_measurement_rms_um=total_rms, results=rows, measurements=measurements), indent=2, allow_nan=False), encoding='utf-8')
    print(f'\nSaved: {output}')

if __name__ == '__main__':
    run()
