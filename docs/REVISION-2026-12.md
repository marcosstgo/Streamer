# Revisión de estabilidad — diciembre 2026

Tres revisiones de solo lectura (17-dic-2026) sobre la rama `marca-corillo`: (A) Carpeta / Archivo / En línea,
(B) recuperación / Highlights / Captura, (C) programado / ajustes / actualización. Sin repetidos, por gravedad.
Los marcados ✔ se verificaron leyendo el código otra vez. Cada arreglo lleva su prueba (unitaria o de integración
con un servidor RTMP local en CI) antes de marcarlo hecho.

## Estado — fase 1 (17-dic-2026, rama `marca-corillo`)

Arreglados, cada uno con su prueba (unitaria en `Streamer.Tests`, de integración en `Streamer.IntegrationTests`
contra un MediaMTX local en `integracion.yml`, y los casos principales también contra el canal de pruebas de
Corillo en `corillo.yml`):

| # | Prueba |
|---|--------|
| A1, A4, A5, M19, A6 | integración: reinicio del servidor a mitad de clip, clip corrupto en medio, primer clip sin audio, clip borrado, validación; unitarias `SupplierArgsTests` |
| A2, A7, A8 | `ProgressWatchdogTests`, `ReconnectPolicyTests`; integración: fuente que se congela |
| A3 | `UnobservedTaskPolicyTests` |
| A9 | `FfmpegErrorsTests` |
| A10, A11 | `ScheduledStartTests` |
| A12, A13 | `UpdatePackageTests` (+ `create-release.yml` publica `Streamer.Pro.exe.sha256`) |
| A14 | `HighlightRepeatGuardTests` |
| M1, M2 | `SessionGateTests` |

Encontrados por las pruebas de integración y arreglados también:
- **FFmpeg 9** (el build actual de gyan.dev, el que baja la app) rechaza `-thread_queue_size` antes de una entrada:
  el streamer de Carpeta y Highlights moría al arrancar.
- **Thread pool sin hilos**: relay y lectores de stderr usaban un hilo del pool cada uno; con varios FFmpeg el stream
  se quedaba quieto 20–45 s. Ahora tienen hilos propios.

El motor de Carpeta está en `Streamer/Engine/FolderEngine.cs` y En línea / Archivo / Captura en
`Streamer/Engine/SingleSourceSession.cs`; `MainWindow` solo pinta la interfaz. Lo que queda (Medias y Bajas sin
marcar) es fase 2.

## Alta — cortan el stream, lo cuelgan o dejan la app rota

| # | Qué | Dónde | Caso |
|---|-----|-------|------|
| A1 ✔ | Carpeta/Highlights: si muere el streamer a mitad de un clip, todo se cuelga (el relay sale, el supplier se bloquea con la tubería llena y nadie espera al streamer) | `HlRelayAsync`, bucle de Carpeta y Highlights | corte de red de segundos, el servidor bota al publicador, o el watchdog mata al streamer |
| A2 ✔ | Watchdog casi nunca reinicia: `_lastProgressUtc` se refresca con `speed=`/`fps=` aunque `frame=` no suba | `ParseFFmpegProgress`, timer del watchdog | fuente que deja de mandar sin cerrar, RTMP trabado |
| A3 ✔ | `UnobservedTaskException` llama a `PerformShutdownCleanup()` y apaga la transmisión activa | `App.xaml.cs` | cualquier Task que falle sin observar (ExitCode tras Kill, HasExited tras Dispose, EnumerateFiles de carpeta desconectada) |
| A4 | Un clip que falla tumba la sesión (reintenta el mismo clip con esperas de hasta 30 s y al 6.º fallo termina); archivo borrado igual | bucle de Carpeta | clip corrupto o borrado de la cola |
| A5 | Carpeta: excepción no-cancelación salta la limpieza (sin `finally`): streamer vivo, estado «transmitiendo» | catch de Carpeta | USB/red desconectada, carpeta renombrada |
| A6 | Primer clip sin audio → toda la sesión muda; clip sin audio en medio → posible congelada; códecs no copiables a MPEG-TS (VP9, ProRes, PCM, Vorbis) | supplier `-c copy`, validación ffprobe | grabación sin micrófono, `.webm` |
| A7 | En línea / Archivo: no se reinicia el estado del watchdog por reconexión; desde el reintento 4 el watchdog mata al FFmpeg nuevo | `ExecuteFFmpegAsync` | caída de red de ~30 s |
| A8 | Contadores de reintento no vuelven a 0 tras reconectar bien: 5 caídas en toda la sesión la terminan (Captura: cada ACCESS_LOST gasta uno) | En línea, Archivo, Captura | sesiones largas, juegos en pantalla completa |
| A9 | MessageBox modal dentro del camino de reconexión: el stream queda abajo hasta que alguien le dé OK | `ExecuteFFmpegAsync` | 5XX/404, «I/O error» (texto de Windows no está en la lista) |
| A10 ✔ | Start a mano con un programado pendiente: `ConfigureAwait(false)` en handler de UI → error de hilo, no transmite y borra el programado | `StartStream_Click` | programado activo + clic en Iniciar |
| A11 ✔ | Si a la hora del programado ya se transmite, queda pendiente y sale al terminar; no se puede cancelar en vivo | `ScheduledStart.ShouldTrigger`, botón Cancelar | en vivo a mano a la hora programada |
| A12 | Actualización: .bat en UTF-8 sin BOM (rutas con acento/ñ se rompen) y `:retry` sin fin con la app ya cerrada | `UpdateWindow.xaml.cs` | usuario «José» |
| A13 | Actualización baja y ejecuta el .exe sin verificar tamaño ni hash | `UpdateWindow`, `CheckForUpdates` | asset equivocado o cuenta comprometida |
| A14 | Highlights: último clip ilegible → bucle de repetición sin pausa (varios FFmpeg por segundo) | repetición `-stream_loop -1` | clip corrupto o leído a medio escribir |

