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

Datos y registro: `%APPDATA%\StreamerPro4\` (`ajustes.json`, `escenas.json`, `sp4.log`). Los deslizadores (volumen, bajar al hablar, estilo) dejan **una sola línea** en `sp4.log` con el valor final, medio segundo después de soltarlos.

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

**Nunca toca sola** (beta 4): al abrir la app la canción queda escogida y en pausa (la fuente se crea sin archivo, no lee
nada) hasta que se le da ▶. Debajo de los botones está **Empezar a tocar al salir en vivo** (apagado de fábrica): si se
prende, la música empieza al salir en vivo y se pausa al terminar. Se guarda por fuente (`play_on_live` en `escenas.json`).

**La música que suena en una transmisión tiene que tener licencia para usarse en vivo** (si no, la plataforma puede
silenciar o bajar el video, o reclamar derechos).

## Mezcla de audio

- **Niveles de fábrica (solo fuentes nuevas; lo guardado no se toca):** micrófono 0 dB; audio del sistema (juego, apps)
  y música −12 dB; video o archivo −6 dB. Los dispositivos de **SteelSeries Sonar** (nombre con «Sonar») entran a 0 dB,
  porque Sonar ya pone sus niveles. El deslizador se mueve igual que siempre.
- **Quitar ruido** (interruptor en cada micrófono): filtro `noise_suppress_filter_v2` de OBS con RNNoise. Apagado de
  fábrica: nunca se prende solo (Sonar ya trae ClearCast).
- **Bajar el audio cuando hablo** (interruptor arriba del mezclador, apagado de fábrica): un `compressor_filter` de OBS
  con sidechain en el micrófono escogido (el primero si no se escoge). En ⚙: el micrófono, **Cuánto baja** (6–20 dB,
  15 de fábrica), **Qué tan rápido vuelve** (0.1–1.5 s, 0.4 de fábrica), **Sensibilidad del micrófono** y
  **Qué baja cuando hablas**. Compresión 10:1, ataque 10 ms. Todo cambia en vivo.
  - **Qué baja cuando hablas**: un interruptor por canal (audio del sistema, música, videos; los videos con el nombre de
    su escena). Desmarcado = a ese canal se le quita el compresor. Se guarda en cada fuente (`Duck`); falta = sí, como antes.
  - **Sensibilidad del micrófono** (`VoiceDb`, −35 a −10 dB, −15 de fábrica): el nivel de tu voz normal. El umbral sale
    de ahí: umbral = voz − baja/0.9 (−15 y 15 dB → −31.7 dB, igual que antes). Con un micrófono bajito (p. ej. por Sonar)
    la referencia de −15 queda alta y casi no baja: para eso está **Calibrar** («Habla normal 5 segundos»), que lee el
    medidor del micrófono (pico de cada bloque de ~23 ms, sin el volumen del canal: lo que ve el compresor), toma la
    mediana de los ratos con voz y la pone como sensibilidad («Tu voz: −24 dB»).
  - Con el panel abierto se ve el micrófono en vivo con una rayita en el umbral y «bajando» cuando pasa. Cerrado no se calcula.
- Se guarda en `escenas.json` (`Ducking`, `NoiseSuppression` y `Duck` de cada fuente); escenas viejas abren con todo
  apagado y, si lo prenden, bajan lo mismo que antes.
- El autotest (`--audio CARPETA`) lo mide transmitiendo: ruido blanco con y sin RNNoise; un «juego» que baja cuando
  suena la «voz» (apagado, 15 dB, 8 dB y apagado otra vez); el video desmarcado en «Qué baja» no baja mientras el juego
  sí; y una voz bajita (−25 dBFS) que sin calibrar baja poco y calibrada baja lo escogido (± 2 dB).

## Imagen

«Agregar fuente → Imagen» (PNG, JPG, GIF, BMP o WebP; `image_source` de OBS, con transparencia). Un PNG transparente de
1920×1080 sirve de capa encima de todo (marco, logo). Se ajusta al lienzo como las demás fuentes y se puede mover y
cambiar de tamaño en la vista previa (ver abajo). El autotest pone un PNG transparente con un cuadro naranja encima del video y lee los píxeles de la
vista previa: el centro tiene que salir naranja y los lados mostrar el video.

## Plataformas

En Ajustes se escoge **Corillo** (canal y clave, como siempre), **Twitch** (`rtmp://live.twitch.tv/app`, escoge solo el
servidor más cercano), **YouTube** (`rtmp://a.rtmp.youtube.com/live2`), **Kick** (RTMPS; se pega el servidor del panel de
Kick, viene lleno con `rtmps://fa723fc1b171.global-contribute.live-video.net:443/app`), **Facebook**
(`rtmps://live-api-s.facebook.com:443/rtmp/`, solo RTMPS) o **Personalizado** (el servidor que escribas). Cada una muestra
un consejo de bitrate (Twitch 6000, YouTube 9000, Kick 8000, Facebook 6000, Corillo 6000 kbps); no se impone.
El `rtmp_output` del OBS 33 oficial de Windows habla RTMPS (el autotest lo comprueba con `obs_is_output_protocol_registered`).
Ajustes viejos sin `Platform`: corillo.live → Corillo; otro servidor → Personalizado (sale igual que antes). La clave sigue
cifrada con DPAPI y es **una por plataforma** (beta 4, `ProtectedKeys` en `ajustes.json`): la de Corillo se queda en
Corillo, la de Twitch en Twitch. Al cambiar de plataforma, Ajustes dice si esa ya tiene clave («Falta la clave de
Twitch…»), y salir en vivo sin clave para esa plataforma no sale ni manda la de otra: avisa «Falta la clave de Twitch».
Unos ajustes viejos con una sola clave la pasan a la plataforma que estaba escogida (pruebas en `PlatformKeyTests`).

