# Streamer Pro 4

El streamer de Corillo con el **motor de OBS Studio (libobs 33.0.3)** por dentro y una interfaz nueva en WPF.
En desarrollo en la rama `streamer-pro-4`. Última beta pública: **v4.0.0-beta.19** (30-dic-2026: portada de espera con el chat en vivo de Twitch y Corillo, y barra de datos. La beta 18: la primera vez abre con el fondo animado del logo, y un informe más claro cuando algo falla. La beta 17: títulos animados, cuenta regresiva y fondos animados. La beta 15: recortar la cámara por los lados, arrastrar las escenas, colores «Streamer Pro» en la aurora y la app abre más rápido, con el logo. La beta 14: las escenas comparten la cámara y el juego, así que al cambiar de escena salen al instante, y dos arreglos de audio. La beta 13: el horizontal y el vertical ya no chocan al conectar cifrados con Corillo; la beta 12: las escenas de otra versión ya no se pierden y el plugin de Stream Deck viene incluido; de la beta 11: Replay sin transmitir ni grabar, fuentes por formato, mapa del juego en el vertical, bordes animados y anuncios en pantalla). Se actualiza sola.

## Probarlo en la PC

1. En GitHub → Actions → **Streamer Pro 4** → la corrida más reciente → artefacto **StreamerPro4-pc** → descargar.
2. Descomprimir en `C:\StreamerPro4\` (debe quedar `C:\StreamerPro4\StreamerPro4.exe` y la carpeta `C:\StreamerPro4\obs\`).
3. Abrir `StreamerPro4.exe`. No hace falta instalar .NET ni OBS: todo va en la carpeta.
4. La primera vez crea la escena **Principal** con el fondo animado de Streamer Pro (el del logo), el audio del escritorio y el micrófono.
5. **Ajustes** (engranaje arriba a la derecha): servidor `rtmps://media.corillo.live:1936/live` (fijo; la clave va cifrada), canal y clave.
   La clave se guarda cifrada con DPAPI (solo tu usuario de Windows la puede leer) y nunca sale en el registro.
6. **SALIR EN VIVO**.

