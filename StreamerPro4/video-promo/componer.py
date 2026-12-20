#!/usr/bin/env python3
"""Compone el video de promoción de Streamer Pro 4 a partir de:
  - la grabación de pantalla del CI (pantalla.mkv + demo-marcas.json + grabacion-inicio.txt; el «juego» es verde liso),
  - clips de juego (se ponen debajo del verde con chromakey, en el rectángulo exacto de cada vista previa),
  - los textos de textos.py y la música.
Uso: componer.py CONFIG.json   (rutas y segmentos; ver plan-16x9.json). Corre con nice y deja todo en la carpeta de salida.
Los clips de juego y la música NO van en el repositorio (derechos de terceros): solo sus rutas en el config local."""
import json, subprocess, sys, os, shlex
from datetime import datetime

cfg = json.load(open(sys.argv[1]))
W, H, FPS = cfg["ancho"], cfg["alto"], 30
TMP = cfg["tmp"]; os.makedirs(TMP, exist_ok=True)
REC = cfg["grabacion"]
marks = {m["paso"]: m["segundo"] for m in json.load(open(cfg["marcas"]))}
t_rec = datetime.fromisoformat(open(cfg["inicio_grabacion"], encoding="utf-8-sig").read().strip().replace("Z", "+00:00")[:26] + "+00:00")
t_app = datetime.fromisoformat(next(m["utc"] for m in json.load(open(cfg["marcas"])) if m["paso"] == "inicio").replace("Z", "")[:26] + "+00:00")
OFF = (t_app - t_rec).total_seconds() + cfg.get("ajuste_inicio", 0.0)
print(f"desfase grabación→app: {OFF:.2f} s")

def alguien_en_vivo():
    """Corillo: si alguien transmite, lo pesado va con nice para no quitarle CPU al servidor de video."""
    try:
        import urllib.request
        items = json.load(urllib.request.urlopen("http://127.0.0.1:9997/v3/paths/list", timeout=3)).get("items", [])
        return any(not i["name"].startswith("pruebas/") for i in items)
    except Exception:
        return True  # sin poder saberlo, con cuidado

def run(cmd):
    vivo = alguien_en_vivo()
    print("  $", " ".join(shlex.quote(c) for c in cmd[:6]), "…", "(con nice: alguien en vivo)" if vivo else "")
    if cmd[0] == "ffmpeg": cmd = cmd[:1] + ["-threads", "0"] + cmd[1:]
    subprocess.run((["nice", "-n", "15"] if vivo else []) + cmd, check=True)

def t(spec):
    """«paso», «paso+1.5» o «paso-0.3» → segundo en la grabación."""
    import re
    m = re.fullmatch(r"(.+?)([+-][0-9.]+)?", spec)
    return marks[m.group(1)] + float(m.group(2) or 0) + OFF