## Mover y cambiar el tamaño

Clic en una fuente en la vista previa (o en la lista) la escoge; arrastrarla la mueve; las esquinas cambian el tamaño
sin deformar (con **Shift**, libre). Se pega a los bordes y al centro del lienzo (8 px de pantalla) y dibuja la guía del
centro. Los tiradores (contorno naranja y cuatro círculos) se ven cuando el ratón está en la vista previa y se dibujan con
libobs dentro de la misma ventana de la vista previa (WPF no puede pintar encima de D3D), así que van a la par con la
imagen y **nunca salen en la transmisión**. En la barra de la vista previa: plantillas de un clic (cuatro esquinas al 25 %
del ancho con margen, y **Pantalla completa**) y **Centrar**.

Se guarda en `escenas.json` como `Transform` (caja en fracciones del lienzo: sigue en su sitio si se cambia de 1080p a
720p). Sin `Transform` la fuente va a pantalla completa como siempre (`FitToCanvas`, sin pasos de más), así que las
escenas viejas abren igual. Por dentro cada fuente movida usa una caja de OBS (`bounds` con `SCALE_INNER`, o `STRETCH`
si es libre) en vez de escala fija: una cámara arranca en 0×0 y luego da 1280×720, y con caja queda igual en pantalla.
Al arrastrar, la interfaz no espera al motor: un solo cambio en vuelo y el último gana; se guarda al soltar.
No hay recorte (crop) todavía.

## Cámara

**+ Agregar fuente → Cámara** (`dshow_input` de `win-dshow`, que ahora va en el paquete; el CI falla si falta).
Se escoge la cámara y la resolución (de fábrica la que la cámara prefiera; si se escoge una, 30 o 60 fps). La cámara se
suelta cuando no se ve (`deactivate_when_not_showing`): otra escena, ojo apagado o quitarla. El audio que traiga la
cámara no entra a la mezcla (el micrófono va por **Micrófono**). Una cámara nueva llega **abajo a la derecha, redondeada
y con sombra, sin borde**; todo se cambia con un clic.

**Estilo** (botón en la barra de la vista previa, sirve para cualquier fuente de imagen): estilos de un clic **Limpia**,
**Redondeada**, **Círculo** y **Con borde** (naranja Corillo `#FF5A1F`), y para afinar: forma (cuadrada, redondeada,
círculo), esquinas, sombra y su suavidad, borde, grosor y color. Todo se ve al momento en la vista previa y en vivo; los
deslizadores guardan medio segundo después de soltarlos. Se guarda en `escenas.json` como `Style`.

