"""Fixed-budget decision support on the stored synthetic camera benchmark.
This is retrospective model comparison, not a live stopping rule or an LLM.
"""
import argparse
import json
import math
from pathlib import Path
from statistics import mean

METHODS = ('Linear', 'RBF', 'Uniform GP', 'Adaptive GP')
BUDGETS = (16, 25, 36, 49, 64, 81, 100)
CASES = {(s, seed) for s in ('smooth', 'localized', 'mixed') for seed in (11, 22, 33)}
INPUT = Path(__file__).with_name('visual_calibration_output') / 'visual_calibration_results.json'


def summarize(data, target, required):
    if not math.isfinite(target) or target <= 0 or not 1 <= required <= len(CASES):
        raise ValueError('Target must be positive and required cases must be between 1 and 9')
    # Fail explicitly rather than silently treating absent/duplicated rows as failures.
    if 'camera_measurement_rms_um' not in data:
        raise ValueError('Expected the visual calibration benchmark, not the numerical-only benchmark')
    indexed = {}
    for row in data['results']:
        key = (row['scenario'], row['seed'], row['method'], row['points'])
        rms = float(row['rms_um'])
        if key in indexed or not math.isfinite(rms) or rms < 0:
            raise ValueError(f'Invalid or duplicate result: {key}')
        indexed[key] = rms
    expected = {(s, seed, m, n) for s, seed in CASES for m in METHODS for n in BUDGETS}
    if set(indexed) != expected:
        raise ValueError('Expected all 252 unique scenario/seed/method/budget rows')
    methods = []
    for method in METHODS:
        rows = []
        for n in BUDGETS:
            values = [indexed[s, seed, method, n] for s, seed in sorted(CASES)]
            rows.append(dict(points=n, cases_passed=sum(x <= target for x in values),
                             mean_rms_um=mean(values), worst_case_rms_um=max(values)))
        eligible = next((r for r in rows if r['cases_passed'] >= required), None)
        methods.append(dict(method=method, budgets=rows, minimum=eligible))
    # Least measured marks; ties prefer more passing cases then lower mean RMS.
    eligible = [m for m in methods if m['minimum'] is not None]
    eligible.sort(key=lambda m: (m['minimum']['points'], -m['minimum']['cases_passed'],
                                 m['minimum']['mean_rms_um'], m['method']))
    best = eligible[0] if eligible else None
    rbf = next(m for m in methods if m['method'] == 'RBF')['minimum']
    savings = (100 * (1 - best['minimum']['points']/rbf['points'])
               if best is not None and rbf is not None else None)
    return dict(target_um=target, required_cases=required, total_cases=len(CASES), methods=methods,
                recommendation=best['method'] if best else None,
                recommended_budget=best['minimum']['points'] if best else None,
                reduction_vs_rbf_pct=savings)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('target', type=float, nargs='?', default=1.0)
    parser.add_argument('required_cases', type=int, nargs='?', default=9)
    parser.add_argument('--input', type=Path, default=INPUT)
    args = parser.parse_args()
    report = summarize(json.loads(args.input.read_text(encoding='utf-8')), args.target, args.required_cases)
    print(json.dumps(report, allow_nan=False))


if __name__ == '__main__':
    main()
