# Streamer Pro 4

El streamer de Corillo con el **motor de OBS Studio (libobs 33.0.3)** por dentro y una interfaz nueva en WPF.
En desarrollo en la rama `streamer-pro-4` (no hay release todavía).

## Probarlo en la PC

1. En GitHub → Actions → **Streamer Pro 4** → la corrida más reciente → artefacto **StreamerPro4-pc** → descargar.
2. Descomprimir en `C:\StreamerPro4\` (debe quedar `C:\StreamerPro4\StreamerPro4.exe` y la carpeta `C:\StreamerPro4\obs\`).
3. Abrir `StreamerPro4.exe`. No hace falta instalar .NET ni OBS: todo va en la carpeta.
4. La primera vez crea la escena **Principal** con la pantalla principal, el audio del escritorio y el micrófono.
5. **Ajustes** (engranaje arriba a la derecha): servidor `rtmp://media.corillo.live/live`, canal y clave.
   La clave se guarda cifrada con DPAPI (solo tu usuario de Windows la puede leer) y nunca sale en el registro.
6. **SALIR EN VIVO**.

Datos y registro: `%APPDATA%\StreamerPro4\` (`ajustes.json`, `escenas.json`, `sp4.log`).

## Actualizaciones

Al abrir, la app busca en segundo plano (unos segundos después de arrancar el motor, con 8 s de límite y callada si no
hay red) la versión más nueva en `api.github.com/repos/marcosstgo/Streamer/releases`: la más alta que no sea borrador,
con etiqueta `v4…` y el asset `StreamerPro4-<versión>-win-x64.zip` (las betas también; la 3.x lee `releases/latest`, que
no ve los prerelease). Compara con semver completo (`4.0.0-beta.10` > `beta.9`; `4.0.0` > cualquier beta).
También está **Buscar actualizaciones** en Créditos.

**Nunca actualiza sola**: pregunta «Hay una versión nueva de Streamer Pro 4: X. ¿Actualizar ahora?» con las notas,
**Actualizar** / **Ahora no**. Si está en vivo no pregunta: sale un aviso pequeño («Versión nueva») en la barra de título
y lo ofrece al terminar de transmitir. Con «Ahora no» el aviso se queda para actualizar más tarde.

Cómo actualiza:
1. Baja el zip a `%TEMP%\StreamerPro4-actualizacion\` con progreso y Cancelar, calculando el SHA-256 mientras baja;
   lo compara con el `.zip.sha256` del release y con el tamaño. Si no cuadra: mensaje y **no se cambia nada**.
2. Lo descomprime ahí mismo y comprueba que trae `StreamerPro4.exe`.
3. Abre ese `StreamerPro4.exe` nuevo como actualizador (`--apply-update`) y la app se cierra. El actualizador espera a que
   cierre (por PID), mueve los archivos del paquete viejo a `sp4-anterior.old` **dentro de la misma carpeta** (es un
   renombre, instantáneo), copia los nuevos y abre la app. Si algo falla a medias, borra lo copiado, devuelve lo viejo y
   abre la versión anterior con un aviso. Si la versión nueva se cierra antes de avisar que arrancó, también vuelve atrás.
4. La versión nueva, ya arrancada, avisa al actualizador y borra `sp4-anterior.old` y lo de `%TEMP%`.

Solo se mueven las entradas del paquete (las que trae la versión nueva y las que anotó la anterior en `sp4-paquete.txt`):
si la carpeta tiene otras cosas tuyas, se quedan. `%APPDATA%\StreamerPro4` (escenas, ajustes, clave, registro) nunca se toca.
Si la carpeta no deja escribir (p. ej. en Archivos de programa sin administrador), lo dice y ofrece abrir la página de descarga.
Cada paso queda en `sp4.log`.

**Contrato entre versiones**: la versión vieja abre el exe de la nueva con
`--apply-update --pid N --target CARPETA --marker ARCHIVO --log-dir CARPETA [--relaunch-arg X]…`, y el actualizador abre la
instalada con `--update-started ARCHIVO` o `--update-failed MOTIVO`. Una versión publicada usa los nombres de la siguiente:
**no cambiarlos**.

Pruebas sin publicar nada: `--update-feed URL|ARCHIVO` cambia la lista de versiones y `--autotest-update` acepta solo y
escribe `actualizacion.json` en `--out` (la app reabierta escribe `actualizacion-nueva.json`).

## Música

**+ Agregar fuente → Música** toca las canciones de una carpeta (con o sin subcarpetas) o de varios archivos escogidos,
una tras otra: mp3, wav, flac, m4a, aac, ogg y opus. Opciones: en orden o **aleatorio** (no repite una canción hasta que
hayan sonado todas) y **repetir la lista**. Es audio solamente: va al mezclador como el micrófono (suena en todas las
escenas) y su tira muestra la canción que suena con ⏮ anterior, ⏯ pausa/seguir y ⏭ siguiente, además de silencio,
volumen, medidor y quitar. Cada canción nueva sale en Actividad y en `sp4.log` como «Tocando: …».
En `escenas.json` se guarda la carpeta o los archivos, las opciones y la última canción, y al reabrir sigue por ahí.
Si un archivo ya no está o no se puede tocar, se salta con un solo aviso; una carpeta sin canciones da un mensaje claro.

**La música que suena en una transmisión tiene que tener licencia para usarse en vivo** (si no, la plataforma puede
silenciar o bajar el video, o reclamar derechos).

## Mezcla de audio

- **Niveles de fábrica (solo fuentes nuevas; lo guardado no se toca):** micrófono 0 dB; audio del sistema (juego, apps)
  y música −12 dB; video o archivo −6 dB. Los dispositivos de **SteelSeries Sonar** (nombre con «Sonar») entran a 0 dB,
  porque Sonar ya pone sus niveles. El deslizador se mueve igual que siempre.
- **Quitar ruido** (interruptor en cada micrófono): filtro `noise_suppress_filter_v2` de OBS con RNNoise. Apagado de
  fábrica: nunca se prende solo (Sonar ya trae ClearCast).
- **Bajar el juego cuando hablo** (interruptor arriba del mezclador, apagado de fábrica): un `compressor_filter` de OBS
  en todo lo que no es micrófono, con sidechain en el micrófono escogido (el primero si no se escoge). En ⚙: el
  micrófono, **Cuánto baja** (6–20 dB, 15 de fábrica) y **Qué tan rápido vuelve** (0.1–1.5 s, 0.4 de fábrica).
  Compresión 10:1, ataque 10 ms; el umbral sale de «Cuánto baja» para una voz normal (pico −15 dBFS):
  umbral = −15 − baja/0.9 (con 15 dB, −31.7 dB). Con voz más fuerte baja un poco más. Todo cambia en vivo.
- Se guarda en `escenas.json` (`Ducking` y `NoiseSuppression` de cada fuente); escenas viejas abren con todo apagado.
- El autotest (`--audio CARPETA`) lo mide transmitiendo: ruido blanco con y sin RNNoise, y un «juego» que baja cuando
  suena la «voz» (apagado, 15 dB, 8 dB y apagado otra vez).

Por dentro no usa VLC: es una sola `ffmpeg_source` con `looping=false`. Cuando termina una canción libobs emite
`media_ended` (desde el hilo de FFmpeg); el aviso solo se pasa al hilo de la interfaz y desde ahí se cambia `local_file`
con `obs_source_update`, que reinicia la fuente con el archivo nuevo (no se llama a libobs dentro del aviso: cambiar el
archivo destruye ese hilo y se trancaría). Un vigilante salta un archivo que nunca arrancó.

## Cómo está armado

```
StreamerPro4/
  StreamerPro4.Obs/     envoltura de libobs (P/Invoke a obs.dll, sin librerías de terceros)
  StreamerPro4.Core/    ajustes, escenas guardadas, clave con DPAPI, dirección RTMP (sin interfaz)
  StreamerPro4/         la app WPF
  StreamerPro4.Tests/   pruebas de Core y de las listas de libobs (xUnit)
