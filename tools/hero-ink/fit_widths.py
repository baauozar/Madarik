"""Pick a mask stroke width per pen stroke from rasterised glyph masks (m{i}.npy from the scratchpad raster step).
Usage: fit_widths.py <dir with m0..m4.npy>   (6 px per unit, origin x=140,y=250)"""
import sys, numpy as np
from scipy.ndimage import distance_transform_edt
sys.path.insert(0, __file__.rsplit("/", 1)[0].rsplit("\\", 1)[0])
import strokes as ST
D = sys.argv[1]; SC = 6; X0, Y0 = 140, 250
masks = [np.load(f"{D}/m{i}.npy") for i in range(5)]
H, W = masks[0].shape
yy, xx = np.mgrid[0:H, 0:W]
def dist_to(segs):
    pts = np.array(ST.sample(segs, 40))
    px = (pts[:, 0] - X0) * SC; py = (pts[:, 1] - Y0) * SC
    # distance map from the centre-line pixels
    img = np.ones((H, W), bool)
    for x, y in zip(px, py):
        img[int(round(y)), int(round(x))] = False
    # draw lines densely
    for a, b in zip(range(len(px) - 1), range(1, len(px))):
        for t in np.linspace(0, 1, 12):
            img[int(round(py[a] + (py[b] - py[a]) * t)), int(round(px[a] + (px[b] - px[a]) * t))] = False
    return distance_transform_edt(img) / SC
order = {}
for n, (sid, *_r) in enumerate(ST.STROKES):
    order[sid] = n
by_glyph = {}
for sid, letter, gi, pts, lift in ST.STROKES:
    by_glyph.setdefault(gi, []).append((sid, ST.bezier_path(pts)))
D2 = {}          # stroke id -> distance map
OWN = np.full((H, W), -1)   # global stroke index owning each outline pixel
ALL = np.zeros((H, W), bool)
need = {}
for gi, lst in by_glyph.items():
    m = masks[gi]; ALL |= m
    dists = [dist_to(s) for _, s in lst]
    owner = np.argmin(np.stack(dists), 0)
    for k, (sid, segs) in enumerate(lst):
        D2[sid] = dists[k]
        own = m & (owner == k)
        OWN[own] = order[sid]
        need[sid] = (dists[k][own].max(), np.percentile(dists[k][own], 99), segs)
for sid, (nd, p99, segs) in need.items():
    w = 2 * nd + 1
    cov = D2[sid] <= w / 2
    leak = (cov & (OWN > order[sid])).sum() / SC**2
    print(f"{sid:9s} len={ST.length(segs):6.1f} half={nd:5.2f} p99={p99:5.2f} width={w:5.1f} leak-into-later={leak:6.1f}u2")
