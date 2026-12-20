#!/usr/bin/env python3
"""Textos en pantalla del video de promoción (PNG con transparencia), con la letra y los colores de Streamer Pro 4.
Uso: textos.py CARPETA_FUENTES LOGO.png SALIDA_DIR"""
import sys, os
from PIL import Image, ImageDraw, ImageFont, ImageFilter

FONTS, LOGO, OUT = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(OUT, exist_ok=True)
NARANJA = (255, 106, 61); FONDO = (11, 14, 20); TEXTO = (243, 245, 250); TEXTO2 = (169, 178, 197)
def f(peso, tam): return ImageFont.truetype(os.path.join(FONTS, f"Outfit-{peso}.ttf"), tam)

def rotulo(nombre, titulo, sub, W, H, escala=1.0, abajo=True):
    """Rótulo abajo a la izquierda: barrita naranja + título + subtítulo, sobre una sombra suave."""
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ft, fs = f("Bold", int(64 * escala)), f("Medium", int(34 * escala))
    d = ImageDraw.Draw(img)
    tw = d.textlength(titulo, font=ft); sw = d.textlength(sub, font=fs) if sub else 0
    pad = int(36 * escala); bar = int(10 * escala)
    bw = int(max(tw, sw) + pad * 2 + bar + 18 * escala)
    bh = int((64 + (52 if sub else 0)) * escala + pad * 1.6)
    x0 = int(70 * escala) if W > H else (W - bw) // 2
    y0 = H - bh - int((90 if W > H else 260) * escala)
    sombra = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(sombra).rounded_rectangle([x0 - 10, y0 - 10, x0 + bw + 10, y0 + bh + 10], radius=int(28 * escala), fill=(0, 0, 0, 150))
    img = Image.alpha_composite(img, sombra.filter(ImageFilter.GaussianBlur(18)))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([x0, y0, x0 + bw, y0 + bh], radius=int(22 * escala), fill=(*FONDO, 228))
    d.rounded_rectangle([x0 + pad // 2, y0 + pad // 2 + 4, x0 + pad // 2 + bar, y0 + bh - pad // 2 - 4], radius=bar // 2, fill=NARANJA)
    tx = x0 + pad // 2 + bar + int(22 * escala)
    d.text((tx, y0 + pad * 0.55), titulo, font=ft, fill=TEXTO)
    if sub: d.text((tx, y0 + pad * 0.55 + 74 * escala), sub, font=fs, fill=TEXTO2)
    img.save(os.path.join(OUT, nombre + ".png"))

def portada(nombre, linea1, linea2, W, H):
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    s = W / 1920 if W > H else W / 1080
    f1 = f("Bold", int(150 * s)); f2 = f("Bold", int(150 * s))
    for i, (t, col) in enumerate([(linea1, TEXTO), (linea2, NARANJA)]):
        fnt = f1 if i == 0 else f2
        w = d.textlength(t, font=fnt)
        y = H / 2 - 170 * s + i * 175 * s
        sombra = Image.new("RGBA", (W, H), (0, 0, 0, 0))
        ImageDraw.Draw(sombra).text(((W - w) / 2, y + 6), t, font=fnt, fill=(0, 0, 0, 200))
        img = Image.alpha_composite(img, sombra.filter(ImageFilter.GaussianBlur(10)))
        d = ImageDraw.Draw(img); d.text(((W - w) / 2, y), t, font=fnt, fill=col)
    img.save(os.path.join(OUT, nombre + ".png"))

def cierre(nombre, W, H):
    img = Image.new("RGBA", (W, H), (*FONDO, 255)); d = ImageDraw.Draw(img)
    # resplandor naranja suave detrás del logo
    glow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    s = W / 1920 if W > H else W / 1080
    cx, cy = W // 2, int(H * (0.36 if W > H else 0.38))
    ImageDraw.Draw(glow).ellipse([cx - 300 * s, cy - 300 * s, cx + 300 * s, cy + 300 * s], fill=(*NARANJA, 70))
    img = Image.alpha_composite(img, glow.filter(ImageFilter.GaussianBlur(120 * s)))
    logo = Image.open(LOGO).convert("RGBA").resize((int(300 * s), int(300 * s)), Image.LANCZOS)
    img.alpha_composite(logo, (cx - logo.width // 2, cy - logo.height // 2))
    d = ImageDraw.Draw(img)
    def centro(t, fnt, y, col):
        w = d.textlength(t, font=fnt); d.text(((W - w) / 2, y), t, font=fnt, fill=col)
    y = cy + 190 * s
    centro("Streamer Pro 4", f("Bold", int(96 * s)), y, TEXTO)
    centro("Descárgalo gratis", f("SemiBold", int(56 * s)), y + 125 * s, NARANJA)
    centro("corillo.live/streamer-pro", f("Medium", int(48 * s)), y + 205 * s, TEXTO)
    centro("Hecho en Puerto Rico · para gamers", f("Regular", int(34 * s)), y + 285 * s, TEXTO2)
    img.save(os.path.join(OUT, nombre + ".png"))

def marca(nombre, W, H):
    """Logo y nombre chiquitos arriba (para la parte del juego)."""
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0)); d = ImageDraw.Draw(img)
    s = W / 1920 if W > H else W / 1080
    logo = Image.open(LOGO).convert("RGBA").resize((int(72 * s), int(72 * s)), Image.LANCZOS)
    x, y = int(50 * s), int(44 * s)
    img.alpha_composite(logo, (x, y))
    d.text((x + logo.width + 16 * s, y + 10 * s), "Streamer Pro 4", font=f("Bold", int(42 * s)), fill=TEXTO)
    img.save(os.path.join(OUT, nombre + ".png"))

ROTULOS = [
    ("r-intro", "Streamer Pro 4", "Gratis · hecho en Puerto Rico"),
    ("r-plataforma", "Conecta tu plataforma", "Corillo, Twitch, YouTube, Kick y más"),
    ("r-conexion", "Prueba tu conexión", "Te dice el bitrate que aguanta tu internet"),
    ("r-camara", "Tu cámara con estilo", "Bordes, formas y color de cine (LUTs)"),
    ("r-vertical", "Horizontal y vertical a la vez", "Para Twitch y para TikTok o Reels"),
    ("r-grabar", "Graba sin transmitir", "Horizontal, vertical o los dos"),
    ("r-clip", "Guarda el momento", "Clip de los últimos segundos con Ctrl+Alt+C"),
    ("r-audio", "Audio claro", "El juego baja solo cuando hablas"),
    ("r-envivo", "Sal en vivo", "Estable, con todo a la vista"),
]
for W, H, suf, esc in [(1920, 1080, "", 1.0), (1080, 1920, "-v", 1.0)]:
    for n, t, s_ in ROTULOS: rotulo(n + suf, t, s_, W, H, esc)
    portada("portada" + suf, "Tu partida.", "Tu stream.", W, H)
    cierre("cierre" + suf, W, H)
    marca("marca" + suf, W, H)
print("ok")
