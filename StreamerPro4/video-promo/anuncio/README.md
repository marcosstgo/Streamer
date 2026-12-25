# Anuncio de TV de Streamer Pro 4 (30 s)

Libreto aprobado por Marcos el 25-dic-2026, con la voz del Bochinchero (Puck + gemini-3.8-flash-tts, la misma receta del bot)
y la música «Envy» (AGST, Epidemic Sound, licencia de Marcos). Salen 16:9 (1920×1080) y 9:16 (1080×1920).

| Archivo | Qué hace |
|---|---|
| `voz.py` | Genera las 7 líneas (quita la etiqueta C2PA del final: era el ruido de «walkie-talkie») |
| `tools/huecos.py` | Capturas del recorrido `--demo` → PNG con el verde (juego) y el magenta (cámara) transparentes + `huecos.json` |
| `anuncio.html` | Toda la animación (motion graphics), cuadro a cuadro con `seek(t)`; `?v=1` para 9:16 |
| `render.js` | Chromium headless (Playwright) → video mudo |
| `mezclar.py` | Voz en sus tiempos + Envy con el golpe en «llegó Streamer Pro 4» (canción desde el seg. 14) + whooshes y clics hechos con ffmpeg; −14 LUFS |
| `hacer.sh` | Todo junto. `./hacer.sh CLIP_CAMARA.mov [inicio]` pone la cámara de verdad (sin clip sale un marcador) |

Fuera del repositorio (derechos de terceros): los clips de BF6, la música, el clip de Envato y la voz generada.
Carpeta de trabajo en corillo-server: `~/streamer-pro-video/anuncio/` (`assets/` con capturas, cuadros del juego y de la cámara).
