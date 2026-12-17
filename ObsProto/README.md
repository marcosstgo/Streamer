# ObsProto: Streamer Pro sobre libobs (prototipo)

Prueba para decidir si **Streamer Pro 4** se monta sobre **libobs**, el núcleo de OBS Studio (lo mismo que hace
Streamlabs Desktop), en vez de FFmpeg `ddagrab`. No toca la app WPF: es un programa de consola aparte.

Qué hace: arranca libobs con Direct3D 11, carga solo 9 módulos de OBS, crea una fuente, codifica con x264 + AAC y
transmite por RTMP durante N segundos, imprimiendo bytes, cuadros y cuadros perdidos cada 5 s.

- `Program.cs`: el prototipo. `Native.cs`: las ~50 funciones de `obs.dll` que usa (P/Invoke directo, sin librerías de terceros).
- `medir-minimo.ps1`: mide y copia el subconjunto de OBS que habría que distribuir.
- CI: `.github/workflows/obs-prototipo.yml` (en cada push a `obs-prototipo`). Baja el zip portable oficial de la última
  versión estable de OBS, arma el paquete mínimo, transmite 60 s al canal de pruebas de Corillo
  (`pruebas/obs-ci-<run_id>`) y lo verifica con `ffprobe`. Deja el artefacto **ObsProto-pc** listo para la PC.

## Resultado en GitHub Actions (17-dic-2026, OBS 33.0.3)

- El runner no tiene GPU (adaptador «Microsoft Hyper-V Video»). libobs cargó D3D11 en **WARP**
  («Microsoft Basic Render Driver», nivel 11.0) en 1.7 s. Con WARP la composición va por CPU, pero alcanza para 720p30.