## Media

| # | Qué | Caso |
|---|-----|------|
| M1 | Doble clic en Iniciar → dos sesiones a la misma clave (CTS leído después del `await`) | Carpeta con muchos clips, Captura |
| M2 | Stop+Start rápido: el `finally` de la sesión vieja apaga timer/watchdog/UI de la nueva | sin número de sesión |
| M3 | En línea: fin normal (exit 0) sin Loop se repite 5 veces; con Loop reintenta al instante sin fin; sin `-reconnect`/`-rw_timeout` en http | fuentes en línea |
| M4 | Archivo con Loop corta el RTMP en cada vuelta (usar `-stream_loop -1` o el pipeline persistente) | espectadores ven un corte |
| M5 | ffprobe sin límite de paralelismo ni timeout, y revalida todo en cada vuelta de Loop (congelada visible) | carpetas grandes, disco de red |
| M6 | Modo espera sin Loop repite todo para siempre | Loop apagado + espera |
| M7 | Programado: preflight y diálogos en el disparo (app en bandeja, nadie los ve), sin ventana de gracia tras suspensión | pregrabado desatendido |
| M8 | `config.json`/`prefs.json`/favoritos sin escritura atómica ni serializada | apagón al guardar, guardados simultáneos |
| M9 | La mayoría de los ajustes no se guardan al cambiarlos ni al cerrar | cerrar y abrir |
| M10 | Favorito con clave de otra PC/usuario → usa el texto cifrado como clave | favorito copiado |
| M11 | Seleccionar un favorito (para borrarlo) lo aplica | borrar favoritos |
| M12 | Ventana de actualización: no se puede cancelar, sin timeout de lectura, al terminar cierra la app aunque se transmita | |
| M13 | Descarga de FFmpeg sin SHA-256, extracción directa sobre `ffmpeg.exe` (truncado = atascado) | corte en la descarga |
| M14 | Sin timeout de arranque: fuente que acepta y no manda → «Conectando» para siempre; `CheckCaptureSupportAsync` sin límite | |
| M15 | Highlights: archivo «estable» con `FileShare.ReadWrite` aunque el grabador escribe; descarta tras 10 s; no escucha `Renamed` | NVIDIA/SteelSeries |
| M16 | Highlights: clip nuevo puede quedar en cola mientras se repite el anterior (carrera fuera de `queueLock`) | |
| M17 | Captura con x264: yuv444p (muchos reproductores no lo ven) y sin `-g` (keyframe cada ~8 s) | captura sin GPU |
| M18 | Codificador de GPU que falla en vivo no cae a libx264 | driver reiniciado, sin sesiones nvenc |
| M19 | Dos relays pueden escribir a la vez en el stdin del streamer (MPEG-TS corrupto en el cambio de clip) | CPU débil |

## Baja

Stop hace `Dispose` del proceso que otra tarea usa y bloquea la UI 2 s · el log no rota nunca · Captura ignora la
duración máxima · FileSystemWatcher sin manejador de `Error` ni subcarpetas (NVIDIA usa `Videos\NVIDIA\<Juego>\`) ·
arranque de Highlights fuera del `try` · avalancha de stderr puede frenar el watchdog · `DetectHwEncoderAsync` deja
ffmpeg huérfano al agotar el tiempo · programado vencido se descarta sin aviso · clave ilegible se pierde sin aviso
· `prefs.json` corrupto se pisa · favoritos con el mismo nombre se pisan · fecha del programado según la cultura
· duración máxima > 49 días falla en silencio · Aleatorio puede repetir el clip en el cambio de vuelta · orden sin
Aleatorio no es natural · procesos y registros de cancelación sin liberar.

## Revisado y bien

Escapado de argumentos (ArgumentList) · timestamps entre clips (MPEG-TS + `aresample=async=1` + `-fps_mode cfr`) ·
normalización de resolución/fps/audio entre clips · barajado · Loop relee la carpeta · duración máxima en Carpeta,
Archivo y En línea · Job object KILL_ON_JOB_CLOSE (En línea, Archivo, Captura) · buffers circulares de stderr e
historial · sin disparo doble del programado · arranque con prefs corrupto · comparación de versiones · rutas con
espacios en el .bat · el watchdog no da falsos positivos en el arranque.
