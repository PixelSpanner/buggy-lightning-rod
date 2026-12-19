# Final icons from the user's hand-cleaned blank chip:
#  1. scale the blank chip so its cog matches the game's VehicleOxygen1 cog
#  2. add the game's tier stripes (from VehicleStorage2/3) for T2/T3
#  3. add the lightning bolt + arcs (from MultiToolLightningProtection1), shrunk to the size of the O2 symbol
import numpy as np, sys, os
from PIL import Image
from collections import deque
blank, icons, outdir, scale, sx, sy = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), int(sys.argv[5]), int(sys.argv[6])
PAD = 30
def arr(im): return np.asarray(im.convert("RGBA")).astype(float)
def cogbox(a, region):
    x0, y0, x1, y1 = region; sub = a[y0:y1, x0:x1]
    ys, xs = np.nonzero((sub[..., :3].mean(2) > 200) & (sub[..., 3] > 200))
    return xs.min()+x0, ys.min()+y0, xs.max()+x0, ys.max()+y0
O = Image.open(os.path.join(icons, "VehicleOxygen1.png"))
U = Image.open(blank).convert("RGBA")
ub = cogbox(arr(U), (88, 135, 262, 312)); ob = cogbox(arr(O), (28, 44, 92, 112))
s = ((ob[2]-ob[0]) / (ub[2]-ub[0]) + (ob[3]-ob[1]) / (ub[3]-ub[1])) / 2
Us = U.resize((round(U.width*s), round(U.height*s)), Image.LANCZOS)
ox, oy = round(ob[0] - ub[0]*s), round(ob[1] - ub[1]*s)
CW, CH = O.width + 2*PAD, O.height + 2*PAD
chip = Image.new("RGBA", (CW, CH)); chip.alpha_composite(Us, (PAD+ox, PAD+oy))

# tier stripes: pixels bright in VehicleStorageN but not in VehicleStorage1 (storage art sits 4px higher than oxygen art)
s1 = arr(Image.open(os.path.join(icons, "VehicleStorage1.png")))
def stripes(t):
    st = arr(Image.open(os.path.join(icons, f"VehicleStorage{t}.png")))
    diff = (st[..., :3].mean(2) - s1[..., :3].mean(2)) > 40
    layer = np.zeros((CH, CW, 4))
    ys, xs = np.nonzero(diff)
    for y, x in zip(ys, xs):
        if y > 80:  # bottom half of the chip only
            layer[y+4+PAD, x+PAD] = st[y, x]
    return Image.fromarray(layer.astype(np.uint8))

# lightning symbol: big bright connected parts of the lightning chip icon (arcs + bolt), not the pins
L = arr(Image.open(os.path.join(icons, "MultiToolLightningProtection1.png")))
lh, lw = L.shape[:2]
bright = (L[..., :3].mean(2) > 170) & (L[..., 3] > 100)
lab = np.zeros((lh, lw), int); sizes = {}; k = 0
for y in range(lh):
    for x in range(lw):
        if bright[y, x] and not lab[y, x]:
            k += 1; q = deque([(y, x)]); lab[y, x] = k; n = 0
            while q:
                cy, cx = q.popleft(); n += 1
                for dy, dx in ((1,0),(-1,0),(0,1),(0,-1)):
                    ny, nx = cy+dy, cx+dx
                    if 0 <= ny < lh and 0 <= nx < lw and bright[ny, nx] and not lab[ny, nx]:
                        lab[ny, nx] = k; q.append((ny, nx))
            sizes[k] = n
mask = np.isin(lab, [i for i, n in sizes.items() if n > 400])
grown = mask.copy()
for dy, dx in ((1,0),(-1,0),(0,1),(0,-1)):
    grown |= np.roll(np.roll(mask, dy, 0), dx, 1)
alpha = np.where(mask, 255, np.where(grown, (L[..., :3].mean(2) - 40).clip(0, 215) / 215 * 255, 0))
sym = np.zeros((lh, lw, 4)); sym[..., :3] = 255; sym[..., 3] = alpha
ys, xs = np.nonzero(alpha > 0); sym = sym[ys.min():ys.max()+1, xs.min():xs.max()+1]
S = Image.fromarray(sym.astype(np.uint8)); S = S.resize((round(S.width*scale), round(S.height*scale)), Image.LANCZOS)

for t in (1, 2, 3):
    im = chip.copy()
    if t > 1: im.alpha_composite(stripes(t))
    im.alpha_composite(S, (PAD+sx, PAD+sy))
    # Game icons are 256x256 sprites with the art at x=33, y=48 (VehicleOxygen1 layout); match that exactly.
    full = Image.new("RGBA", (256, 256)); full.alpha_composite(im, (33 - PAD, 48 - PAD))
    full.save(os.path.join(outdir, f"BuggyLightningRod{t}.png"))
print("symbol", S.size)
