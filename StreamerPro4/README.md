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
  Arranca D3D11, audio 48 kHz estéreo y carga 9 módulos uno a uno de `obs\core\<módulo>\` (`obs_open_module` +
  `obs_init_module`; en OBS 33 `obs_load_all_modules` no hace nada). El registro de libobs va a `sp4.log`.
- `ObsSource`, `ObsScene`/`ObsSceneItem`: fuentes y escenas; cada fuente se ajusta al lienzo sin deformar (bounds
  SCALE_INNER, centrada).
- `ObsCatalog` + `PropertyItems`: monitores (salta el «[Seleccionar pantalla…]»), ventanas y dispositivos de audio
  leídos de las propiedades de libobs. El monitor principal es el que está en (0,0).
- `ObsVolMeter`: medidores con `obs_volmeter`; el callback es un puntero estático (`UnmanagedCallersOnly`) y un
  `GCHandle` mantiene vivo el objeto.
- `ObsDisplay`: la vista previa. `obs_display_create` sobre una ventana Win32 hija (`PreviewHost`, un `HwndHost`) y un
  callback de dibujo que pinta la textura principal ajustada a la ventana.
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
capturas de la ventana, Ajustes, Créditos y Agregar fuente (artefacto **sp4-autotest**). `ffprobe` lee el canal desde
fuera mientras transmite. En el runner no hay GPU: libobs dibuja con WARP (por CPU), la pantalla virtual es de 1920×1080 y se usa x264 a 720p
con preset `superfast` (con `veryfast` la CPU llegaba al 95 % y se perdían cuadros; en la PC se usa `veryfast` o NVENC).

Opciones de línea de comandos: `--data-dir DIR`, `--obs DIR`, y para la prueba `--autotest --server URL --name CANAL
--seconds N --video ARCHIVO --out DIR --x264-preset P`.

## Lo que falta (primera versión)

- Cada escena tiene sus propias fuentes (no se comparten entre escenas).
- No se puede mover ni recortar una fuente en la vista previa: se ajusta sola al lienzo.
- Captura de juego y NVENC no se han probado todavía en la PC real (el runner no tiene GPU).
- El cambio de idioma (español/inglés) no se ha probado a fondo: los textos que arma el código en el momento pueden quedarse en el idioma anterior hasta que se actualicen.
- No graba a disco todavía.
