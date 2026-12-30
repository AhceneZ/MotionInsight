"""Rebuild spatial maps from acquired measurements, not hidden simulator truth."""
import argparse
import json
from pathlib import Path
import sys
import numpy as np
import cv2
from calibration_benchmark import HALF_MM, GRID_SIZE, fit_gp, choose_batch


def render_panel(field, points, next_xy, title, unit, upper):
    # Machine +Y is upwards on display; the grid is stored in increasing Y order.
    pixels = np.uint8(np.clip(field.reshape(GRID_SIZE, GRID_SIZE)[::-1] / upper, 0, 1)*255)
    size = 320
    heat = cv2.applyColorMap(cv2.resize(pixels, (size,size), interpolation=cv2.INTER_LINEAR), cv2.COLORMAP_VIRIDIS)
    panel = np.full((400, 470, 3), (39, 29, 19), np.uint8)
    panel[45:365,45:365] = heat
    def put(s, xy, scale=.48, color=(235,235,235)):
        cv2.putText(panel,s,xy,cv2.FONT_HERSHEY_SIMPLEX,scale,color,1,cv2.LINE_AA)
    def xy_pixel(p):
        return (int(round(45+(p[0]+1)*159.5)),int(round(45+(1-p[1])*159.5)))
    for p in points:
        cv2.circle(panel, xy_pixel(p), 3, (0,0,0), -1, cv2.LINE_AA)
        cv2.circle(panel, xy_pixel(p), 2, (255,255,255), -1, cv2.LINE_AA)
    cv2.drawMarker(panel,xy_pixel(next_xy),(0,165,255),cv2.MARKER_CROSS,14,2,cv2.LINE_AA)
    cv2.rectangle(panel,(45,45),(364,364),(160,160,160),1)
    colors = cv2.applyColorMap(np.uint8(np.linspace(255,0,320)).reshape(-1,1),cv2.COLORMAP_VIRIDIS)
    panel[45:365,380:394]=np.repeat(colors,14,axis=1)
    put(title,(12,27),.59)
    put(f'{upper:.2f}',(399,52),.41)
    put(f'{upper/2:.2f}',(399,208),.41)
    put('0',(399,364),.41)
    put(unit,(378,386),.40)
    put('-50',(37,382)); put('0',(201,382)); put('50',(352,382)); put('X mm',(175,397),.39)
    put('50',(12,51),.39); put('0',(21,208),.39); put('-50',(6,364),.39); put('Y mm',(2,35),.36)
    return panel


def build(data, scenario, seed, budget, strategy, output):
    row = next(r for r in data['measurements'] if (r['scenario'],r['seed'],r['points'])==(scenario,seed,budget))
    p=np.asarray(row[strategy+'_xy_mm'],float)/HALF_MM
    y=np.asarray(row[strategy+'_offsets_um'],float)
    if p.shape != (budget,2) or y.shape != p.shape or not np.isfinite(p).all() or not np.isfinite(y).all():
        raise ValueError('Invalid stored measurements')
    axis=np.linspace(-1,1,GRID_SIZE); xx,yy=np.meshgrid(axis,axis)
    grid=np.column_stack((xx.ravel(),yy.ravel()))
    indices=np.argmin(np.linalg.norm(grid[None,:,:]-p[:,None,:],axis=2),axis=1)
    if not np.allclose(grid[indices],p) or len(set(indices))!=budget:
        raise ValueError('Measurement positions do not match candidate grid')
    gp=fit_gp(p,y)
    mean,std=gp.predict(grid,return_std=True)
    if std.ndim==2: std=np.sqrt(np.mean(std**2,axis=1))
    field=mean.reshape(GRID_SIZE,GRID_SIZE,2)
    curvature=np.linalg.norm(np.gradient(np.gradient(field,axis=0),axis=0)+np.gradient(np.gradient(field,axis=1),axis=1),axis=2).ravel()
    acquisition=std*(1+np.clip(curvature/max(np.quantile(curvature,.90),1e-9),0,3))
    acquisition[indices]=0
    next_index=choose_batch(gp,grid,indices.tolist(),1)[0]
    if next_index in indices or next_index != int(np.argmax(acquisition)):
        raise RuntimeError('Acquisition map inconsistent with benchmark selector')
    next_xy=grid[next_index]
    magnitude=np.linalg.norm(mean,axis=1)
    panels=[render_panel(magnitude,p,next_xy,'Estimated displacement','um',max(float(magnitude.max()),1e-9)),
            render_panel(std,p,next_xy,'GP posterior uncertainty','um',max(float(std.max()),1e-9)),
            render_panel(acquisition,p,next_xy,'Adaptive acquisition score','score',max(float(acquisition.max()),1e-9))]
    # All three maps share the same XY geometry; scales differ and are printed separately.
    composite=np.hstack(panels)
    output.parent.mkdir(parents=True,exist_ok=True)
    if not cv2.imwrite(str(output),composite): raise IOError('Could not write map image')
    return dict(next_xy_mm=(next_xy*HALF_MM).tolist(), predicted_offset_um=float(magnitude[next_index]),
                posterior_std_um=float(std[next_index]), acquisition_score=float(acquisition[next_index]),points=budget)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('scenario',choices=['smooth','localized','mixed']); parser.add_argument('seed',type=int)
    parser.add_argument('budget',type=int); parser.add_argument('strategy',choices=['uniform','adaptive']); parser.add_argument('output',type=Path)
    args=parser.parse_args()
    source=Path(__file__).with_name('visual_calibration_output')/'visual_calibration_results.json'
    data=json.loads(source.read_text(encoding='utf-8'))
    print(json.dumps(build(data,args.scenario,args.seed,args.budget,args.strategy,args.output),allow_nan=False))

if __name__=='__main__': main()
