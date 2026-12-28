# revisar.py <grabación>: la cámara (magenta puro) tiene que estar en todos los cuadros, entera y sin brincos; nada en negro total.
import sys, cv2, numpy as np
c = cv2.VideoCapture(sys.argv[1]); n = miss = black = same = 0; prev = None; steps = []; accel = []; last = None
while True:
    ok, f = c.read()
    if not ok: break
    s = f[::4, ::4].astype(int); n += 1
    m = (s[..., 2] > 170) & (s[..., 0] > 170) & (s[..., 1] < 90)
    if s.max() < 25: black += 1
    ys, xs = np.nonzero(m)
    if len(xs) < 200: miss += 1; prev = last = None; continue
    b = np.array([xs.min(), ys.min(), xs.max(), ys.max()]) * 4
    if prev is not None:
        d = b - prev; steps.append(np.abs(d).max())
    prev = b
s = np.array(steps); mov = s > 4
print(f'cuadros {n}, sin cámara {miss}, negros {black}, en movimiento {mov.sum()}, brinco mayor {s.max()} px, brincos de más de 260 px: {(s > 260).sum()}')