Cómo está hecho: un **filtro propio** (`sp4_estilo`) que la app registra en libobs (`obs_register_source_s` con la
`obs_source_info` de OBS 33.0.3 campo por campo, callbacks `UnmanagedCallersOnly`). Dibuja en **un solo paso** de la
tarjeta (`StreamerPro4.Obs/ObsStyleFilter.cs`): la distancia a un rectángulo redondeado (SDF) da la forma con un filo
suavizado de exactamente un píxel de pantalla a cualquier tamaño, el borde sigue la misma forma por dentro, y la sombra
es una gaussiana de verdad (erf sobre la distancia, corrida hacia abajo) en un margen alrededor. Si la cámara se achica
mucho (1080p al 25 %) toma 4 muestras por píxel para que no titile. Sale con alfa premultiplicado. Se escogió así y no
con máscaras PNG (`mask_filter`): una máscara necesita un PNG por tamaño, el filo se escalona al achicarla, el borde y la
sombra necesitarían más fuentes agrupadas y no siguen la forma. **Limpia = sin filtro**: no cuesta nada.
Para gastar poco: el margen alrededor sale de la sombra (sin sombra, 2 px), la cámara solo se lee dentro de la forma y la
sombra solo se calcula donde la cámara no tapa.

**Costo medido** (CI, 1280×720 a 30 fps transmitiendo con x264 superfast): el runner **no tiene tarjeta**, libobs dibuja
con WARP (el CPU hace de tarjeta) y el CPU ya va al 75–97 % con x264, así que los números son el peor caso y varían
mucho de un runner a otro. Mediana de 3 rondas alternadas, tiempo de cuadro de libobs: «Limpia» 55 ms, redondeada con
sombra 69 ms, solo la forma 71 ms (run 50458561866); en otro runner 35 contra 42 ms (run 50457973375). Que «solo la
forma» cueste igual que con sombra dice que en WARP lo caro es el paso por una textura aparte, no la sombra. En una
tarjeta de verdad es un dibujo más de un rectángulo de ~400×260 px: se espera despreciable, **falta medirlo en la PC**.
En todas las corridas: 0 cuadros perdidos al transmitir, y con «Limpia» el filtro no se dibuja ni una vez.

## Videos: leer con la tarjeta

## Videos: leer con la tarjeta

Cada video de una escena tiene en su tarjeta del mezclador **Leer con la tarjeta** («Usar la tarjeta para leer el video»,
`hw_decode` de la fuente de FFmpeg). Apagado de fábrica; un video **nuevo** de más de 1920×1080 se prende solo cuando
FFmpeg dice su tamaño (y lo avisa en Actividad). Los videos guardados no se tocan. Si la tarjeta no puede, OBS lee con el
CPU: `shared/media-playback/decode.c` de OBS 33.0.3 solo usa la tarjeta si `av_hwdevice_ctx_create` funciona, y si FFmpeg
entrega cuadros normales los usa tal cual. La Música no cambia (siempre con el CPU).

## Vista previa

El ojo junto a los fps apaga la vista previa (como «Disable preview» de OBS: `obs_display_set_enabled`), con el aviso
«Vista previa apagada para ahorrar recursos · el stream sigue igual» y un botón para prenderla. Se guarda en ajustes
(`PreviewEnabled`, prendida de fábrica). Con la ventana minimizada tampoco se dibuja.

Por dentro no usa VLC: es una sola `ffmpeg_source` con `looping=false`. Cuando termina una canción libobs emite
`media_ended` (desde el hilo de FFmpeg); el aviso solo se pasa al hilo de la interfaz y desde ahí se cambia `local_file`
con `obs_source_update`, que reinicia la fuente con el archivo nuevo (no se llama a libobs dentro del aviso: cambiar el
archivo destruye ese hilo y se trancaría). Un vigilante salta un archivo que nunca arrancó.

## Vertical (9:16)

Arriba de la vista previa, **Formato: Horizontal | Horizontal + Vertical | Vertical** (de fábrica Horizontal; se cambia
sin estar en vivo y se guarda en `ajustes.json` como `Format`). Con los dos, las vistas previas van lado a lado a la
misma altura (el vertical ≈ un tercio del ancho; si la ventana es estrecha, pestañas). Cada una tiene su etiqueta
(«Horizontal · Corillo», «Vertical · …») y su punto EN VIVO. Un clic en una vista previa la hace el **lienzo activo**
(borde naranja suave): Agregar fuente, las plantillas, Estilo, Centrar y los tiradores van a ese lienzo. El ojo de la
lista apaga la fuente en los dos; en el vertical hay además un ojo propio en la barra.

