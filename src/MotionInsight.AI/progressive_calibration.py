"""Progressive virtual optical calibration; no hardware controller connected.
Stopping uses new camera measurements, never hidden audit truth.
"""
from calibration_benchmark import (HALF_MM, GRID_SIZE, NOISE_UM, BUDGETS,
    SCENARIOS, SEEDS, distortion, uniform_indices, fit_gp, choose_batch, evaluate)
from visual_calibration import render_mark, measure_mark
from scipy.interpolate import RBFInterpolator
import argparse
import json
import numpy as np

VERIFY_COUNT = 24


def run(scenario, seed, budget, target):
    if scenario not in SCENARIOS or seed not in SEEDS or budget not in BUDGETS:
        raise ValueError('Unsupported scenario, seed or budget')
    if not np.isfinite(target) or target <= 0:
        raise ValueError('Target must be positive and finite')
    axis = np.linspace(-1, 1, GRID_SIZE)
    xx, yy = np.meshgrid(axis, axis)
    grid = np.column_stack((xx.ravel(), yy.ravel()))
    jitter = np.random.default_rng(seed+1000).normal(0, NOISE_UM, grid.shape)
    # One independent verification point per cell of a 6 x 4 stratified layout.
    # Same locations at each checkpoint; fresh jitter shared across policies.
    rng = np.random.default_rng(seed+37000)
    cells = np.array([(x,y) for y in range(4) for x in range(6)])
    verify = -0.96 + 1.92*(cells+rng.uniform(.1,.9,cells.shape))/[6,4]
    audit = np.random.default_rng(seed+2000).uniform(-.99,.99,(1500,2))
    cache = {}
    def acquire(indices):
        for index in indices:
            i = int(index)
            if i not in cache:
                actual = distortion(grid[i:i+1],scenario,seed)[0]+jitter[i]
                cache[i] = measure_mark(render_mark(actual,np.random.default_rng(seed*10000+i)))[0]
        return np.array([cache[int(i)] for i in indices])
    def verify_model(predict, n):
        command = verify - predict(verify)/(1000*HALF_MM)
        actual_offset = (command-verify)*HALF_MM*1000 + distortion(command,scenario,seed)
        noise = np.random.default_rng(seed*100000+n).normal(0,NOISE_UM,actual_offset.shape)
        measurements = np.array([measure_mark(render_mark(v,np.random.default_rng(seed*1000000+n*100+i)))[0]
                       for i,v in enumerate(actual_offset+noise)])
        return float(np.sqrt(np.mean(np.sum(measurements**2,axis=1))))
    def space_fill(chosen, count):
        for _ in range(count):
            distance = np.min(np.linalg.norm(grid[:,None,:]-grid[chosen][None,:,:],axis=2),axis=1)
            distance[chosen] = -np.inf
            chosen.append(int(np.argmax(distance)))
    results = []
    checkpoints = [b for b in BUDGETS if b <= budget]
    for name in ('Space-filling RBF','Space-filling GP','Adaptive GP'):
        chosen = list(map(int,uniform_indices(4)))
        rows=[]
        for n in checkpoints:
            while len(chosen)<n:
                count=min(4,n-len(chosen))
                if name=='Adaptive GP':
                    gp=fit_gp(grid[chosen],acquire(chosen))
                    chosen.extend(choose_batch(gp,grid,chosen,count))
                else:
                    space_fill(chosen,count)
            p,y=grid[chosen],acquire(chosen)
            if name=='Space-filling RBF':
                predict=RBFInterpolator(p,y,kernel='thin_plate_spline',smoothing=1e-4)
            else:
                predict=fit_gp(p,y).predict
            verified=verify_model(predict,n)
            cost=n+VERIFY_COUNT*(len(rows)+1)
            rows.append(dict(points=n,verification_marks=VERIFY_COUNT*(len(rows)+1),total_marks=cost,verification_rms_um=verified))
            if verified<=target:
                break
        # Hidden simulator truth used only AFTER stopping, for independent audit.
        metrics=evaluate(predict,audit,scenario,seed)
        results.append(dict(method=name,steps=rows,target_reached=bool(verified<=target),
                            audit=metrics,audit_target_reached=bool(metrics['rms_um']<=target),
                            selected_xy_mm=(grid[chosen]*HALF_MM).tolist()))
    return dict(scenario=scenario,seed=seed,max_fit_points=budget,target_um=target,
                verification_marks_per_check=VERIFY_COUNT,results=results)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('scenario',choices=SCENARIOS); p.add_argument('seed',type=int,choices=SEEDS)
    p.add_argument('budget',type=int,choices=BUDGETS); p.add_argument('target',type=float)
    a=p.parse_args()
    print(json.dumps(run(a.scenario,a.seed,a.budget,a.target),allow_nan=False))

if __name__=='__main__': main()