```

**El motor (`StreamerPro4.Obs`)**

- `ObsEngine`: libobs vive en su propio hilo **MTA** con una cola; todo cambio de estado pasa por `Invoke`/`InvokeAsync`.
  Arranca D3D11, audio 48 kHz estéreo y carga 10 módulos uno a uno (incluido `obs-filters`: compresor y RNNoise) de `obs\core\<módulo>\` (`obs_open_module` +
  `obs_init_module`; en OBS 33 `obs_load_all_modules` no hace nada). El registro de libobs va a `sp4.log`.
- `ObsSource`, `ObsScene`/`ObsSceneItem`: fuentes y escenas; cada fuente se ajusta al lienzo sin deformar (bounds
  SCALE_INNER, centrada).
- `ObsCatalog` + `PropertyItems`: monitores (salta el «[Seleccionar pantalla…]»), ventanas y dispositivos de audio
  leídos de las propiedades de libobs. El monitor principal es el que está en (0,0).
- `ObsVolMeter`: medidores con `obs_volmeter`; el callback es un puntero estático (`UnmanagedCallersOnly`) y un
  `GCHandle` mantiene vivo el objeto.
- `ObsDisplay`: la vista previa. `obs_display_create` sobre una ventana Win32 hija (`PreviewHost`, un `HwndHost`) y un
  callback de dibujo que pinta la textura principal ajustada a la ventana.
- `ObsSource.OnMediaEnded` y `obs_source_media_*` (pausa, reinicio, estado, duración): señales de una fuente con
  `signal_handler_connect` sobre `obs_source_get_signal_handler`, callback estático + `GCHandle` (lo usa la Música).
- `ObsStream`: NVENC (`obs_nvenc_h264_tex`) si hay, si no x264, ambos sin cuadros B (el HLS de MediaMTX y WebRTC los rechazan); AAC; `rtmp_custom` + `rtmp_output`; reconexión;
  señales `start/stop/reconnect` de libobs; si NVENC no arranca, prueba con x264.

**La app**: `StudioViewModel` arma escenas, fuentes y mezclador desde `escenas.json`, maneja la transmisión y las
estadísticas (tiempo, kbps, cuadros perdidos, CPU, fps). Tema oscuro en `Theme/Tema.xaml` (naranja Corillo `#FF6A3D`,
tipografía Outfit incluida), textos en `Strings/es.xaml` y `en.xaml`.