**Plantillas verticales** (con dibujito): Cámara arriba ⅓ + juego abajo ⅔ (de fábrica), Juego arriba + cámara abajo,
Mitad y mitad, Juego completo + cámara flotante (círculo con borde Corillo) y Solo el juego. El juego **llena** su franja
recortando (`obs_sceneitem_set_crop`), centrado de fábrica; arrastrarlo escoge qué parte se ve, Ctrl + arrastrar mueve
la región. El juego es lo que el público ve de fondo en el horizontal (la más grande, la de más arriba en la lista);
lo grande que no es ni cámara ni juego (otro video, una capa de pantalla completa) empieza escondido en el vertical, los
logos chicos quedan en su sitio proporcional. Cada escena guarda su vertical en `escenas.json` (`Vertical`: plantilla,
sitio, recorte y estilo por fuente); se arma con la plantilla la primera vez, y cambiar de formato nunca lo borra.

**Cómo está hecho**: un **segundo lienzo de libobs** (`obs_canvas_create_private`, API de canvas de OBS 33) de
1080×1920 con su propia mezcla de video, sus escenas (`obs_canvas_scene_create`) y su textura para la vista previa
(`obs_render_canvas_texture`). Se escogió así y no con una escena gigante recortada o un segundo `obs_reset_video`
porque libobs solo tiene un lienzo principal: el canvas da otro tamaño y otro codificador sin tocar el horizontal, y
**solo existe si el formato lo pide** (en Horizontal no hay lienzo, ni escenas, ni codificador: costo cero, lo verifica
el autotest). Cada fuente entra al vertical como un **espejo** (`sp4_espejo`, fuente propia que dibuja la original con
`obs_source_video_render` y la reporta como activa): la captura es **una sola**, pero el vertical tiene su propio sitio,
recorte y estilo (el estilo del horizontal no se hereda; el del vertical es otro `sp4_estilo` sobre el espejo). En
«Horizontal + Vertical» el audio lo mezcla solo el lienzo principal (si no, saldría doble) y cada salida tiene su AAC; en
«Vertical» lo mezcla el lienzo vertical y el principal no tiene programa ni codificador.

**Salida**: H.264 1080×1920 CBR (4500 kbps de fábrica), sin cuadros B, clave cada 2 s, AAC 48 kHz 160 kbps; NVENC si
hay, si no x264. SALIR EN VIVO arranca las dos y TERMINAR para las dos; si el vertical se cae, el horizontal sigue y el
panel Transmisión ofrece **Reintentar** (cada salida con su estado, kbps y perdidos). Reconexión con los mismos ajustes.

**Ajustes → Vertical**: un destino a la vez. **Corillo** automático (`…/live/<canal>_v` con la misma clave; en el CI
`pruebas/<nombre>_v`), **TikTok** (servidor y clave se pegan en cada transmisión porque cambian; se recuerdan los
últimos), **YouTube** (`rtmp://a.rtmp.youtube.com/live2` + su clave), **Instagram/Facebook**
(`rtmps://live-api-s.facebook.com:443/rtmp/` + clave) y **Personalizado**. Cada clave va cifrada con DPAPI aparte
(`vertical-<destino>`) y nunca sale en el registro. «Solo grabar en disco» queda para más adelante (la app aún no graba).

