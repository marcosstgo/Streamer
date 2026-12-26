#!/usr/bin/env python3
"""Audio del anuncio para no gamers: voz calmada en sus tiempos + «An Elevated State of Mind» (golpe en «Con Streamer Pro 4») que baja cuando
habla + whooshes y clics hechos con ffmpeg. Uso: mezclar.py VIDEO_MUDO SALIDA.mp4
Los tiempos son los mismos de anuncio.html (T y ESC)."""
import os, subprocess, sys, json, urllib.request

D = os.path.dirname(os.path.abspath(__file__))
mudo, salida = sys.argv[1], sys.argv[2]
L = [.80, 5.30, 10.20, 15.55, 20.90, 25.00, 28.15]          # cada línea de la voz
CORTES = [5.15, 10.05, 15.4, 20.75, 24.85, 28.0]                    # whoosh en cada cambio de escena
CLICS = [10.05 + 2.75, 10.05 + 3.6, 10.05 + 4.5, 20.90 + 1.35, 25.00 + .75]   # estilos, Ctrl+Alt+C y la tecla del Stream Deck
MUSICA_DESDE = 18.7      # «An Elevated State of Mind» (Epidemic): el golpe (seg. 24.0) cae en la línea 2 (5.30 s)
FIN = 37.0


def alguien_en_vivo():
    try:
        items = json.load(urllib.request.urlopen("http://127.0.0.1:9997/v3/paths/list", timeout=3)).get("items", [])
        return any(not i["name"].startswith("pruebas/") for i in items)
    except Exception:
        return True


def ff(args):
    cmd = ["ffmpeg", "-hide_banner", "-loglevel", "error", "-y"] + args
    subprocess.run((["nice", "-n", "15"] if alguien_en_vivo() else []) + cmd, check=True)


sfx = os.path.join(D, "sfx"); os.makedirs(sfx, exist_ok=True)
# whoosh: ruido rosa que sube y baja, con un barrido de filtro
ff(["-f", "lavfi", "-i", "anoisesrc=color=pink:amplitude=0.6:d=0.7:r=48000", "-af",
    "highpass=f=300,lowpass=f=6000,afade=t=in:d=0.35:curve=exp,afade=t=out:st=0.35:d=0.35:curve=exp,aecho=0.6:0.4:40:0.3,volume=0.5",
    "-ac", "2", os.path.join(sfx, "whoosh.wav")])
# clic: golpecito corto
ff(["-f", "lavfi", "-i", "sine=f=2400:d=0.05:r=48000", "-f", "lavfi", "-i", "anoisesrc=color=white:amplitude=0.5:d=0.04:r=48000",
    "-filter_complex", "[0][1]amix=2,afade=t=out:st=0.005:d=0.04,volume=0.8", "-ac", "2", os.path.join(sfx, "clic.wav")])

entradas, filtros, voces, efectos = [], [], [], []
for i, t in enumerate(L, 1):
    entradas += ["-i", os.path.join(D, f"voz/final/{i:02d}.wav")]
    filtros.append(f"[{i}:a]aresample=48000,pan=stereo|c0=c0|c1=c0,adelay={int(t * 1000)}|{int(t * 1000)}[v{i}]")
    voces.append(f"[v{i}]")
n = len(L) + 1   # la entrada 0 es el video
entradas += ["-ss", str(MUSICA_DESDE), "-t", str(FIN), "-i", os.path.join(D, "musica/elevated.wav")]
m = n; n += 1
for k, t in enumerate(CORTES):
    entradas += ["-i", os.path.join(sfx, "whoosh.wav")]
    filtros.append(f"[{n}:a]adelay={int((t - .35) * 1000)}|{int((t - .35) * 1000)}[w{k}]"); efectos.append(f"[w{k}]"); n += 1
for k, t in enumerate(CLICS):
    entradas += ["-i", os.path.join(sfx, "clic.wav")]
    filtros.append(f"[{n}:a]adelay={int(t * 1000)}|{int(t * 1000)}[c{k}]"); efectos.append(f"[c{k}]"); n += 1
filtros += [
    f"{''.join(voces)}amix=inputs={len(voces)}:normalize=0,apad=whole_dur={FIN},volume=1.6,asplit[voz][llave]",
    f"[{m}:a]volume=0.55,afade=t=out:st={FIN - 2.2}:d=2.2[mus]",
    "[mus][llave]sidechaincompress=threshold=0.03:ratio=8:attack=20:release=350[musb]",
    f"{''.join(efectos)}amix=inputs={len(efectos)}:normalize=0,volume=0.55[fx]",
    f"[musb][voz][fx]amix=inputs=3:duration=first:normalize=0,atrim=0:{FIN},loudnorm=I=-14:TP=-1.5:LRA=11,alimiter=limit=0.8:level=false[a]",
]
ff(["-i", mudo] + entradas + ["-filter_complex", ";".join(filtros), "-map", "0:v", "-map", "[a]",
    "-c:v", "copy", "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-shortest", "-movflags", "+faststart", salida])
print("listo", salida)
