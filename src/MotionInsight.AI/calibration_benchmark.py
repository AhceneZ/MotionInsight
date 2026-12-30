"""Synthetic optical calibration benchmark, independent of proprietary hardware SDKs."""
import os
for name in ("OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS", "OMP_NUM_THREADS"):
    os.environ[name] = "1"
import json
from pathlib import Path
import numpy as np
from scipy.interpolate import LinearNDInterpolator, RBFInterpolator
from sklearn.gaussian_process import GaussianProcessRegressor
from sklearn.gaussian_process.kernels import ConstantKernel, Matern

HALF_MM = 50.0
GRID_SIZE = 41
NOISE_UM = 0.5
BUDGETS = (16, 25, 36, 49, 64, 81, 100)
TOLERANCE_UM = 5.0  # Illustrative only; not a hardware specification.
METHODS = ("Linear", "RBF", "Uniform GP", "Adaptive GP")
SCENARIOS = ("smooth", "localized", "mixed")
SEEDS = (11, 22, 33)


def distortion(p, scenario, seed):
    """Synthetic displacement in micrometers at normalized XY coordinates."""
    x, y = p.T
    r2 = x*x + y*y
    rng = np.random.default_rng(seed)
    cx, cy = rng.uniform(-0.55, 0.55, 2)
    width = rng.uniform(0.13, 0.23)
    bump = np.exp(-((x-cx)**2 + (y-cy)**2)/(2*width**2))
    smooth = np.column_stack((12*x + 6*y + 13*x*r2,
                              -4*x + 9*y + 10*y*r2))
    local = np.column_stack((40*bump, -30*bump))
    if scenario == "smooth":
        return smooth
    if scenario == "localized":
        return 0.35*smooth + local
    if scenario == "mixed":
        wave = np.column_stack((4*np.sin(4*x+2*y), 3*np.cos(3*y-x)))
        return smooth + local + wave
    raise ValueError(scenario)


def uniform_indices(side):
    a = np.rint(np.linspace(0, GRID_SIZE-1, side)).astype(int)
    return (a[:, None]*GRID_SIZE + a[None, :]).ravel()


def fit_gp(p, y):
    # Identical fixed model for both GP strategies.
    kernel = ConstantKernel(35.0**2, constant_value_bounds="fixed") * Matern(
        length_scale=0.32, length_scale_bounds="fixed", nu=2.5)
    gp = GaussianProcessRegressor(kernel=kernel, alpha=NOISE_UM**2,
                                  optimizer=None, normalize_y=False)
    return gp.fit(p, y)


def choose_batch(gp, grid, chosen, count):
    """Posterior uncertainty + estimated local curvature + batch diversity."""
    mean, std = gp.predict(grid, return_std=True)
    if std.ndim == 2:
        std = np.sqrt(np.mean(std**2, axis=1))
    field = mean.reshape(GRID_SIZE, GRID_SIZE, 2)
    dyy = np.gradient(np.gradient(field, axis=0), axis=0)
    dxx = np.gradient(np.gradient(field, axis=1), axis=1)
    curvature = np.linalg.norm(dxx + dyy, axis=2).ravel()
    scale = max(np.quantile(curvature, .90), 1e-9)
    acquisition = std * (1 + np.clip(curvature/scale, 0, 3))
    available = np.ones(len(grid), dtype=bool)
    available[chosen] = False
    batch = []
    for _ in range(count):
        idx = int(np.argmax(np.where(available, acquisition, -np.inf)))
        batch.append(idx)
        available[idx] = False
        distance = np.linalg.norm(grid-grid[idx], axis=1)
        acquisition *= 1 - np.exp(-(distance/0.18)**2)
    return batch


def evaluate(predict, test, scenario, seed):
    # Apply one inverse correction and evaluate the forward map at that command.
    corrected = test - predict(test)/(1000*HALF_MM)
    actual_mm = corrected*HALF_MM + distortion(corrected, scenario, seed)/1000
    error = np.linalg.norm((actual_mm-test*HALF_MM)*1000, axis=1)
    return {"rms_um": float(np.sqrt(np.mean(error**2))),
            "max_um": float(np.max(error)),
            "p95_um": float(np.quantile(error, .95)),
            "within_5um_pct": float(100*np.mean(error <= TOLERANCE_UM))}


def run():
    axis = np.linspace(-1, 1, GRID_SIZE)
    xx, yy = np.meshgrid(axis, axis)
    grid = np.column_stack((xx.ravel(), yy.ravel()))
    rows = []
    for scenario in SCENARIOS:
        for seed in SEEDS:
            rng = np.random.default_rng(seed+1000)
            # Shared measurement noise; methods only access selected points.
            measured = distortion(grid, scenario, seed) + rng.normal(
                0, NOISE_UM, (len(grid), 2))
            test = np.random.default_rng(seed+2000).uniform(-0.99, 0.99, (1500, 2))
            chosen = list(uniform_indices(4))
            for budget in BUDGETS:
                uniform = uniform_indices(int(np.sqrt(budget)))
                p, y = grid[uniform], measured[uniform]
                linear = LinearNDInterpolator(p, y)
                rbf = RBFInterpolator(p, y, kernel="thin_plate_spline", smoothing=1e-4)
                uniform_gp = fit_gp(p, y)
                while len(chosen) < budget:
                    gp = fit_gp(grid[chosen], measured[chosen])
                    chosen.extend(choose_batch(gp, grid, chosen,
                                               min(4, budget-len(chosen))))
                adaptive_gp = fit_gp(grid[chosen], measured[chosen])
                predictors = (linear, rbf, uniform_gp.predict, adaptive_gp.predict)
                for method, predict in zip(METHODS, predictors):
                    metrics = evaluate(predict, test, scenario, seed)
                    rows.append(dict(scenario=scenario, seed=seed, method=method,
                                     points=budget, **metrics))
            print(f"Completed: {scenario}, seed {seed}", flush=True)
    print("\nMean RMS residual error (um), across 9 synthetic cases")
    print(f"{'Points':>6}" + ''.join(f"{m:>15}" for m in METHODS))
    for budget in BUDGETS:
        means = [np.mean([r['rms_um'] for r in rows if r['points']==budget
                          and r['method']==m]) for m in METHODS]
        print(f"{budget:6d}" + ''.join(f"{v:15.3f}" for v in means))
    print("\nMean RMS by scenario at 49 points (3 seeds each)")
    for scenario in SCENARIOS:
        print(f"{scenario:>10}" + ''.join(f"{np.mean([r['rms_um'] for r in rows if r['scenario']==scenario and r['points']==49 and r['method']==m]):15.3f}" for m in METHODS))
    print("\nCases reaching RMS <= 5 um (of 9), by measurement budget")
    for budget in BUDGETS:
        counts = [sum(r['rms_um'] <= TOLERANCE_UM for r in rows if r['points']==budget
                      and r['method']==m) for m in METHODS]
        print(f"{budget:6d}" + ''.join(f"{v:15d}" for v in counts))
    out = Path(__file__).with_name("calibration_results.json")
    out.write_text(json.dumps({"plate_mm": 2*HALF_MM, "measurement_noise_um": NOISE_UM,
                               "illustrative_rms_target_um": TOLERANCE_UM,
                               "results": rows}, indent=2), encoding="utf-8")
    print(f"\nSaved: {out}")


if __name__ == "__main__":
    run()