**Medido en el CI** (run 50464504099; runner sin tarjeta: libobs dibuja con WARP en el CPU y los dos codificadores son
x264 superfast, así que es el peor caso): solo horizontal en vivo, cuadro de libobs **29.6 ms**; con los dos lienzos sin
transmitir **73 ms**; los dos en vivo **105 ms**, CPU 92 %, 1346 de 1998 cuadros con retraso en el dibujo, pero **0
cuadros saltados y 0 perdidos** en las dos salidas (horizontal 3341 kbps, vertical 5003 kbps; ffprobe del `_v`: H.264
Main 1080×1920 30 fps, sin cuadros B, AAC 48 kHz). Cortar solo el vertical: el horizontal siguió a 3124 kbps. «Vertical»
solo: codificadores `sp4-video-v` y `sp4-audio-v`, nada del horizontal. **Falta medir en la PC** con tarjeta y NVENC
doble (dos sesiones de NVENC), y probar TikTok de verdad.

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
la PC), transmite 150 s, exige bytes > 0, 0 cuadros perdidos, vista previa creada y medidores moviéndose, y guarda
capturas de la ventana, Ajustes (también con Twitch y Kick), Créditos, el menú Agregar fuente, Agregar juego, Agregar
música, el panel ⚙ de bajar al hablar, la vista previa apagada y la ventana a 1280×720 (artefacto **sp4-autotest**). También agrega
una fuente **Música** con dos tonos de 5 s generados con FFmpeg (mp3 y wav, más un .txt que se debe ignorar) y exige que
haya pasado sola a la segunda canción por `media_ended`, que su medidor se mueva y que respondan anterior/siguiente/pausa. `ffprobe` lee el canal desde
fuera mientras transmite. En el runner no hay GPU: libobs dibuja con WARP (por CPU), la pantalla virtual es de 1920×1080 y se usa x264 a 720p
con preset `superfast` (con `veryfast` la CPU llegaba al 95 % y se perdían cuadros; en la PC se usa `veryfast` o NVENC).

**Cámara y estilo en el CI** (el runner no tiene webcam): comprueba que `win-dshow` carga, que `dshow_input` lista
dispositivos y que una fuente Cámara se crea con su estilo de fábrica y se quita; luego un video hace de cámara por el
mismo camino y se capturan las plantillas (`31`–`34`), los estilos (`35-estilo-*`), los tiradores (`39`), el panel
Estilo (`41`) y de cerca, con los píxeles reales del lienzo ampliados (`40-cerca-*`, `44-cerca-pixeles-*`). Con un fondo
gris y una «cámara» azul lisos lee píxeles exactos del lienzo (`obs_get_main_texture` + `gs_stage_texture`): esquinas
y círculo transparentes, sombra que oscurece debajo y no lejos, píxeles intermedios en el filo (suavizado), borde naranja.
Arrastra con el mismo código del ratón (mover, agrandar sin deformar, Shift libre, pegarse al centro, clic que escoge).
Mide el tiempo de cuadro de libobs con estilo y con «Limpia», y que sin estilo el filtro no se dibuja ni una vez.
Todo en vivo: al final exige 0 cuadros perdidos. Después **`--autotest-reopen`** abre la app otra vez con los mismos datos
(sin transmitir) y exige que la cámara de prueba vuelva en el mismo sitio, con la misma caja en libobs, el mismo estilo
(círculo con borde) y el borde naranja en el lienzo (`autotest-reabrir.json`, capturas `50-*`).

Opciones de línea de comandos: `--data-dir DIR`, `--obs DIR`, y para la prueba `--autotest --server URL --name CANAL
--seconds N --video ARCHIVO --music CARPETA --out DIR --x264-preset P`; `--autotest-reopen --out DIR`.

## Lo que falta (primera versión)

- Cada escena tiene sus propias fuentes (no se comparten entre escenas).
- No se puede recortar (crop) una fuente; moverla y cambiarle el tamaño sí.
- La cámara no se ha probado con una webcam de verdad (el runner no tiene): ver «Cámara». Tampoco el costo del estilo en una tarjeta de verdad.
- El audio de la cámara sale silenciado y no tiene tarjeta en el mezclador (las webcams suelen traer un micrófono malo; el micrófono va aparte).
- «Libre» (Shift) estira la cámara; con estilo, las esquinas redondeadas se estiran con ella.
- Captura de juego y NVENC no se han probado todavía en la PC real (el runner no tiene GPU).
- El cambio de idioma (español/inglés) no se ha probado a fondo: los textos que arma el código en el momento pueden quedarse en el idioma anterior hasta que se actualicen.
- No graba a disco todavía (tampoco «Solo grabar» el vertical).
- Vertical: falta medirlo en la PC con NVENC doble y probar TikTok, YouTube e Instagram de verdad (el CI solo sale a Corillo).