KEY = "chromakey=0x00FF00:0.16:0.06"
segs = []
for i, s in enumerate(cfg["segmentos"]):
    out = os.path.join(TMP, f"s{i:02d}.mp4"); segs.append((out, s))
    if os.path.exists(out) and not cfg.get("rehacer"): continue
    dur = s["dur"]
    inputs, fc = [], []
    if s["tipo"] == "juego":
        # Juego a pantalla completa (intro) con texto encima.
        inputs += ["-ss", str(s.get("desde", 0)), "-t", str(dur), "-i", s["clip"]]
        fc.append(f"[0:v]scale={W}:{H}:force_original_aspect_ratio=increase,crop={W}:{H},setsar=1,fps={FPS},eq=brightness=-0.16:saturation=0.85,vignette=PI/3.5[v0]")
        last = "v0"
    elif s["tipo"] == "tarjeta":
        inputs += ["-loop", "1", "-t", str(dur), "-i", s["imagen"]]
        fc.append(f"[0:v]scale={W}:{H},setsar=1,fps={FPS},format=yuv420p[v0]")
        last = "v0"
    else:  # «app»: tramo de la grabación con el juego debajo del verde
        a = t(s["desde"]); speed = s.get("velocidad", 1.0)
        inputs += ["-ss", f"{a:.3f}", "-t", f"{dur * speed:.3f}", "-i", REC]
        tapar = "".join(f",drawbox=x={x}:y={y}:w={w}:h={h}:color=0x161A27:t=fill" for x, y, w, h in cfg.get("tapar", []))
        fc.append(f"[0:v]setpts=(PTS-STARTPTS)/{speed},fps={FPS}{tapar},split={1 + len(s['vistas'])}[rec]" + "".join(f"[r{k}]" for k in range(len(s["vistas"]))))
        base = "rec"
        for k, v in enumerate(s["vistas"]):
            x, y, w, h = v["rect"]
            inputs += ["-ss", str(v.get("clip_desde", 0)), "-t", str(dur), "-i", v["clip"]]
            n = len(inputs) // 4 if False else None
            idx = 1 + k
            fc.append(f"[{idx}:v]scale={w}:{h}:force_original_aspect_ratio=increase,crop={w}:{h},setsar=1,fps={FPS},setpts=PTS-STARTPTS[g{k}]")
            fc.append(f"[r{k}]crop={w}:{h}:{x}:{y},{KEY}[k{k}]")
            fc.append(f"[g{k}][k{k}]overlay=format=auto[c{k}]")
            fc.append(f"[{base}][c{k}]overlay={x}:{y}[b{k}]")
            base = f"b{k}"
        # Zoom suave hacia la parte que se explica: z va de z0 a z1 a lo largo del tramo, centrado en (cx, cy).
        z0, z1 = s.get("zoom", [1.0, 1.0]); cx, cy = s.get("centro", [960, 540])
        n = int(dur * FPS)
        zexpr = f"{z0}+({z1}-{z0})*(1-cos(PI*min(on/{n},1)))/2"
        if W > H:
            fc.append(f"[{base}]zoompan=z='{zexpr}':x='max(0,min(iw-iw/zoom,{cx}-iw/zoom/2))':y='max(0,min(ih-ih/zoom,{cy}-ih/zoom/2))':d=1:s=1920x1080:fps={FPS}[v0]")
        else:
            # 9:16: un cuadrado de la interfaz (centrado en lo que se explica) sobre el juego desenfocado.
            sq = s.get("cuadro_9x16", 1080); X = max(0, min(1920 - sq, cx - sq // 2)); Y = max(0, min(1080 - sq, cy - sq // 2))
            z9 = s.get("zoom_9x16", [max(1.25, z0 * 1.1), max(1.25, z1 * 1.1)])
            zexpr9 = f"{z9[0]}+({z9[1]}-{z9[0]})*(1-cos(PI*min(on/{n},1)))/2"
            fc.append(f"[{base}]crop={sq}:{sq}:{X}:{Y},zoompan=z='{zexpr9}':x='max(0,min(iw-iw/zoom,{cx - X}-iw/zoom/2))':y='max(0,min(ih-ih/zoom,{cy - Y}-ih/zoom/2))':d=1:s=1000x1000:fps={FPS}[sq]")
            vclip = s["vistas"][0]
            inputs += ["-ss", str(vclip.get("clip_desde", 0)), "-t", str(dur), "-i", vclip["clip"]]
            bi = len([x for x in inputs if x == "-i"]) - 1
            fc.append(f"[{bi}:v]scale={W}:{H}:force_original_aspect_ratio=increase,crop={W}:{H},setsar=1,fps={FPS},setpts=PTS-STARTPTS,boxblur=24:2,eq=brightness=-0.28:saturation=0.8[bg]")
            fc.append(f"[sq]pad=1016:1016:8:8:color=0xFF6A3D[sqb];[bg][sqb]overlay=(W-w)/2:{s.get('y_9x16', 330)}[v0]")
        last = "v0"
    # Textos con fundido
    for j, txt in enumerate(s.get("textos", [])):
        inputs += ["-loop", "1", "-t", str(dur), "-i", txt["img"]]
        idx = len([x for x in inputs if x == "-i"]) - 1
        a0, a1 = txt.get("de", 0.25), txt.get("a", dur - 0.25)
        fc.append(f"[{idx}:v]format=rgba,fade=t=in:st={a0}:d=0.35:alpha=1,fade=t=out:st={a1 - 0.35}:d=0.35:alpha=1[t{j}]")
        fc.append(f"[{last}][t{j}]overlay=0:0[o{j}]"); last = f"o{j}"
    fades = s.get("fundido", [0, 0])
    post = []
    if fades[0]: post.append(f"fade=t=in:st=0:d={fades[0]}")
    if fades[1]: post.append(f"fade=t=out:st={dur - fades[1]}:d={fades[1]}")
    fc.append(f"[{last}]{','.join(post + ['format=yuv420p'])}[out]")
    run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", *inputs, "-filter_complex", ";".join(fc), "-map", "[out]",
         "-t", str(dur), "-r", str(FPS), "-c:v", "libx264", "-preset", "medium", "-crf", "17", "-pix_fmt", "yuv420p", out])