Datos y registro: `%APPDATA%\StreamerPro4\` (`ajustes.json`, `escenas.json`, `sp4.log`). Los deslizadores (volumen, bajar al hablar, estilo) dejan **una sola línea** en `sp4.log` con el valor final, medio segundo después de soltarlos.

## Actualizaciones

Al abrir, la app busca en segundo plano (unos segundos después de arrancar el motor, con 8 s de límite y callada si no
hay red) la versión más nueva en `api.github.com/repos/marcosstgo/Streamer/releases`: la más alta que no sea borrador,
con etiqueta `v4…` y el asset `StreamerPro4-<versión>-win-x64.zip` (las betas también; la 3.x lee `releases/latest`, que
no ve los prerelease). Compara con semver completo (`4.0.0-beta.10` > `beta.9`; `4.0.0` > cualquier beta).
También está **Buscar actualizaciones** en Créditos.

**Copias de PRUEBA.** Todo build que no sale de una etiqueta `v4*` (el CI de las ramas, `workflow_dispatch`, uno local)
lleva la versión `4.0.0-beta.19.prueba.<corrida>+<commit>` y enseña en naranja, arriba y en Créditos, «PRUEBA · rama X ·
commit» (también en el título de la ventana). En el comparador va después de la beta publicada y antes de la siguiente:
al salir `beta.8` se le ofrece la actualización (`UpdateTests.Test_builds_sit_between_the_published_beta_and_the_next`).
No se usa `beta.8-prueba`: en semver «8-prueba» es texto y quedaría por encima de `beta.8`. Las etiquetas no cambian.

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

## Lista de videos

**+ Agregar fuente → Video o archivo** pregunta **Un archivo** (como siempre: un video en bucle) o **Una carpeta
(lista)**: toca los videos de la carpeta uno tras otro (mp4, mkv, mov, webm, flv, ts, m4v y avi; lo demás se ignora).
Opciones: orden **Por nombre** o **Al azar**, **Repetir la lista** (prendido de fábrica) y **Entre videos**: **Cambio rápido**
(de fábrica) o **1 segundo en negro**.

- Es la misma `ffmpeg_source` de siempre (sin VLC ni otro plugin): al llegar `media_ended` se cambia `local_file`, igual
  que en «Música» (el mismo `MusicPlayer`). La fuente y su elemento de escena son los mismos, así que la **posición,
  tamaño, estilo y color no cambian** al pasar de un video a otro (un video de otro tamaño cabe en la misma caja).
- **Cambio rápido** (antes «Sin pausa»): el siguiente entra en cuanto termina el anterior, pero **puede verse un instante
  de negro**: con `clear_on_media_end` y `looping` apagados, `ffmpeg_source_start` borra la imagen al abrir el archivo
  nuevo (`obs_source_output_video(s->source, NULL)`, obs-ffmpeg-source.c L327–330 de OBS 33.0.3), así que el último
  cuadro no tapa el cambio. Quitar ese hueco pediría una segunda fuente que precargue el siguiente (duplicaría la
  decodificación); por ahora no se promete. **Con pausa**: la fuente se limpia al terminar y el
  siguiente entra a los 1000 ms.
- **Leer con la tarjeta** se decide solo por cada video (más de 1920×1080 → tarjeta), cuando FFmpeg dice su tamaño. Si
  se cambia a mano en la tarjeta, se queda así para toda la lista (`hw_decode_manual`).
- La tarjeta del mezclador trae lo mismo que Música: el video que suena, «n / total», ⏮ ⏯ ⏭, **Empezar la lista al salir
  en vivo** (apagado de fábrica) y 🎧. **Nunca toca sola**: al abrir la app queda escogido el último video, en pausa y
  sin leer nada, hasta ▶.
- En `escenas.json`: `playlist`, `folder`, `shuffle`, `repeat`, `gap_ms`, `track` / `track_file` (el video actual) y
  `play_on_live`, en la fuente.
- El autotest (`--video-list`, tres videos de 3 s, el segundo de 640×360) lo agrega en una escena aparte con la caja en
  una esquina: abre en pausa, pasa solo al segundo, ⏭ ⏭ da la vuelta, ⏮ vuelve, del último pasa solo al primero, la caja
  no cambia con el video chico y al reabrir vuelve en pausa en el mismo video. Captura `14-lista-videos.png`.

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

## Escuchar 🎧 (monitoreo)

Para oír tú mismo, al momento y a la par con la vista previa, un video o la música que suena en Streamer Pro (p. ej.
para comentar un recap en vivo; corillo.live tiene retraso).

- **🎧 en cada tarjeta del mezclador**, junto al silencio: «Escuchar en tus audífonos (no cambia lo que sale al
  stream)». Por dentro es `obs_source_set_monitoring_enabled` (lo mismo que el viejo
  `OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT`; desde la beta 7 ya no se usa `obs_source_set/get_monitoring_type`, que en
  libobs 33 está obsoleta y llenaba el registro con «… is deprecated» cada vez que se tocaba 🎧). **Apagado de fábrica en todo** (para que no haga eco); se guarda por fuente (`Monitor` en
  `escenas.json`; falta = apagado).
- A un video o una música nuevos les sale **una sola vez** el consejo «¿Quieres escucharlo? Toca 🎧» (no lo prende;
  un clic lo cierra). Queda anotado en `ajustes.json` (`MonitorHintShown`).
- **Audio del escritorio** con 🎧: avisa «Esto puede hacer eco: tu escritorio ya se escucha», pero se deja.
- **Ajustes → Audio → Escuchar por**: el aparato donde suena (`obs_set_audio_monitoring_device`), con
  «Predeterminado de Windows» primero y los aparatos de `obs_enum_audio_monitoring_devices` con su nombre completo
  (los canales de Sonar salen como «SteelSeries Sonar - Media», «… - Gaming», etc.). Se guarda en `ajustes.json`
  (`MonitorDeviceId` y `MonitorDeviceName`); si el aparato guardado no está conectado sigue en la lista con su nombre.
  Sin aparatos (una PC sin sonido) la lista trae solo el predeterminado y lo dice.
- **Volumen al escuchar = el deslizador de la fuente** (así lo hace OBS), y el silencio también la calla. libobs no
  tiene un volumen global de monitoreo, así que no hay deslizador aparte.
- **Sincronía:** el monitoreo de OBS en Windows cuadra el audio de un video (`ffmpeg_source`) con el cuadro que se está
  mostrando (si se adelanta lo aguanta, si se atrasa bota audio; margen de 75 ms) y le suma el retraso de la fuente. No se
  agrega ningún búfer ni se cambia el búfer de audio de libobs: lo que sale a la transmisión queda igual.
- El autotest lo prueba en vivo: nada prendido de fábrica; el video y el juego quedan en tipo 2 al prenderlos y 0 al
  apagarlos; el nivel que sale no cambia (±1 dB); el escritorio avisa del eco; la lista de aparatos responde (en el
  runner puede venir vacía); «Escuchar por» se guarda y libobs lo usa; y al reabrir el video vuelve con 🎧.
  Capturas `12-escuchar-mezclador.png` y `13-ajustes-escuchar-por.png`.

## Pantalla y juego: método de captura (sin publicar)

- **Pantalla (Monitor)**: el ⚙ de la fuente tiene **Método de captura: Automático / DXGI / WGC** (`method` en
  `escenas.json`: `dxgi` o `wgc`; sin la clave = Automático, así cargan las escenas viejas). **Automático** pregunta a
  DXGI (`IDXGIOutput6::GetDesc1`) si esa pantalla está en HDR (`DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020`): en HDR usa
  WGC (`method = 2` de `monitor_capture`, OBS 33: 0 automático, 1 DXGI, 2 WGC), con cualquier tarjeta, porque DXGI con
  HDR puede dar la vista negra sin error; en SDR deja el automático de OBS (casi siempre DXGI), como antes. Solo se
  pregunta al crear la fuente o cambiarle el método. `sp4.log` dice cuál quedó y por qué:
  `Monitor «Pantalla»: captura WGC (method=2; automático: la pantalla está en HDR (10 bits, tarjeta AMD)…)`.
- **Juego**: si un juego no deja que lo enganchen (anti-trampas; libobs repite «hook not loaded yet, retrying..»), a
  los ~10 s del primer «hook not loaded yet» sin enganchar sale arriba, una vez por fuente y sesión, «Este juego no deja
  que se capture como Juego… Usa una fuente Ventana.» con **Cambiar a Ventana**: pone una fuente Ventana de la misma
  ventana (o del mismo .exe) con WGC, en el mismo lugar de la lista y con la misma posición, tamaño, estilo y color
  (también en el vertical). No hay temporizador ni sondeo: se entera por las líneas de registro que libobs ya manda.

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

### Corillo por RTMPS (sin publicar)
Corillo sale por **RTMPS** de fábrica: `rtmps://media.corillo.live:1936/live`, misma clave `canal?secret=…`; así la clave no
viaja en claro. Ajustes guardados con el RTMP de siempre (`rtmp://media.corillo.live/live`, con `/` o `:1935`, o el viejo
`rtmp://corillo.live/live`) pasan solos al RTMPS (`StreamTarget.UpgradeCorillo`, en `AppSettings.Normalize` y
`Platforms.ServerFor`). Lo que se pega del panel de Corillo («rtmp://media.corillo.live/live/tea?secret=abc») se separa en
canal y clave y sale por RTMPS. Otro servidor de Corillo (`pruebas`, otro puerto) y las demás plataformas, Personalizado
incluido, no cambian.
**Respaldo:** si al arrancar libobs dice que no pudo conectar (código −2; p. ej. una red que bloquea el 1936), se
reintenta **una vez** por RTMP (1935) y se avisa arriba (no modal), en Actividad y en el registro (solo servidores, nunca la
clave). Vale para la transmisión y para el vertical de Corillo (`canal_v`). Si ya estaba en vivo, reconecta libobs como
siempre (sigue por RTMPS). El RTMPS lo hace `rtmp_output` con mbedTLS enlazado dentro de `obs-outputs.dll` del OBS
33.0.3 oficial, con los certificados raíz de Windows (Let's Encrypt). Pruebas: `CorilloRtmpsTests`; en el CI la prueba de
humo sale por RTMPS y exige que no use el respaldo, y la prueba de red bloquea el 1936 con el firewall y exige un respaldo
que llegue a EN VIVO.

## Prueba de conexión

Ajustes → Video → **Probar conexión** (con lo escrito, aunque no se haya guardado). También se sugiere antes del primer
SALIR EN VIVO del día si nunca se ha probado («Probar ahora» / «Salir en vivo igual»; una vez al día como mucho).
No publica nada en el canal del usuario:

- **Twitch**: transmite ~15 s con el lienzo y el codificador reales a la clave con `?bandwidthtest=true` (Twitch recibe
  pero no sale en vivo; siempre se fuerza `=true`).
- **Corillo y las demás**: subida HTTP en una sola conexión a `speed.cloudflare.com/__up` (~8 s, tope 60 MB) y latencia
  con 10 conexiones TCP al servidor de entrada (abre y cierra). Para Corillo hay una propuesta de ruta de prueba en
  `docs/bitrate-dinamico.md` (no se tocó el servidor).

Muestra subida estable (percentil 20), pico, latencia, variación, conexiones fallidas y cuadros perdidos, y recomienda
`estable × 0.75 (0.70 si es inestable) − audio`. **«Usar N kbps» solo llena el campo; se guarda con Guardar.** La lógica
(`ConnectionAdvisor`) tiene pruebas con conexiones estables, con picos, que van bajando, con jitter y pérdida.
Todo el detalle, el estudio del bitrate dinámico de libobs y las mediciones: [`docs/bitrate-dinamico.md`](docs/bitrate-dinamico.md).

**Bitrate que se ajusta solo**: el de libobs (`dyn_bitrate`) se midió en el CI con la subida limitada y **no se expone**.
No pierde cuadros, pero con 700 kbps el directo se atrasó 13.6 s, y con 1500 la cola nunca bajó de 1.2 s.
`StreamRequest.DynamicBitrate` queda solo para el CI (`--autotest --red`). Hay un diseño propio en el doc, sin implementar.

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
Se escoge la cámara, la resolución y los fps que el aparato da (ver «Cámaras y capturadoras»). La cámara se
suelta cuando no se ve (`deactivate_when_not_showing`): otra escena, ojo apagado o quitarla (salvo con «Mantener activa»).
El audio que traiga la cámara no entra a la mezcla de fábrica (el micrófono va por **Micrófono**). Una cámara nueva llega **abajo a la derecha, redondeada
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

**Colores del borde** (una fila que pasa a dos como mucho): primero los de Corillo, sacados de la web
(`public/assets/player2.css` y el logo La Ronda): **naranja Corillo `#FF5A1F`** (el primero y más grande), rojo en vivo
`#FF2D55`, naranja La Ronda `#FF6A3D`, amarillo `#FFD23F` y noche `#06143F`; después blanco, cian, rosa, verde azulado,
negro, verde, azul y morado. El último es **«+»**: un color propio con un campo de tono y saturación, brillo, el hex
(`#RRGGBB`, Enter) y **Usar**; recuerda los **últimos 3** (en `ajustes.json`, `RecentBorderColors`). Con un color propio
puesto, el «+» se llena con él.

### Acercar dentro de la forma

Para cuando sobra pared arriba de la cabeza: en **Estilo**, **Acercar** (100 % a 300 %) y **Encuadre** (un cuadrito con
la forma de la fuente: el rectángulo naranja es lo que se ve y el punto su centro; se arrastra para escoger qué parte
se ve) con **Centrar**. En la vista previa: la **rueda del ratón sobre la fuente escogida** acerca o aleja alrededor del
ratón (el punto debajo del ratón se queda quieto) y **Alt + arrastrar** mueve el encuadre (como mover una foto detrás
de un marco). Arrastrar sin Alt sigue moviendo la fuente y las esquinas siguen cambiando el tamaño. El panel lo dice:
«Rueda: acercar · Alt + arrastrar: encuadre». Se ve al momento; la rueda y el deslizador guardan medio segundo después
del último cambio. Sirve para cualquier fuente con estilo (cámara, video, imagen) y el vertical tiene el suyo.

- La forma no cambia de tamaño: adentro se ve una ventana de la fuente de (vista ÷ zoom), con su centro en el foco y
  **nunca fuera de la fuente** (el foco se queda en lo posible). La vista es la fuente entera, el cuadrado del centro en
  el círculo (a 100 % el círculo se puede correr a los lados) o la franja del vertical.
- **Con forma** (redondeada, círculo, con borde): en el **mismo paso** del filtro `sp4_estilo`, con lectura bilineal; es
  una multiplicación más por píxel (`crop_off + (px − pad) × 1/zoom`). Achicada, las 4 muestras cuentan el zoom.
- **«Limpia»**: con el **recorte (crop) del elemento** de la escena, que es gratis: sigue **sin filtro**. A 100 % no hay recorte.
- **Vertical**: su propio zoom y encuadre (no toca el horizontal). La franja que se llena recorta la ventana acercada; a
  100 % manda el punto de recorte de siempre. Cambiar de plantilla no pierde el zoom (la burbuja flotante lo hereda).
- Se guarda en el estilo de cada lienzo en `escenas.json` (`Zoom`, `FocusX`, `FocusY`); un archivo viejo abre a 100 %
  centrado. Cambiar de estilo de un clic no pierde el zoom.

**Costo medido** (CI, run 50511445344; la cámara de prueba en círculo con borde, transmitiendo con x264; WARP en el CPU,
el peor caso): cuadro a 100 % **54.6 ms**, a 160 % **52.6 ms** (−1.9 ms: ruido; mediana de 3 rondas alternadas); el
filtro se dibuja igual en los dos (139 contra 141 veces). Es el mismo paso: acercar **no cuesta**. «Limpia» acercada: 0
filtros. Falta medirlo en la PC.

## Color (LUT) para cámaras en Log

Botón **Color** en la barra de la vista previa (cualquier fuente de imagen menos «Color»). Apagado de fábrica: **sin nada
puesto no hay filtro** en la fuente (el CI lo comprueba contando los filtros de libobs).

- **LUT** (`clut_filter` de OBS, `.cube` o `.png` de 512×512) con **intensidad** de 0 a 100 % (`clut_amount`). «Quitar»
  quita el filtro. «Usar …» pone el último LUT que se escogió en cualquier fuente.
- **Ajustes rápidos** (cerrados de fábrica): exposición, contraste, temperatura y saturación con `color_filter_v2`. Solo
  se pone el filtro si alguno no está en el medio.
- **Antes / después**: un clic lo deja (sin color en todas las fuentes, no se guarda); aguantado, vuelve al soltar.
- Orden en libobs: **LUT → ajustes → estilo** (forma, sombra, borde), así la sombra y el borde no se tiñen. El vertical
  usa la misma fuente: sale con el mismo color.
- Se guarda por fuente en `escenas.json` (`Color`: `Lut`, `Amount`, `Exposure`, `Contrast`, `Temperature`,
  `Saturation`); la carpeta, los favoritos y el último LUT en `ajustes.json`. Un `escenas.json` viejo abre igual (sin color).

**Galería de LUTs**: «Incluidos» en dos grupos, **Cámara (Log → normal)** y **Looks de Corillo**, y después **Mi carpeta**
(se escoge una vez, p. ej. `D:\Luts`; salen los `.cube` y `.png` de esa carpeta **y de todas sus subcarpetas**). Lo normal
es **sin LUT**: la cámara entra en Rec.709 y el panel Color lo dice («Sin LUT (señal normal Rec.709)»); un LUT es un look
creativo o la conversión de una cámara en Log.

- **Búsqueda** en otro hilo (sale «Buscando LUTs…» y luego «330 LUTs en 60 carpetas»), tope de 2000, sin carpetas ocultas
  ni del sistema, sin seguir enlaces (junctions / symlinks que dan vueltas), y lo que no se puede leer por permisos se salta.
- **Un grupo por subcarpeta** con la ruta desde la raíz («PGS Slog3 Contemporary › Slog3») y cuántos tiene; clic lo pliega.
- **Buscar** por nombre o carpeta (cada palabra, sin mayúsculas ni acentos: «powergrade noche»).
- **Filtros por entrada**: «Todos», «Para S-Log3», «Para Rec.709», «Para V-Log», adivinados por el nombre y las carpetas
  (`slog`, `s-log3`, `sgamut` → S-Log3; `vlog`, `v-log` → V-Log; `709`, `rec 709` → Rec.709). Manda la parte más cercana
  al archivo: `PGS Slog3 Contemporary\Rec 709\X.cube` es para Rec.709; y en una misma parte lo Log gana a 709
  («Slog3 to Rec709» es para S-Log3). La galería abre en **«Para Rec.709»**, salvo que la fuente ya tenga una conversión
  de Log (el S-Log3 o V-Log incluido, o un LUT de una carpeta de Log): entonces abre en esa entrada.
- **Miniaturas de la fuente de verdad**: una sola foto chiquita de la fuente (192 px, sin color ni estilo) y el cubo se
  aplica en el CPU, sin filtros en libobs. Es **una sola lista virtual**: solo existen las filas que se ven y solo se hacen
  las miniaturas que se ven (y media pantalla alrededor), en **2 hilos de prioridad baja**; al bajar rápido, la cola se
  cambia por lo nuevo. Se guardan en `%LOCALAPPDATA%\StreamerPro4\lut-thumbs\` (PNG de unos KB, nombre = hash de ruta,
  fecha, tamaño y una huella gruesa de la foto de la fuente; más de 4000 → se borran las más viejas) y en memoria; los
  cubos leídos quedan en memoria con tope de 64 MB (un 33³ son 431 KB, un 65³ 3.3 MB).
- Un `.cube` roto sale con «No se pudo leer» y no se puede poner; los 65³ cargan (el lector de `.cube` no usa `Split`).
- Un clic lo pone (la galería se queda para probar otros), estrella de favorito arriba. Favoritos, último LUT y carpeta en
  `ajustes.json`. La carpeta se vigila (`FileSystemWatcher` con subcarpetas) **solo mientras la galería está abierta**.

**Los incluidos** (`luts\` junto al .exe, 33³, unos 0.75 MB cada uno): los genera `StreamerPro4.Core/LogCurves.cs` con
las fórmulas que publica cada fabricante (no son copias de sus .cube): curva Log → luz lineal, gama de la cámara → Rec.709
(matriz sacada de las primarias xy publicadas, blanco D65), exposición para que el **gris del 18 % quede en 0.42**, hombro
suave desde 0.5 y gamma 2.4. Los colores fuera de 709 se llevan hacia el gris en vez de recortarse, y en las sombras el
color se apaga poco a poco (ahí casi todo es ruido de color). La prueba `ColorTests` regenera los diez y exige que sean
idénticos a los del repo (`SP4_REGENERAR_LUTS=1 dotnet test` los vuelve a escribir).

| LUT | Fórmula y gama | 18 % (nivel en Log → 709) | negro | blanco 90 % | tinte máx. en la rampa |
|---|---|---|---|---|---|
| Sony S-Log3 | S-Log3 / S-Gamut3.Cine | 0.406 → 0.420 | 0.012 | 0.805 | 1.0/255 |
| Panasonic V-Log | V-Log / V-Gamut | 0.421 → 0.418 | 0.022 | 0.803 | 2.1/255 |
| Canon C-Log3 | Canon Log 3 / Cinema Gamut | 0.343 → 0.420 | 0.001 | 0.811 | 3.2/255 |
| Fujifilm F-Log | F-Log / F-Gamut (= BT.2020) | 0.463 → 0.420 | 0.012 | 0.809 | 0.5/255 |
| Nikon N-Log | N-Log / N-Gamut (= BT.2020) | 0.352 → 0.419 | 0.023 | 0.809 | 0.9/255 |
| DJI D-Log | D-Log / D-Gamut | 0.393 → 0.419 | 0.014 | 0.811 | 1.3/255 |

(«negro» = lo que sale con la tapa puesta; la rampa va de −8 a +6 pasos y siempre sube.) **D-Log M** (el de los DJI
nuevos, Mini 4 Pro, Osmo Pocket 3) **no tiene fórmula publicada**: no se incluye; quien lo use puede poner el .cube de DJI en
«Mi carpeta». Tampoco F-Log2 (Fujifilm publicó la curva, queda para después).

**Looks de Corillo** (sobre una imagen ya normal): **Cálido** (piel con vida, blancos limpios), **Frío** (azulito),
**Contraste suave** (negros y blancos más suaves) y **Noche gamer** (levanta las sombras con detalle y calma los colores
saturados y brillantes de los LED sin tocar la piel). Las pruebas miden que cada uno haga lo que dice.

**Costo medido** (CI, run 50467710259; un video de 1920×1080 a pantalla completa; el runner no tiene tarjeta y libobs
dibuja con WARP en el CPU, así que es el peor caso): cuadro sin color **11 ms**, con LUT **35 ms** (+28 ms), con LUT y
ajustes **51 ms** (+45 ms); mediana de 3 rondas alternadas. **Apagado = 0 filtros** (ni un paso de más). En una tarjeta de
verdad un LUT es una lectura de textura 3D por píxel: se espera que no se note, pero falta medirlo en la PC de Marcos.

## Cámaras y capturadoras

**+ Agregar fuente → Cámara**: la resolución y los cuadros por segundo salen de lo que **el aparato dice que da** (las
propiedades de `dshow_input`, leídas sin abrirlo: por cada resolución, sus fps y formatos). De fábrica: **la más grande
hasta 1080p, a 60 si el lienzo va a 60 o a 30 si va a 30**. Lo demás:

- **Avanzado** (cerrado): formato de video (Automático, NV12, YUY2, MJPEG), rango de color (Automático, Parcial,
  Completo), espacio de color (Automático, 709, 601) y búfer (Automático, Sí, No; «No» = menos retraso).
- **Mantener activa**: no suelta el aparato cuando no se ve (`deactivate_when_not_showing` apagado), así la imagen sale al
  instante al volver a la escena. Apagado de fábrica; si el nombre parece de capturadora (Cam Link, Elgato, AVerMedia,
  RØDE/Streamer X, «Capture», «USB Video», HDMI; las Facecam no cuentan) se sugiere con un botón.
- **Usar el audio del aparato (HDMI)**: apagado de fábrica (se silencia como antes); prendido, sale en el mezclador con
  su volumen.
- Si el aparato puede mandar **P010 (HDR de 10 bits)** sale un aviso suave: la transmisión es SDR; si se ve lavado,
  apagar el HDR en la consola o escoger NV12/YUY2.
- Una cámara que ya está: botón ⚙ (**Ajustes de captura**) en la barra de la vista previa.

**Consola / capturadora** (en + Agregar fuente): la capturadora a **pantalla completa** (sin caja ni estilo), con
«Mantener activa» y el audio del HDMI ya puestos; las capturadoras salen primero en la lista.

**Retraso del audio** en cada tarjeta del mezclador (el reloj, menos en Música): −2000 a +2000 ms de 10 en 10 (Shift: de
50 en 50), doble clic en el número = 0. Es el `sync_offset` de libobs. Con un retraso puesto la fila se queda a la vista.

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

**Plantillas verticales** (con dibujito): Cámara arriba ⅓ + juego completo 16:9 en el medio + espacio libre abajo (de
fábrica en las escenas nuevas; las guardadas no cambian), Cámara arriba ⅓ + juego abajo ⅔, Juego arriba + cámara abajo,
Mitad y mitad, Juego completo + cámara flotante (círculo con borde Corillo) y Solo el juego. El juego **llena** su franja
recortando (`obs_sceneitem_set_crop`), centrado de fábrica. El juego es lo que el público ve de fondo en el horizontal (la más grande, la de más arriba en la lista);
lo grande que no es ni cámara ni juego (otro video, una capa de pantalla completa) empieza escondido en el vertical, los
logos chicos quedan en su sitio proporcional. Cada escena guarda su vertical en `escenas.json` (`Vertical`: plantilla,
sitio, recorte y estilo por fuente); se arma con la plantilla la primera vez, y cambiar de formato nunca lo borra.

**El cuadro a mano**: arrastrar mueve el cuadro; el botón «Arrastrar mueve» lo cambia a mover la imagen de adentro (Ctrl
hace lo contrario por esa vez). Las orillas y sus tiradores lo estiran por un lado sin deformar la imagen; la línea entre
dos franjas mueve las dos (con Ctrl, solo una). «Verla entera» / «Llenar el cuadro» escoge si se recorta. Una imagen se
puede **pegar a la cámara** como marco: va siempre donde vaya ella (`VerticalItem.FrameOf`).

**Mapa del juego (recorte)**: «+ Mapa del juego» abre el juego y con un marco (rectángulo, cuadrado, vertical o círculo) se
escoge un pedazo, que queda como un recuadro aparte en el vertical. Es una fuente `Crop` de la escena (`Core/Crop.cs`):
un espejo que dibuja solo esa parte de la fuente que ya existe (`ObsMirror.CreateCrop`), sin capturar otra vez. En el
horizontal no sale; si se quita el juego, se va con él.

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
(`vertical-<destino>`) y nunca sale en el registro. Además, «No transmitir (solo grabar)»: ver *Grabar en esta PC*.

**Medido en el CI** (run 50464504099; runner sin tarjeta: libobs dibuja con WARP en el CPU y los dos codificadores son
x264 superfast, así que es el peor caso): solo horizontal en vivo, cuadro de libobs **29.6 ms**; con los dos lienzos sin
transmitir **73 ms**; los dos en vivo **105 ms**, CPU 92 %, 1346 de 1998 cuadros con retraso en el dibujo, pero **0
cuadros saltados y 0 perdidos** en las dos salidas (horizontal 3341 kbps, vertical 5003 kbps; ffprobe del `_v`: H.264
Main 1080×1920 30 fps, sin cuadros B, AAC 48 kHz). Cortar solo el vertical: el horizontal siguió a 3124 kbps. «Vertical»
solo: codificadores `sp4-video-v` y `sp4-audio-v`, nada del horizontal. **Falta medir en la PC** con tarjeta y NVENC
doble (dos sesiones de NVENC), y probar TikTok de verdad.

## Monitor de lado (ventana angosta o vertical)

Para tener el juego en el monitor principal y Streamer Pro en un segundo monitor de lado (1080×1920). Con la ventana
más angosta que 1180 DIP, o más alta que ancha, todo se apila (`MainWindow.Adaptive.cs`):

- **Arriba, la vista previa a todo el ancho** con la proporción del lienzo (16:9). En «Horizontal + Vertical» las dos
  van lado a lado y del mismo alto; en «Vertical» solo, la del vertical centrada. Nunca pasa de ~46 % del alto.
- **En medio**, si cabe todo con el mezclador entero (1080×1920 al 100 %): escenas | fuentes lado a lado y debajo el
  mezclador completo (las tarjetas pasan a menos columnas). La actividad va como tercera columna si la ventana tiene
  960 DIP o más; si no, debajo del mezclador.
- **Si no cabe** (1080×1920 al 125 o 150 %, media pantalla 1080×960, o «Vertical» solo, que usa más alto): pestañas
  **Mezclador | Escenas y fuentes** (| Actividad, si es angosta) y la que se ve usa todo el alto. El medio ya no se
  desliza entero; si al mezclador le faltan filas, se desliza solo él y empieza en su primera fila. Se escoge sola
  según el alto que hay, y sin relojes: se decide cuando cambia el tamaño.
- **Abajo, fija, la transmisión**: destino | SALIR EN VIVO, y los cuatro datos con la gráfica.
- Menos de 1000 DIP: la barra de la fuente escogida (plantillas, centrar, estilo, color) baja a su propia fila en la
  vista previa. Menos de 980: la plataforma y el lienzo salen solo en la tarjeta de transmisión (no en el título).

Son los mismos controles reacomodados: al volver a ancha se repone exactamente lo que había (dónde estaba cada uno, sus
valores y las filas y columnas). No hay relojes ni dibujo de más: solo responde al cambio de tamaño, también al pasar
la ventana a otro monitor con otra escala. Ancho mínimo 680 DIP (un 1080×1920 al 150 % da 720).

**Dónde abre**: al cerrar se guarda en `ajustes.json` (`Window`: rectángulo normal en píxeles físicos y si estaba
maximizada) y al abrir vuelve ahí, en el monitor que más tapaba la ventana; si ese monitor ya no está, centrada en la
principal (achicada si no cabe). La primera vez (sin nada guardado) cabe en la pantalla principal y, si es de lado, la llena.

**Por qué pestañas (20-dic-2026):** se compararon tres acomodos en el CI con las mismas medidas: A = todo apilado (el
anterior), B = pestañas solo si no cabe, C = pestañas siempre. Al 125 % (864×1536), A dejaba ver 264 de 504 px del
mezclador y el medio se deslizaba 243 px (las tarjetas quedaban cortadas a media altura); B deja ver 436 de 504 sin
deslizar el medio, y las escenas y fuentes con 503 px de alto en su pestaña. Al 100 % B y A son idénticos (cabe todo),
y C escondía escenas y fuentes sin necesidad. Ganó B.

El autotest (capturas `80`–`88`) pone la ventana a 1600×900, 1080×1920, 720×1280, 864×1536 (1080×1920 al 100, 150 y
125 %, con la pestaña Escenas y fuentes también) y 1080×960, en «Horizontal», en «Horizontal + Vertical» y (1080×1920) en «Vertical», y revisa que ningún botón se salga por los lados (de la ventana ni
de su tarjeta), que SALIR EN VIVO se vea entero, que la vista previa ocupe ≥ 92 % del ancho en 16:9, que con pestañas
el medio no se deslice, que 1080×1920 en «Horizontal» no use pestañas y que la ancha
quede igualita al volver. Al reabrir revisa que la ventana abrió donde se cerró (ajustada a los monitores del runner).

## Grabar en esta PC y clips

Pedido de Marcos (20-dic): «mientras transmito en horizontal, que se grabe un archivo vertical en mi PC para hacer reels»,
y después «también grabar el horizontal» y «jugar una partida sin transmitir, solo grabarla». **Todo apagado de fábrica.**

- **GRABAR** (debajo de SALIR EN VIVO): graba en la PC **sin transmitir**. No pide clave, ni plataforma, ni internet.
  Con «PARAR GRABACIÓN» se cierra el MP4. Se puede prender antes, durante o después de una transmisión; no se corta al
  salir en vivo ni al terminar. Mientras graba, la pastilla de arriba dice GRABANDO y debajo del botón sale
  «REC 00:01:23 · 245 MB».
- **Ajustes → Grabar en esta PC**: *Qué grabar* (Horizontal / Vertical / **Los dos**, de lo que tenga el formato: en
  «Horizontal» no hay vertical), *Empezar a grabar al salir en vivo* (apagado), *Clips con tecla* (Apagados / Horizontal
  / Vertical) y *Guardar los últimos* 15/30/60/90 s, y la *Carpeta* (de fábrica `Videos\Streamer Pro`, con Cambiar… y
  Abrir).
- **Ajustes → Vertical → Destino «No transmitir (solo grabar)»**: con «Horizontal + Vertical», SALIR EN VIVO transmite
  el horizontal y **graba el vertical** (la idea de Marcos). La tarjeta del vertical dice GRABANDO con los kbps de la
  grabación. Con el formato «Vertical» este destino no sale en vivo (se avisa: para grabar sin transmitir está GRABAR).
- **Clips**: mientras se transmite o se graba, **Ctrl+Alt+C** (tecla global: funciona con el juego en primer plano) o el
  botón **Guardar clip** guardan los últimos N segundos del lienzo escogido: «Clip vertical 2026-12-20 21-30-05.mp4»
  para TikTok/Reels/Shorts, «Clip horizontal …» para YouTube. La tecla se registra mientras hay clips (si otro
  programa la tiene, se avisa y queda el botón).
- **REPLAY** (al lado de GRABAR): prende el búfer de los últimos segundos **sin transmitir ni grabar**. La tecla
  (Ctrl+Alt+C de fábrica, se cambia en Ajustes) guarda el horizontal y el vertical a la vez, de 15 s a 5 min, y sale
  «Clip guardado» con **Ver** y **Abrir carpeta**. GRABAR y PARAR no vacían el búfer; al salir en vivo o terminar empieza
  de nuevo (cambia de codificador para no codificar dos veces). No se prende solo al abrir la app. Lo prueba `--solo-replay`.
- **Clip con los clips apagados** (beta 7; antes no pasaba nada y no se sabía qué hacer): en vivo o grabando, la tecla,
  el botón **Guardar clip** (que ya se ve aunque estén apagados) o el Stream Deck sacan arriba de la vista previa el aviso
  «Los clips están apagados: este no se guardó…» con **Prender clips** (lo mismo que *Clips con tecla* en Ajustes y que
  la acción «Clips sí / no»). No es una ventana: no roba el foco del juego ni bloquea nada; se quita al prenderlos, con
  la X o a los 2 minutos. Sin transmitir ni grabar la tecla no se toma (no se le quita a otro programa). Lógica en
  `Recording.WhenClipAsked` / `WantsClipKey` (con pruebas); el CI lo prueba de verdad (`AutoTestControl`, paso F).
- **Nombres**: «Horizontal 2026-12-20 21-30-05.mp4», «Vertical …»; nunca se pisa uno (« (2)»).
- **Marcadores** (pedido de Marcos, 20-dic: «un botón para marcar las escenas que son chéveres»): en vivo o grabando,
  **Ctrl+Alt+M** (tecla global, se cambia en Ajustes → Stream Deck y botoneras; vacía = sin tecla) o el botón
  **Marcador** del Stream Deck guardan la hora del momento. Al lado de cada grabación queda
  «Horizontal 2026-12-20 21-30-05.marcadores.txt» con un renglón por marcador (`00:12:34  Marcador 3`), y el mismo
  marcador va como **capítulo** dentro del MP4 (los reproductores y editores lo ven). En vivo sin grabar quedan en
  «Transmisión 2026-12-20 21-30-05.marcadores.txt» en la carpeta de grabaciones (hora de cuando salió al aire). Sin
  temporizadores ni procesar video: solo una resta y un renglón al marcar. Detalle: [`docs/stream-deck.md`](docs/stream-deck.md#marcadores).

**Cómo está hecho** (`ObsRecorder`, `StudioViewModel.Recording.cs`, lógica pura en `Core/Recording.cs`): un grabador por
lienzo. Si ese lienzo **ya se transmite**, reusa el codificador del stream (`obs_encoder_get_ref`: no se codifica dos
veces; la calidad es la del stream). Si no, uno **propio a calidad constante para editar**: NVENC CQP 18 (p5, hq) o x264
CRF 18, clave cada 2 s, AAC 192 kbps. El archivo va con **`mp4_output`** (MP4 híbrido de OBS 30.2+, no se pierde si la
PC se apaga a mitad; si faltara, `ffmpeg_muxer`). Los clips son el **`replay_buffer`** de libobs sobre el mismo
codificador (`proc_handler_call(..., "save")`, aviso `saved` y `get_last_replay`), con `obs-ffmpeg-mux.exe` junto al exe.
Antes de empezar se revisa la carpeta (que se pueda crear y escribir, y que haya al menos 2 GB libres) y se dice en
español qué pasa; si la grabación se para sola (disco lleno = código −7) se avisa y **la transmisión sigue**. Mientras se
graba no se cambia el formato ni el lienzo (la grabación usa los lienzos).

**Medido en el CI** (runs 50648783691 y 50650341942; la última, 50652629391, con el arreglo de Codex, también en verde; runner sin tarjeta, libobs dibuja con WARP en el CPU y todo es x264
superfast: el peor caso; lienzo 1280×720 a 30 fps; el runner varía mucho de una corrida a otra, así que se compara dentro
de la misma corrida):

| Prueba | Codificador de la grabación | Cuadro de libobs (run 1 / run 2) | CPU | Saltados / perdidos |
|---|---|---|---|---|
| GRABAR sin transmitir (horizontal) | x264 propio, CRF 18 | 45.6 / 66.9 ms | 98 % | 0 / — |
| Los dos en vivo **sin** grabar (referencia) | — | 84.1 / 146.3 ms | 70–89 % | 0 / 0 |
| Los dos en vivo **grabando los dos** + clip | **los del stream** (ningún codificador nuevo) | 84.1 / 125.8 ms | 97 % | 0 / 0 |
| Horizontal en vivo + vertical «solo grabar» + clip | x264 propio para el vertical | 83.0 / 129.3 ms | 96–98 % | 0 / 0 |
| GRABAR los dos **sin red** (firewall) + clip vertical | x264 propios | — | — | archivos y clip bien |

ffprobe de los archivos: H.264 + AAC 48 kHz, 1280×720 y **1080×1920** a 30 fps, MP4 que se lee entero sin errores;
grabaciones de 36–41 s (9–23 MB) y clips de 14 s. Sin grabar ni clips no existe ningún codificador de grabación (lo revisa
el autotest). En la prueba de reabrir, la app graba **sin red** (el CI le bloquea la salida con el firewall).
**Falta en la PC**: medir con NVENC (sesiones de NVENC: una por grabación que no reusa el stream), la tecla con un juego
en pantalla completa, y un disco casi lleno de verdad.

## Stream Deck y botoneras

Ajustes → **Stream Deck y botoneras** (apagado de fábrica): SP4 escucha **solo en 127.0.0.1** (puerto 4466) con un
token que genera él mismo, y rechaza cualquier conexión de una página web (cabecera `Origin`). El plugin oficial
(`streamdeck/`, UUID `live.corillo.streamerpro`, SDK de Elgato v3) trae En vivo, Grabar, Clip, **Marcador**, **Pausar
grabación**, **Clips sí / no**, **Captura** (PNG del lienzo), Escena, **Micrófono / canal** (cualquier canal), Volumen
(también la perilla del Stream Deck +), **Fuente** (mostrar/ocultar) y **LUT**. Pausar, clips, micrófono y captura tienen
además tecla global opcional (ninguna de fábrica). Usa los mismos métodos que los botones de la app; TERMINAR pide dos
toques. Protocolo, seguridad, instalación y qué prueba el CI: [`docs/stream-deck.md`](docs/stream-deck.md).

## Codificador: NVIDIA, AMD, Intel o el procesador

En la beta 7 (rama `sp4-amd-intel`, 20-dic, aprobado por Marcos). Detalle técnico en
[docs/codificadores.md](docs/codificadores.md); instrucciones cortas para quien prueba en
[docs/probar-amd-intel.md](docs/probar-amd-intel.md).

- **Ajustes → Video → Codificador**: «Automático (recomendado)» de fábrica, «NVIDIA», «AMD», «Intel», «Procesador». Solo
  salen las marcas que hay en esa PC; debajo dice qué se va a usar de verdad. Lo guardado antes (automático, NVENC, x264)
  no cambia.
- **Automático** = NVENC → AMF (`h264_texture_amf`) → QSV (`obs_qsv11_v2`) → x264. libobs solo registra los de tarjeta
  que pasaron `obs-nvenc-test.exe`, `obs-amf-test.exe` y `obs-qsv-test.exe` (van junto al .exe; el CI falla si falta
  uno).
- Todos transmiten en CBR al bitrate escogido, clave cada 2 s y **sin cuadros B** (AMF y QSV los traen prendidos de
  fábrica: se apagan). Grabar con codificador propio: calidad constante (CQP 18 / CRF 18).
- **Respaldo por salida**: transmisión, vertical, grabación y clips prueban cada uno la tarjeta y, si no abre, x264 solo
  para esa salida, con aviso arriba («Vertical: la tarjeta AMD no abrió (…). Va con el procesador (x264)…»). Si el
  codificador de la tarjeta falla **en vivo** (código −8), esa salida se reconecta sola con x264 en vez de caerse.
- **Diagnóstico** (Ajustes → General → Empezar diagnóstico; apagado de fábrica): un archivo en el Escritorio con las
  tarjetas y el driver, lo que dijeron las pruebas de OBS, qué usa cada salida y, cada 5 s, CPU, tarjeta (3D y
  codificador), fps y cuadros perdidos o saltados. Se cierra al cerrar la app. Es lo que manda quien prueba.
- **Medido en el CI** (sin tarjeta): «Automático» cae a `obs_x264` sin errores; con «Horizontal + Vertical» el vertical
  pide AMF (que el runner no tiene) y sigue con x264 avisando, sin tocar el horizontal; el diagnóstico de ese minuto
  tiene todo. **Falta con tarjeta de verdad**: AMF y QSV transmitiendo, carga de la tarjeta y cuadros del juego, dos
  sesiones a la vez y el respaldo en vivo con una falla real (se va a probar con una AMD RX 7000 en Rust, Rainbow Six
  Siege con BattlEye y Roblox).

## Enviar informe (diagnóstico)

**Enviar informe** (en Créditos, en el aviso de error y arriba de Actividad cuando hubo un error) arma un informe con el
final de `sp4.log`, el equipo (Windows, GPU y driver), la configuración (sin canal ni clave), los números de la
transmisión y los últimos eventos importantes. Se puede escribir «¿Qué pasó?», escoger qué va, **Ver lo que se envía**,
**Guardar en un archivo…** o **Enviar**; al enviar sale un código corto (SP4-7K2Q) para decirlo en el Discord.
**Nada se envía solo**: tras un cierre inesperado, al reabrir pregunta «¿Nos envías el informe?». Antes de salir se
tachan las claves, el usuario de Windows, las rutas personales, correos e IP. Detalle: [`docs/informes.md`](docs/informes.md).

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
- `ObsStream`: el codificador de `EncoderChoice` (NVENC, AMF, QSV o x264), todos sin cuadros B (el HLS de MediaMTX y WebRTC los rechazan); AAC; `rtmp_custom` + `rtmp_output`; reconexión;
  señales `start/stop/reconnect` de libobs; si el de la tarjeta no arranca, prueba con x264 (`FellBack`).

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
`rtmps://media.corillo.live:1936/pruebas/sp4-ci-<run_id>` (RTMPS, como sale la app; clave del secreto `CORILLO_PRUEBAS_KEY`, guardada con DPAPI como en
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
(círculo con borde, acercado 160 % con el foco en 0.5, 0.35) y el borde naranja en el lienzo (`autotest-reabrir.json`, capturas `50-*`).

**Acercar en el CI**: la cámara de prueba en «Círculo» con borde, antes y después de 160 % con el foco en (0.5, 0.35)
(`70-*`, `71-*`), el costo (cuadro a 100 % contra 160 %, mediana de 3 rondas alternadas), el panel y la pista (`72`,
`73-*`). Con el código del ratón: la rueda acerca, acerca alrededor del ratón, aleja, fuera de la fuente no hace nada y
se guarda; Alt + arrastrar mueve el encuadre sin mover la fuente; arrastrar sin Alt mueve y la esquina agranda (`74`).
Píxeles exactos con una **imagen de coordenadas** (rojo = x, verde = y de la fuente): en el círculo a 100 % se ve el
cuadrado 280–1000 de la fuente y a 160 % la ventana 415–865 × 27–477 (ampliación medida 1.6, centro corrido de 360 a
252), el borde sigue naranja (`75`–`76`). «Limpia» a 160 %: recorte (240, 27, 240, 243), 0 filtros en libobs y los mismos
píxeles (`77`); a 100 %: sin recorte. En el vertical: 2× deja la mitad de la franja, el horizontal no cambia y la burbuja
lo hereda (`69-*`). Los colores: el naranja Corillo primero, el rojo en vivo, «+» al final, dos filas como mucho, y un
color propio va al borde y queda en los últimos 3 (`72b`, `72c`). Al reabrir: el zoom y el foco vuelven igual (horizontal y vertical).

**Color en el CI**: `.github/scripts/video-slog3.py` hace una imagen «grabada en S-Log3 / S-Gamut3.Cine» con su propia
copia de las fórmulas de Sony (no las de la app): 7 barras (colores de 709 pasados a S-Gamut3.Cine) y 8 cartulinas grises
de 0 a 90 %, en YUV 4:4:4 de rango limitado BT.709 sin pérdida. La app la pone a pantalla completa, le aplica el LUT de
S-Log3 y lee los píxeles del lienzo: el gris del 18 % tiene que quedar en 0.40–0.45, el negro por debajo de 0.05, el
blanco del 90 % entre 0.75 y 0.92, los grises sin color y subiendo, y el rojo, verde, azul y la piel en su sitio. También:
al 50 % queda entre el Log y el LUT, más exposición aclara, «cálido» calienta, «Antes» muestra el Log sin quitar el filtro,
un LUT en PNG de «Mi carpeta» se aplica, la galería hace sus miniaturas con la foto de la fuente sin poner filtros, el
costo (sin color / LUT / LUT + ajustes, mediana de 3 rondas alternadas) y que sin color hay 0 filtros. Capturas `60`–`66`
(antes y después, panel Color, galería, cada look, Avanzado de una capturadora con modos inventados y P010, modo consola y
el retraso en el mezclador). Al final deja un look al 70 % con exposición en la cámara de prueba y `--autotest-reopen`
exige que vuelva igual, con sus dos filtros.

**Galería con una biblioteca grande en el CI** (`AutoTest.LutGallery.cs`, `FakeLutLibrary.cs`): arma una biblioteca de
mentira como la de Marcos en `%TEMP%\sp4-luts-prueba\Luts`: **352 LUTs en 60 carpetas** (114 MB; 231 de 17³, 118 de 33³,
un 65³, uno roto, hasta 3 niveles: `PGS Slog3 Contemporary\Slog3`, `…\Rec 709`, `EV.Film LUTs`, `Cinesol 35mm`,
`FILMIC\Panasonic VLOG`, `Tom Noske iPhone\Extras`, `Panasonic S9 BaseLUTs`, `Vincent PowerGrade\Slog3\Noche`…), más una
carpeta oculta, una del sistema y un junction a la raíz que no se deben contar. Lo esperado sale de cómo se arma, no del
clasificador. Exige: cuántos y cuántos grupos, filtro de fábrica (S-Log3 con el S-Log3 puesto; Rec.709 al reabrir con un
LUT creativo), cada filtro, plegar, buscar («noske» → 16 en 2 grupos; «powergrade noche» → 6), el 65³ con miniatura, el
roto con «No se pudo leer», recorrer toda la lista sin trabarse, poner un LUT de una subcarpeta (el gris sale rojizo en el
lienzo), y al reabrir la app: carpeta, favorito y último LUT en `ajustes.json` y la galería con todo marcado.

Medido en el runner (run 50510005738, sin tarjeta: WARP), desde cero (sin miniaturas guardadas):

| | |
|---|---|
| buscar los 352 (111 carpetas) | 116 ms |
| primera pintura / carpeta dibujada / miniaturas visibles listas | 335 / 387 / 1146 ms |
| miniaturas hechas al abrir | 14 (las que se ven y media pantalla más), 15 cubos leídos |
| mayor bloqueo de la interfaz al abrir / al recorrer las 352 (42 pasos) | 273 / 61 ms |
| leer el 65³ | 255 ms |
| memoria: al abrir / después de recorrer todo | +40 MB / +85 MB (cubos en caché 34.5 MB) |
| abrir otra vez (miniaturas del disco) | carpeta 276 ms, miniaturas visibles 448 ms, 34 de 34 del disco |

Opciones de línea de comandos: `--data-dir DIR`, `--obs DIR`, y para la prueba `--autotest --server URL --name CANAL
--seconds N --video ARCHIVO --music CARPETA --camera-video ARCHIVO --color-video ARCHIVO --out DIR --x264-preset P`;
`--autotest-reopen --out DIR`.

## Lo que falta (primera versión)

- Cada escena tiene sus propias fuentes (no se comparten entre escenas).
- No se puede recortar (crop) una fuente a mano; moverla, cambiarle el tamaño y acercarla dentro de la forma sí.
- La cámara no se ha probado con una webcam de verdad (el runner no tiene): ver «Cámara». Tampoco el costo del estilo en una tarjeta de verdad.
- Acercar: falta probarlo en la PC con la ZV-E10 por la Streamer X (1920×1080) y la rueda de un ratón de verdad (en el CI la rueda se simula con el mismo código).
- El audio de una cámara sale silenciado de fábrica (las webcams suelen traer un micrófono malo); en capturadoras se prende con «Usar el audio del aparato (HDMI)».
- El color (LUT) no se ha probado con una cámara en Log de verdad (Sony ZV-E10 en S-Log3 por la RØDE Streamer X) ni con la carpeta de LUTs de Marcos: ver «Color».
- «Libre» (Shift) estira la cámara; con estilo, las esquinas redondeadas se estiran con ella.
- Captura de juego y NVENC no se han probado todavía en la PC real (el runner no tiene GPU).
- AMD (AMF) e Intel (QSV): hechos en la rama `sp4-amd-intel`; falta probarlos con una tarjeta de verdad (ver «Codificador»).
- El cambio de idioma (español/inglés) no se ha probado a fondo: los textos que arma el código en el momento pueden quedarse en el idioma anterior hasta que se actualicen.
- Grabar en esta PC y clips: hecho en la rama `sp4-grabar` (falta probarlo en la PC con NVENC y un juego en pantalla completa).
- Vertical: falta medirlo en la PC con NVENC doble y probar TikTok, YouTube e Instagram de verdad (el CI solo sale a Corillo).
