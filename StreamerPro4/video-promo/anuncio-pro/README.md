# Anuncio de Streamer Pro 4 para quienes no juegan (clases, presentaciones, tutoriales)

Mismo sistema que `../anuncio/` (el de gamers), con otro guion, otra voz y otra música.

- **Voz:** la misma de Puck (`gemini-3.8-flash-tts`) en tono «calmado» (lo escogió Marcos el 26-dic-2026). `voz.py` genera las 7 líneas y
  `revisar_voz.py` las transcribe. Si una línea sale con las instrucciones de estilo leídas en voz alta o con texto inventado, se repite.
  La línea 7 sale mejor en dos partes («Streamer Pro 4.» + el resto) unidas con 0.3 s.
- **Pantalla:** `pantalla.html` es una presentación de taller hecha por nosotros (sin marcas). `node render_pantalla.js` la saca a
  `assets/juego/{s1,s3,s4,s5}/` y entra en los huecos de las capturas de la app, donde en el de gamers iba el juego.
- **Música:** «An Elevated State of Mind» (Imprismed, Epidemic Sound), desde el seg. 18.7: el golpe cae en «Con Streamer Pro 4».
- **Escenas:** 1 clases/presentaciones/tutoriales · 2 logo + GRABAR / EN VIVO · 3 tu pantalla + tu cámara (estilos Normal, Círculo y
  Con borde) · 4 horizontal + vertical · 5 clip guardado · 6 Stream Deck · 7 cierre con «Con el motor de OBS Studio».
- **Zonas seguras:** `node render.js zonas "" [v]` (igual que en el de gamers).
- Falta el clip de cámara (persona presentando a cámara, de Envato); `tomas.sh` se ajusta a sus tiempos cuando llegue.