# Unir los tramos
lista = os.path.join(TMP, "lista.txt")
open(lista, "w").write("".join(f"file '{o}'\n" for o, _ in segs))
video = os.path.join(TMP, "video.mp4")
run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "concat", "-safe", "0", "-i", lista, "-c", "copy", video])
total = sum(s["dur"] for _, s in segs)

# Audio: música + el sonido del juego por debajo (más fuerte en la intro), normalizado a −14 LUFS.
juego_parts, offs = [], 0.0
ain, af = ["-i", cfg["musica"]], []
k = 1
for o, s in segs:
    clip = s.get("clip") or (s.get("vistas") or [{}])[0].get("clip")
    if clip:
        desde = s.get("desde", 0) if s["tipo"] == "juego" else (s.get("vistas") or [{}])[0].get("clip_desde", 0)
        vol = s.get("vol_juego", 0.22)
        ain += ["-ss", str(desde), "-t", str(s["dur"]), "-i", clip]
        af.append(f"[{k}:a]aresample=48000,volume={vol},adelay={int(offs * 1000)}|{int(offs * 1000)}[j{k}]"); juego_parts.append(f"[j{k}]"); k += 1
    offs += s["dur"]
mus_vol = cfg.get("vol_musica", 1.0)
af.append(f"[0:a]atrim=0:{total},volume={mus_vol},afade=t=out:st={total - 2.5}:d=2.5[m]")
af.append(f"[m]{''.join(juego_parts)}amix=inputs={1 + len(juego_parts)}:normalize=0:duration=first,loudnorm=I=-14:TP=-1.5:LRA=11[a]")
audio0 = os.path.join(TMP, "audio0.wav"); audio = os.path.join(TMP, "audio.wav")
run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", *ain, "-filter_complex", ";".join(af), "-map", "[a]", "-ar", "48000", audio0])
# Segunda pasada: medir y llevar exacto a −14 LUFS (con limitador para no pasar de −1.5 dBTP).
import re
med = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-i", audio0, "-af", "ebur128=peak=true", "-f", "null", "-"], capture_output=True, text=True).stderr
I = float(re.findall(r"I:\s+(-?[0-9.]+) LUFS", med)[-1])
run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", audio0, "-af", f"volume={-14 - I:.2f}dB,alimiter=limit=0.84:level=false", "-ar", "48000", audio])
run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", video, "-i", audio, "-map", "0:v", "-map", "1:a", "-c:v", "copy",
     "-c:a", "aac", "-b:a", "192k", "-shortest", "-movflags", "+faststart", cfg["salida"]])
print("listo:", cfg["salida"], f"{total:.1f} s")
