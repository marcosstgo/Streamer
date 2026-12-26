#!/usr/bin/env python3
"""Voz del anuncio de Streamer Pro 4 para no gamers (clases, presentaciones): misma voz del Bochinchero (Puck + gemini-3.8-flash-tts) con tono «calmado», escogido por Marcos el 26-dic-2026.
Antes: la receta del Bochinchero (Puck + gemini-3.8-flash-tts, estilo entre corchetes).
Uso: voz.py VARIANTE   (receta = estilo exacto del bot; anuncio = mismo estilo + «como anuncio de televisión»)."""
import base64, json, os, subprocess, sys, urllib.request
import struct


def solo_audio(datos):
    """Copia de bochinchero/voz.py: los modelos 3.x mandan un WAV con una etiqueta C2PA después del sonido; tocada como
    audio es el «walkie-talkie» del final. Devuelve solo el PCM."""
    if datos[:4] != b"RIFF" or datos[8:12] != b"WAVE":
        return datos
    i = 12
    while i + 8 <= len(datos):
        nombre, largo = datos[i:i + 4], int.from_bytes(datos[i + 4:i + 8], "little")
        if nombre == b"data":
            return datos[i + 8:i + 8 + largo]
        i += 8 + largo + largo % 2
    raise ValueError("WAV sin sonido")
ESTILO = "[acento puertorriqueño, tono cálido, seguro y amigable, ritmo natural, como un anuncio de televisión para profesionales]"
VARIANTES = {"calmado": ESTILO}
LINEAS = [
    "¿Tú das clases, presentaciones o enseñas lo que haces en la computadora?",
    "Con Streamer Pro 4 lo grabas, o sales en vivo, en un par de clics.",
    "Tu pantalla, tu presentación… y tu cámara al lado, con estilo.",
    "En horizontal y en vertical: YouTube, Twitch y TikTok, todo a la vez.",
    "¿Dijiste algo bueno? Un botón y el clip queda guardado.",
    "Y si tienes Stream Deck, lo controlas todo desde ahí.",
    "Streamer Pro 4. Gratis, en español y hecho en Puerto Rico. Búscalo en corillo punto laiv.",
]
var = sys.argv[1] if len(sys.argv) > 1 else "calmado"
solo = {int(x) for x in sys.argv[2].split(",")} if len(sys.argv) > 2 else None
key = os.environ["GEMINI_API_KEY"]
out = f"voz/{var}"; os.makedirs(out, exist_ok=True)
for i, t in enumerate(LINEAS, 1):
    if solo and i not in solo: continue
    body = {"contents": [{"parts": [{"text": f"{VARIANTES[var]} {t}"}]}],
            "generationConfig": {"responseModalities": ["AUDIO"],
                                 "speechConfig": {"voiceConfig": {"prebuiltVoiceConfig": {"voiceName": "Puck"}}}}}
    req = urllib.request.Request("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash-tts:generateContent",
                                 data=json.dumps(body).encode(), headers={"x-goog-api-key": key, "Content-Type": "application/json"})
    r = json.load(urllib.request.urlopen(req, timeout=90))
    pcm = solo_audio(base64.b64decode(next(p["inlineData"]["data"] for p in r["candidates"][0]["content"]["parts"] if "inlineData" in p)))
    raw = f"{out}/{i:02d}.pcm"; open(raw, "wb").write(pcm)
    subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "s16le", "-ar", "24000", "-ac", "1", "-i", raw,
                    "-af", "silenceremove=start_periods=1:start_threshold=-50dB,areverse,silenceremove=start_periods=1:start_threshold=-50dB,areverse",
                    f"{out}/{i:02d}.wav"], check=True)
    os.remove(raw); print(var, i, "ok")
