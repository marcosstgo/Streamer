#!/usr/bin/env python3
"""Capturas del recorrido --demo → PNG con el verde (juego) y el magenta (cámara) transparentes + huecos.json con el
rectángulo de cada zona. Uso: huecos.py CAPTURAS_DIR SALIDA_DIR"""
import sys, os, json
import numpy as np
from PIL import Image
from scipy import ndimage

src, dst = sys.argv[1], sys.argv[2]
os.makedirs(dst, exist_ok=True)
info = {}


def alfa_de(a, kind):
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    d = g - np.maximum(r, b) if kind == "juego" else np.minimum(r, b) - g
    return np.clip((d - 60) / 120, 0, 1)


for f in sorted(os.listdir(src)):
    if not f.endswith(".png"):
        continue
    a = np.asarray(Image.open(os.path.join(src, f)).convert("RGB")).astype(np.float32)
    hueco = np.zeros(a.shape[:2], np.float32)
    zonas = []
    for kind in ("juego", "camara"):
        al = alfa_de(a, kind)
        lab, n = ndimage.label(ndimage.binary_closing(al > 0.5, iterations=3))
        for sl in ndimage.find_objects(lab):
            ys, xs = sl
            w, h = xs.stop - xs.start, ys.stop - ys.start
            if w * h < (4000 if kind == "juego" else 1500):
                continue
            zonas.append({"tipo": kind, "x": int(xs.start), "y": int(ys.start), "w": int(w), "h": int(h)})
        hueco = np.maximum(hueco, al)
    # quita el tinte en los bordes suaves
    borde = (hueco > 0.02) & (hueco < 0.98)
    m = np.maximum(a[..., 0], a[..., 2])
    a[..., 1] = np.where(borde, np.minimum(a[..., 1], m + 20), a[..., 1])
    rgba = np.dstack([a, (1 - hueco) * 255]).clip(0, 255).astype(np.uint8)
    Image.fromarray(rgba, "RGBA").save(os.path.join(dst, f))
    info[f] = zonas
json.dump(info, open(os.path.join(dst, "huecos.json"), "w"), indent=1)
print(json.dumps(info, indent=0)[:1500])