- 60 s transmitidos **desde el paquete mínimo** (56 MB): 19.6 MB enviados, ~2600 kbps, 1757 cuadros, **0 perdidos**
  ([corrida 50145496189](https://github.com/marcosstgo/Streamer/actions/runs/50145496189); artefacto ObsProto-pc: 24 MB en zip).
- `ffprobe` leyendo el canal mientras transmitía: **video h264 Main 1280x720 30 fps, audio aac 48000 Hz estéreo**.
- `monitor_capture` se crea pero da 0x0: el runner no tiene escritorio que duplicar (esperado).
- NVENC no se registra (no hay NVIDIA); QSV y AMF cargan pero no registran codificador (no hay Intel/AMD). En una PC
  con GPU aparecen solos (`obs_nvenc_h264_tex`, `h264_texture_amf`, `obs_qsv11_v2`, etc.).
- Aviso inofensivo: `CoInitializeEx failed: 0x80010106` (el hilo de .NET ya es MTA). En la app WPF, libobs debe
  vivir en su propio hilo MTA, no en el hilo de la interfaz (STA).

## Probar en la PC (captura de juego real)

1. En GitHub, la corrida más reciente de «Prototipo libobs» en la rama `obs-prototipo` → artefacto **ObsProto-pc** → descargar.
2. Descomprimir en `C:\ObsProto` (debe quedar `C:\ObsProto\bin\64bit\ObsProto.exe`). Hace falta el
   [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (ya está si Streamer Pro corre).
3. Abrir PowerShell **en `C:\ObsProto\bin\64bit`** y poner la clave del canal de pruebas sin que se vea:
   ```powershell
   $env:CORILLO_PRUEBAS_KEY = Read-Host -MaskInput "Clave de pruebas"
   ```
4. Pruebas, una a la vez (cada una transmite a `rtmp://media.corillo.live/pruebas/<nombre>`; el canal no sale en el sitio ni graba):
   ```powershell
   # a) Pantalla completa + audio del sistema + micrófono, con NVENC (si la tarjeta es NVIDIA)
   .\ObsProto.exe --source monitor --name pc-monitor --encoder obs_nvenc_h264_tex --seconds 120 | Tee-Object monitor.log

   # b) Juego a pantalla completa (abrir el juego primero, en una partida o en el campo de tiro)
   .\ObsProto.exe --source game --name pc-juego --encoder obs_nvenc_h264_tex --seconds 300 | Tee-Object juego.log

   # c) Juego en una ventana concreta ("Título:Clase:ejecutable", igual que en OBS)
   .\ObsProto.exe --source game --window "Battlefield 6:<clase>:bf6.exe" --name pc-juego --seconds 300
   ```
   Mientras transmite, desde cualquier máquina: `ffprobe rtmp://media.corillo.live/pruebas/pc-juego` o verlo con VLC.
5. Qué anotar: en el registro, las líneas `[obs ...] [game-capture: ...]` (si dice *hooked* y con qué API: D3D11/D3D12/Vulkan),
   los cuadros perdidos, el uso de CPU/GPU, y **si el juego o su anticheat se queja**. Para Battlefield 6 empezar por
   un juego sin anticheat estricto, y luego BF6 en el campo de tiro (ver riesgo abajo).

Codificadores en la PC: `obs_x264` (CPU), NVENC `obs_nvenc_h264_tex` / `obs_nvenc_hevc_tex` / `obs_nvenc_av1_tex`,
AMD `h264_texture_amf`, Intel `obs_qsv11_v2`. El registro imprime la lista real al arrancar («codificadores: …»).

## Investigación

### 1. Licencia

libobs (y los módulos de OBS) son **GPL-2.0-or-later**. Cargar `obs.dll` y llamar sus funciones desde Streamer Pro
forma una obra combinada: si se distribuye, Streamer Pro **entero** tiene que ir bajo una licencia compatible con la GPL,
con su código fuente disponible, el texto de la licencia y los avisos de copyright de OBS. No sirve dejar el repo «sin
licencia» (hoy solo tiene `LICENSE-FFMPEG.txt`), ni una licencia propietaria o MIT sola para la app.

- **Recomendación: GPL-3.0-or-later** para Streamer Pro (es lo que usa Streamlabs Desktop, y RePlays, que es C# con libobs).
  GPL-2.0-or-later de OBS se puede combinar con GPL-3.0. Poner `LICENSE` con el texto de la GPL-3.0, un
  `THIRD-PARTY-NOTICES` con OBS Studio (GPL-2.0+, enlace al código de la versión exacta que se distribuye), FFmpeg y x264 (GPL).
- El build de FFmpeg que trae OBS incluye x264, así que es GPL de todas formas.
- Ojo: la marca «OBS» no se puede usar para el producto; decir «usa libobs de OBS Studio» está bien.

Fuentes: [licencia de OBS (COPYING)](https://github.com/obsproject/obs-studio/blob/master/COPYING),
[Streamlabs Desktop (GPL-3.0)](https://github.com/stream-labs/desktop), [RePlays (GPL-3.0)](https://github.com/lulzsun/RePlays).

### 2. Cómo usar libobs desde C#

| Opción | Estado (dic-2026) | Veredicto |
|---|---|---|
| **P/Invoke directo a `obs.dll`** del zip oficial | Funciona (este prototipo). ~50 funciones, C plano, structs simples. | **Recomendada** |
| [lulzsun/libobs-sharp](https://github.com/lulzsun/libobs-sharp) (MIT) | Activo (agosto 2026), lo usa RePlays con game capture. Atado a OBS 30, API cruda 1:1. | Buena referencia; no hace falta como dependencia |
| [GoaLitiuM/libobs-sharp](https://github.com/GoaLitiuM/libobs-sharp) | Abandonado desde 2016 (libobs 0.15) | No |
| [stream-labs/obs-studio-node](https://github.com/stream-labs/obs-studio-node) | Activo, pero es para Node/Electron, con su propio fork de OBS y un proceso servidor | No (no es .NET) |
| Proceso hijo en C++ | Aísla los cuelgues de libobs de la interfaz; pide C++, CMake y un protocolo propio | Plan B si libobs tumba la app |

P/Invoke directo porque: la superficie que Streamer Pro necesita es pequeña, se usa el zip **oficial y firmado** de OBS
sin compilar nada, y se actualiza de versión cambiando el zip. Hay que cuidar dos cosas que el prototipo ya enseña:
en OBS 33 `obs_load_all_modules` ya no hace nada (los módulos viven en `core\<módulo>\` y se cargan con
`obs_open_module` + `obs_init_module`), y libobs busca `data\libobs` relativo a la carpeta actual.

### 3. Qué hay que distribuir

Medido en el CI con OBS 33.0.3 (zip oficial: 225 MB comprimido, 588 MB descomprimido, 2404 archivos):

| Parte | Tamaño |
|---|---|
| `bin\64bit`: `obs.dll`, `libobs-d3d11`, `libobs-winrt` (captura WGC), FFmpeg (avcodec 38 MB), x264, srt, rist, curl, pruebas de NVENC/QSV/AMF | 52.6 MB |
| `core\`: image-source, obs-ffmpeg (AAC, AMF, archivos), obs-x264, obs-nvenc, obs-qsv11, obs-outputs (RTMP), rtmp-services, win-capture (monitor, ventana, juego, `graphics-hook32/64.dll`, `inject-helper32/64.exe`, `get-graphics-offsets32/64.exe`), win-wasapi | 3.2 MB |
| `data\libobs` (shaders) | 0.1 MB |
| **Total** | **~56 MB** sin comprimir (24 MB en zip, medido) |

Fuera quedan Qt, la interfaz de OBS, el navegador (obs-browser, 400 MB), scripting, websocket, decklink/aja y los `.pdb`.
Streamer Pro hoy ya baja FFmpeg essentials de gyan.dev aparte (~100 MB en zip), así que en tamaño es parecido o menor.

### 4. Game capture y anticheat

- **Fuera de OBS sí funciona**: `game_capture` es parte del módulo `win-capture`, no de la interfaz. Lanza
  `inject-helper64.exe`, que mete `graphics-hook64.dll` en el juego; la imagen vuelve por textura compartida.
  RePlays y Streamlabs lo usan así. Hace falta que esos archivos estén en `core\win-capture\data\` tal cual vienen.
- **Lista blanca**: según OBS, los anticheats eximen el hook **por su certificado de firma**: «may require updates to
  anti-cheat solutions that specifically exempt the current certificate» ([OBS KB: Capture Hook Certificate Update](https://obsproject.com/kb/capture-hook-certificate-update)).
  Desde OBS 31.1 el hook va firmado con dos certificados (RSA nuevo + ECC). Como Streamer Pro distribuiría **el mismo
  `graphics-hook64.dll` oficial, sin recompilar**, lleva la misma firma; por eso es razonable esperar que herede la exención.
  Si se recompilara libobs o el hook, se perdería.
- **Lo que no se sabe**: no hay documento público de EA que diga qué permite **Javelin** (Battlefield 6) ni si mira
  también el proceso que inyecta (que sería `inject-helper64.exe` lanzado por Streamer Pro, no por `obs64.exe`).
  EA solo publica categorías prohibidas (remapeo de entradas, radares de sonido, overlays con zoom o resaltado)
  ([actualización anticheat temporada 4](https://www.ea.com/games/battlefield/battlefield-6/news/battlefield-6-anticheat-update-season-4)).
  En los foros de EA hay usuarios de OBS que dicen que Game Capture de BF6 sale negro y usan captura de pantalla/ventana
  ([foro OBS](https://obsproject.com/forum/threads/obs-32-1-2-detects-the-battlefield-6-game-window-but-it-doesn%E2%80%99t-display-any-video.195795/),
  [foro EA](https://forums.ea.com/discussions/battlefield-6-technical-issues-en/obs-recording-and-battlefield-6/13636606)).
  **Sin certeza.** Para BF6 lo seguro es empezar con `monitor_capture`/`window_capture` (WGC o DXGI, sin inyectar nada),
  y probar `game_capture` en el campo de tiro antes que en partidas con rango.
