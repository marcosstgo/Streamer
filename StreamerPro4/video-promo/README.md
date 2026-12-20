# Video de promoción de Streamer Pro 4

1. **Grabar la interfaz** (CI de Windows): workflow `sp4-video-demo.yml` → la app corre `--autotest --demo` (`Services/AutoTestDemo.cs`)
   y el runner graba la pantalla. El «juego» es verde liso. Artefacto `sp4-demo`: `pantalla.mkv`, `demo-marcas.json`, `grabacion-inicio.txt`.
2. **Textos**: `textos.py FUENTES LOGO SALIDA` (Outfit y colores de la app).
3. **Plan y composición** (fuera de GitHub, en corillo-server): `plan.py CARPETA_VIDEO GRABACION` y `componer.py plan-*.json`.
   El juego de verdad se pone debajo del verde con chromakey en el rectángulo exacto de cada vista previa; zoom suave a lo
   que se explica; música a −14 LUFS. Salen 16:9 (1920×1080) y 9:16 (1080×1920).

Los clips de juego y la música **no van en este repositorio** (derechos de terceros: Battlefield 6 es de EA; la música es de
Epidemic Sound con la licencia de Marcos).