**Lecciones del prototipo que se respetan**: el proceso es Per-Monitor DPI Aware v2 (`app.manifest`; sin eso la
captura DXGI sale negra), `monitor_id` siempre se escoge de la lista, la captura solo arranca cuando la fuente se muestra,
lienzo 1920×1080 a 6000 kbps por defecto, y la captura de juego usa `capture_mode=window` + `anti_cheat_hook`.

## CI

`.github/workflows/streamer-pro-4.yml` (cada push a `streamer-pro-4`): pruebas → baja OBS 33.0.3 y lo recorta
(`ObsProto/medir-minimo.ps1`) → publica la app autocontenida junto a `obs\` → **prueba de humo**:
`StreamerPro4.exe --autotest` abre la app de verdad, sale en vivo con el mismo código del botón a
`rtmp://media.corillo.live/pruebas/sp4-ci-<run_id>` (clave del secreto `CORILLO_PRUEBAS_KEY`, guardada con DPAPI como en
la PC), transmite 45 s, exige bytes > 0, 0 cuadros perdidos, vista previa creada y medidores moviéndose, y guarda
capturas de la ventana, Ajustes, Créditos, Agregar fuente y Agregar música (artefacto **sp4-autotest**). También agrega
una fuente **Música** con dos tonos de 5 s generados con FFmpeg (mp3 y wav, más un .txt que se debe ignorar) y exige que
haya pasado sola a la segunda canción por `media_ended`, que su medidor se mueva y que respondan anterior/siguiente/pausa. `ffprobe` lee el canal desde
fuera mientras transmite. En el runner no hay GPU: libobs dibuja con WARP (por CPU), la pantalla virtual es de 1920×1080 y se usa x264 a 720p
con preset `superfast` (con `veryfast` la CPU llegaba al 95 % y se perdían cuadros; en la PC se usa `veryfast` o NVENC).

Opciones de línea de comandos: `--data-dir DIR`, `--obs DIR`, y para la prueba `--autotest --server URL --name CANAL
--seconds N --video ARCHIVO --music CARPETA --out DIR --x264-preset P`.

## Lo que falta (primera versión)

- Cada escena tiene sus propias fuentes (no se comparten entre escenas).
- No se puede mover ni recortar una fuente en la vista previa: se ajusta sola al lienzo.
- Captura de juego y NVENC no se han probado todavía en la PC real (el runner no tiene GPU).
- El cambio de idioma (español/inglés) no se ha probado a fondo: los textos que arma el código en el momento pueden quedarse en el idioma anterior hasta que se actualicen.
- No graba a disco todavía.
