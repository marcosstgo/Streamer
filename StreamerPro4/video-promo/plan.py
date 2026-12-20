#!/usr/bin/env python3
"""Arma los dos planes (16:9 y 9:16) del video de promoción. Uso: plan.py CARPETA_VIDEO GRABACION_DIR
CARPETA_VIDEO tiene clips/ (juego), musica/musica.wav y textos/. Los tiempos van con las marcas de demo-marcas.json."""
import json, sys, os
V, G = sys.argv[1], sys.argv[2]
C = lambda n: os.path.join(V, "clips-bf6", n + ".mp4")
T = lambda n, suf: os.path.join(V, "textos", n + suf + ".png")
H_RECT = [400, 162, 1094, 614]                 # vista previa horizontal (solo horizontal)
B_RECT, V_RECT = [326, 220, 932, 524], [1276, 394, 294, 348]   # con «Horizontal + Vertical»
def vh(clip, d): return [{"rect": H_RECT, "clip": C(clip), "clip_desde": d}]
def vb(clip, d): return [{"rect": B_RECT, "clip": C(clip), "clip_desde": d}, {"rect": V_RECT, "clip": C(clip), "clip_desde": d}]
def segs(suf):
    vert = suf == "-v"
    mk = [{"img": T("marca", suf), "de": 0.0, "a": 99}] if vert else []
    def tx(n, dur, de=0.35): return [{"img": T(n, suf), "de": de, "a": dur - 0.15}] + [dict(m, a=dur) for m in mk]
    return [
        {"tipo": "juego", "clip": C("05-techos"), "desde": 9.5, "dur": 5.0, "vol_juego": 0.9, "fundido": [0.4, 0],
         "textos": [{"img": T("portada", suf), "de": 0.6, "a": 4.85}]},
        {"tipo": "app", "desde": "estudio+0.3", "dur": 5.5, "vistas": vh("01-mira", 0.2), "zoom": [1.0, 1.12], "centro": [947, 470], "textos": tx("r-intro", 5.5)},
        {"tipo": "app", "desde": "ajustes+0.4", "dur": 7.0, "vistas": vh("05-techos", 0.2), "zoom": [1.15, 1.5], "centro": [800, 380], "textos": tx("r-plataforma", 7.0)},
        {"tipo": "app", "desde": "conexion+0.8", "dur": 6.5, "velocidad": 1.5, "vistas": vh("05-techos", 8.5), "zoom": [1.45, 1.6], "centro": [800, 590], "textos": tx("r-conexion", 6.5)},
        {"tipo": "app", "desde": "camara+0.3", "dur": 9.5, "vistas": vh("01-mira", 6), "zoom": [1.0, 1.55], "centro": [1230, 440], "textos": tx("r-camara", 9.5)},
        {"tipo": "app", "desde": "vertical+0.6", "dur": 6.3, "vistas": vb("08-ciudad-noche", 9.2), "zoom": [1.0, 1.15], "centro": [950, 480], "textos": tx("r-vertical", 6.3),
         "cuadro_9x16": 1080, "zoom_9x16": [1.05, 1.15]},
        {"tipo": "app", "desde": "grabar+0.2", "dur": 6.0, "vistas": vb("05-techos", 2), "zoom": [1.0, 1.7], "centro": [1560, 330], "textos": tx("r-grabar", 6.0)},
        {"tipo": "app", "desde": "clip-0.3", "dur": 4.3, "vistas": vb("01-mira", 10.5), "zoom": [1.7, 1.7], "centro": [1560, 330], "textos": tx("r-clip", 4.3, 0.1)},
        {"tipo": "app", "desde": "audio+0.3", "dur": 5.2, "vistas": vb("01-mira", 3), "zoom": [1.0, 1.45], "centro": [1380, 620], "textos": tx("r-audio", 5.2)},
        {"tipo": "app", "desde": "envivo-0.2", "dur": 13.0, "vistas": vb("02-polvo", 2.5), "zoom": [1.3, 1.0], "centro": [1500, 380], "textos": tx("r-envivo", 13.0)},
        {"tipo": "tarjeta", "imagen": T("cierre", suf), "dur": 7.7, "fundido": [0.5, 0.8]},
    ]
for suf, w, h, nombre in [("", 1920, 1080, "sp4-promo-16x9"), ("-v", 1080, 1920, "sp4-promo-9x16")]:
    cfg = {"ancho": w, "alto": h, "tmp": os.path.join(V, "tmp", nombre), "grabacion": os.path.join(G, "pantalla.mkv"),
           "marcas": os.path.join(G, "demo-marcas.json"), "inicio_grabacion": os.path.join(G, "grabacion-inicio.txt"),
           "musica": os.path.join(V, "musica", "musica.wav"), "vol_musica": 0.85, "salida": os.path.join(V, "salida", nombre + ".mp4"),
           "tapar": [[1385, 68, 165, 32]], "segmentos": segs(suf), "rehacer": True}
    json.dump(cfg, open(os.path.join(V, f"plan-{nombre}.json"), "w"), indent=1, ensure_ascii=False)
print("ok")
