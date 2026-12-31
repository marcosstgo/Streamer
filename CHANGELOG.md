# Changelog

## [v4.0.0-beta.19] - 2026-12-30 (Streamer Pro 4, beta)

### Nuevo
- **Portada con chat:** en Escenas, toca **+** y escoge «Portada con chat». Escribes tu canal y tus datos, y sale una escena completa para esperar a tu gente: fondo animado, «¡Bienvenidos!», cuenta regresiva, el chat en vivo y una barra con lo que juegas y tus redes. Después le cambias lo que quieras. En vertical se acomoda sola.
- **Chat en vivo de Twitch y de Corillo en pantalla,** los dos juntos y en la escena que quieras. Solo hace falta el nombre del canal: ni cuenta ni clave. Salen los emojis a color, las caritas de Twitch y la bandera de Puerto Rico.
- **El chat sale limpio:** los enlaces, los comandos y los bots no salen, y puedes escribir las palabras que no quieres en pantalla. En Twitch, lo que borra un moderador se quita en el momento.
- **Barra de datos:** una tarjeta a lo ancho con hasta tres cosas, como el juego de hoy, tus redes o dónde te ven.

### Rendimiento
- Cada mensaje se dibuja una sola vez y la tarjeta de video solo lo mueve. Sin mensajes nuevos, o en una escena que no se ve, el chat no gasta tarjeta de video.

## [v4.0.0-beta.18] - 2026-12-30 (Streamer Pro 4, beta)

### Nuevo
- **La primera vez que abres Streamer Pro** te recibe con su fondo animado y el logo en el medio, en vez de enseñar tu escritorio. El audio del escritorio y el micrófono siguen listos; tú agregas la pantalla, el juego o la cámara cuando quieras. Si ya tienes tus escenas, no cambia nada.

### Mejorado
- **Enviar informe** está siempre a la vista: arriba, al lado de Créditos, y en Actividad.
- Si la app se cerró de golpe, el informe dice qué parte falló, según lo que anotó Windows. Como siempre, no se envía nada sin tu permiso, puedes ver antes lo que lleva y se tachan tus claves y tu usuario.

## [v4.0.0-beta.17] - 2026-12-30 (Streamer Pro 4, beta)

La beta 16 no se publicó aparte: todo lo suyo sale en esta.

### Nuevo
- **Títulos animados:** escribe tu frase (o usa «Gracias», «Vengo ahora», «Empezamos en varios minutos») y escoge cómo entra: Elegante, Moderno, Letrero de neón, Cine, Alegre, Impacto, Ola de color, Giro, Máquina de escribir, Bloque, Firma, Escáner, Oro, Arcade, Código, Gamer, Tarjeta de vidrio, Cintas o Cuenta regresiva. Hay 22 letras para escoger, con tus colores, animado o quieto. El tamaño y las líneas se ajustan solos para que la frase siempre quepa. Lo dibuja la tarjeta de video.
- **Cuenta regresiva** para la pantalla de espera: escoges los minutos y empieza a contar cuando entras a la escena.
- **Fondos animados:** Aurora, Ondas, Partículas, Neón gamer y uno de Streamer Pro (con el logo o con el centro libre), para poner detrás de la cámara o en una escena de espera. Escoges los colores y la velocidad, y los ves moverse antes de ponerlos. Los dibuja la tarjeta de video, sin bajar videos, y si no se ven no gastan nada.

### Mejorado
- Con la app minimizada los medidores de audio no se dibujan: queda más computadora para el juego. El audio sigue igual.

### Arreglado
- Con SteelSeries Sonar, después de un silencio, el audio del sistema podía reiniciarse y toda la mezcla quedaba con casi un segundo de espera.

## [v4.0.0-beta.15] - 2026-12-29 (Streamer Pro 4, beta)

### Nuevo
- **Recortar la cámara por los lados.** Hala un lado hacia adentro y corta la imagen, sin aplastarla. También hay «Cuadrado» y «Quitar recorte», y el menú se aparta para no tapar la cámara.
- **Las escenas se arrastran** para cambiarles el orden, igual que las fuentes.
- **Colores «Streamer Pro» en la aurora de la cámara:** anaranjado, azul y blanco.
- **Pantalla de inicio con el logo:** el estudio aparece completo, todo a la vez, y abre más rápido.
- Los ajustes de la cámara se encuentran más fácil, y la app avisa antes de cambiar la resolución de la cámara en las demás escenas.
- El mezclador dice qué micrófono está usando, y avisa si tu voz puede salir dos veces por una mezcla como la de Sonar.

### Arreglado
- **Cerrar la app mientras todavía estaba abriendo podía tumbarla.** Venía de betas anteriores.
- Si Visual C++ de Microsoft falta o está dañado en la computadora, la app usa el que ya trae incluido; si aun así no puede abrir, lo explica claro.
- El aviso de cuadros con retraso sale solo cuando el problema es seguido, no por el total desde que abriste.

## [v4.0.0-beta.14] - 2026-12-28 (Streamer Pro 4, beta)

### Nuevo
- **Las escenas comparten la cámara y el juego** en vez de abrirlos otra vez en cada una. Al cambiar de escena salen al instante: ya no parpadean,
  no tardan en cargar ni salen con otro tamaño por un momento. Cada escena conserva su lugar, forma, borde y color.
  Al salir de su escena siguen listos un minuto (cinco en vivo o grabando).
- La resolución y los cuadros de una cámara ahora son los mismos en todas las escenas: si los cambias en una, cambian en todas.

### Arreglado
- **La app ya no se cierra de golpe después de abrir la lista de «Audio del sistema»** o de quitar uno. Pasaba pocas veces y venía
  de betas anteriores.
- **El micrófono entra siempre al abrir la app.** A veces se quedaba sin sonido hasta volver a abrirla.
- Al abrir, la vista previa dice «Preparando tus escenas…» en vez de dejar ver lo que hay detrás de la ventana.
- Cerrar la app: ya no se puede quedar trabada mientras se apaga el motor.
- Lista de videos: tocar «siguiente» justo cuando termina un video ya no se salta dos.

## [v4.0.0-beta.13] - 2026-12-27 (Streamer Pro 4, beta)

### Arreglado
- **Horizontal y vertical a la vez: la conexión cifrada con Corillo ya no choca.** Al abrir las dos en el mismo instante, a veces
  una fallaba, salía sin cifrar y el aviso le echaba la culpa a tu red. Ahora se conectan una detrás de la otra (la segunda
  tarda un poco más en salir). Pasaba pocas veces y venía de betas anteriores.
- Si tocas TERMINAR mientras una salida espera para conectar, ya no arranca ni sale como error.

## [v4.0.0-beta.12] - 2026-12-27 (Streamer Pro 4, beta)

### Nuevo
- **El plugin de Stream Deck viene incluido**: Ajustes → Stream Deck y botoneras → «Instalar en mi Stream Deck». Lo abre en el
  programa de Elgato, prende el control y copia el token. Ya no hay que bajarlo aparte (sigue suelto en el release).
  Si la PC no tiene el programa de Stream Deck, lo dice y no abre nada.

### Arreglado
- **Abrir una versión distinta ya no borra tus escenas**: si el archivo trae algo que esta versión no conoce, salta solo eso, lo
  dice y conserva lo demás. Antes, una sola fuente desconocida (el mapa del juego de la beta 11 abierto con la beta 10)
  cambiaba todas las escenas por las de fábrica. Protege de esta versión en adelante: la beta 11 y las anteriores siguen igual.
- Las copias de seguridad de un archivo que no se entiende llevan fecha y no se pisan (`escenas.json.danado-AAAAMMDD-HHMMSS`).
- Las copias de prueba guardan en su propia carpeta (`%APPDATA%\StreamerPro4-prueba`), con una copia de tus ajustes la primera vez.
- **La app ya no se cierra de golpe al reconectar**: si la conexión cifrada con Corillo fallaba al salir en vivo, o la tarjeta
  fallaba transmitiendo, leer las estadísticas en ese instante podía cerrar la app. Pasaba pocas veces y venía de betas anteriores.
- El aviso «va con x264» ya no sale dos veces cuando la conexión cifrada falla y se reintenta.
- La galería de LUTs ya no despierta la interfaz 66 veces por segundo mientras está abierta.

## [v4.0.0-beta.11] - 2026-12-27 (Streamer Pro 4, beta)

### Nuevo
- **Anuncio en pantalla**: tu página, tus redes o un auspiciador, con tu texto, enlace, logo y colores, en cuatro estilos: franja,
  tarjeta, logo o código QR. Entra, dura unos segundos y se va; sale con el botón ANUNCIO, una tecla, el Stream Deck o solo cada
  tantos minutos mientras transmites, con sonido o sin él. Guarda hasta 10 y se van turnando. Se ve en vivo, en la grabación y en los clips, en los dos formatos.
- **Borde animado para la cámara** (Estilo → Borde): aurora, una luz que da la vuelta, dos colores girando, fuego, neón, arcoíris,
  electricidad, combate, visión nocturna o que brille con tu voz, con colores, velocidad e intensidad. Sale igual en vivo, en la grabación y en los clips. De fábrica el borde sigue quieto.
- **Stream Deck: Replay y destinos**: la tecla «Replay» lo prende sin transmitir ni grabar (antes «Clips sí / no» solo cambiaba el
  ajuste) y «Destino» prende o apaga Corillo, Twitch o el vertical.
- **El Replay usa el lienzo que haya en pantalla**: en «Vertical» con el formato «Horizontal» ya no se niega a prender.
- **El audio dice qué aparato es**: al agregarlo toma su nombre («SteelSeries Sonar - Stream») y en el mezclador sale debajo del
  nombre en los que ya estaban.
- **Un switch por destino**: apaga Corillo, Twitch o el vertical sin borrarlo ni volver a poner la clave, desde la tarjeta de
  Transmisión o en Ajustes. Lo apagado no sale; con todo apagado, la app no sale en vivo y lo dice.
- **Escoge dónde sale cada fuente**: con «Horizontal + Vertical», al agregarla escoges «Los dos», «Solo horizontal» o «Solo
  vertical», y en la lista cada una tiene dos iconitos para prenderla o apagarla en cada formato. El sonido no cambia: es
  uno solo para los dos. Lo grande ya no entra escondido en el vertical: entra chico, abajo.
- **Arrastra las fuentes** en la lista para cambiar cuál va encima; una raya dice dónde cae. Las flechas siguen.
- **REPLAY** al lado de GRABAR: tiene siempre listos los últimos segundos de lo que juegas, sin transmitir ni grabar. Una
  tecla (la escoges tú) guarda el horizontal y el vertical a la vez, de 15 segundos a 5 minutos, y sale «Clip guardado» con
  «Ver» y «Abrir carpeta». Parar la grabación ya no vacía lo que tenía guardado.
- **Vertical con tres franjas**: plantilla nueva con la cámara arriba, el juego completo en el medio y espacio abajo para un
  panel. Es la de fábrica en las escenas nuevas; las que ya tienes no cambian.
- **El cuadro del vertical se maneja a mano**: arrastrar mueve el cuadro, las orillas lo estiran sin deformar la imagen y la
  línea entre la cámara y el juego mueve los dos. Botones «Arrastrar mueve», «Verla entera / Llenar el cuadro» y «Pegar a
  la cámara» (un marco que se mueve con ella).
- **Mapa del juego en el vertical**: se escoge un pedazo del juego con un marco (rectángulo, cuadrado, vertical o círculo) y
  se pone aparte donde quieras. Sirve también para la vida, las balas o el marcador. No captura el juego dos veces.

### Arreglado
- **El vertical sin configurar ya no tranca la transmisión**: con «Horizontal + Vertical», si al vertical le falta el canal o
  la clave (por ejemplo, configuraste Twitch y el vertical se quedó en Corillo), sale el horizontal y te avisa. Antes de
  salir, el vertical dice «SIN CONFIGURAR». Se puede arreglar en vivo y darle a «Reintentar».
- **Animaciones con transparencia**: desde «Imagen» se puede poner un WEBM y se mueve (antes salía congelado), y los WebP
  animados ya se ven (antes no salía nada).
- **Juego que no se veía y después sí**: solo un programa a la vez puede capturar un juego. Si lo tiene otro (OBS, por
  ejemplo), ahora la app lo dice y dice cuál está abierto; al cerrarlo entra solo. Antes quedaba en negro sin explicación.
- **Al cerrar la app se guarda el último ajuste** (estilo, color, acercar) aunque la cierres enseguida.
- **Cerrar la app mientras termina la transmisión** ya no la deja trabada.
- **Terminar el diagnóstico enseguida** ya no traba la app.

## [v4.0.0-beta.10] - 2026-12-24 (Streamer Pro 4, beta)

### Nuevo
- **Varias plataformas a la vez**: en Ajustes → Más destinos se agregan hasta 2 destinos más (p. ej. Twitch y YouTube además
  de Corillo). Se codifica una sola vez y se manda a todos: no gasta más tarjeta, solo más subida (se suma). Cada destino
  enseña su estado y su velocidad; si uno se cae, los demás siguen, y tiene su propio «Reintentar». Solo el horizontal
  (el vertical sigue con su destino). Con más de un destino se apaga el bitrate dinámico (un destino lento bajaría a
  todos). Probado en vivo a Corillo y Twitch a la vez.

### Arreglado
- **Video que no salía en el vertical**: al agregar un video grande con el sitio del juego del vertical ya ocupado, entra
  escondido en el vertical para no tapar lo que había, pero no se decía y parecía que no abría. Ahora sale un aviso en
  Actividad con cómo ponerlo (el ojo del vertical).
- **La fuente ya no se queda pegada al ratón** si Windows le quita el ratón a la vista previa a mitad de arrastre
  (Alt+Tab, la tecla Windows, una ventana que sale): el arrastre termina donde se ve y se guarda.
- Un archivo `.cube` que en realidad es binario ya no echa sus bytes al registro: dice que no es un .cube de texto.
- Ajustes: si un destino extra con clave nueva pasa a ser la plataforma principal, su clave ya no se pierde al guardar
  (hallazgo de Codex).
- Prueba automática del filtro de ruido: mide otra vez antes de dar un falso fallo en la máquina de GitHub.

## [v4.0.0-beta.9] - 2026-12-22 (Streamer Pro 4, beta)

### Arreglado
- **Pantalla negra con el monitor en HDR** (todo negro, hasta una imagen; visto en una AMD RX 7900 GRE con HDR): la app
  no le ponía a libobs el nivel de blanco SDR y quedaba en 0, y en HDR la vista previa se dibuja multiplicando por él.
  Ahora pone los mismos valores que OBS Studio (300 y 1000 nits). En monitores SDR no cambia nada. La prueba automática
  lo comprueba.
- **Pantalla con HDR sin sobreexponer**: la app lee el «Brillo del contenido SDR» que tiene Windows en la pantalla con
  HDR y lo usa para pasar la captura a la transmisión. Así el blanco de Windows es el blanco de la transmisión: ni
  quemado ni oscuro (el problema que se ve al compartir pantalla con HDR en Discord). Se vuelve a leer al cambiar las
  pantallas o al volver a la app. Sin HDR no cambia nada.
- Créditos: «Tecnología» muestra la versión del motor de OBS que está corriendo (se actualiza sola al cambiar de OBS) y
  menciona RTMPS y la conversión de pantallas con HDR.
- Créditos: los probadores en el Equipo (Marco Antonio, Adrián Yaziel y Loann Javier).
- Vista previa con dos monitores, uno en HDR y otro no: al pasar la ventana de uno a otro, o al prender o apagar el HDR
  en Windows, la vista previa vuelve a escoger el color correcto (como OBS Studio). Solo ocurre al cambiar de monitor,
  no gasta nada mientras se transmite.
- La vista previa dibuja el lienzo igual que OBS Studio: lo que está vacío en el lienzo se ve negro, como sale al aire,
  en vez del color de fondo de la ventana.
- Vertical a Corillo con el puerto 1936 bloqueado: si se toca **Terminar** justo mientras se pasa a RTMP, el vertical ya
  no se queda transmitiendo solo (hallazgo de Codex en #15).
- Aviso «Cambiar a Ventana»: también reconoce fuentes Juego cuyo nombre trae `'] ` (hallazgo de DeepSeek).

## [v4.0.0-beta.8] - 2026-12-21 (Streamer Pro 4, beta)

### Cambiado
- **Corillo por RTMPS**: Streamer Pro 4 transmite a Corillo por `rtmps://media.corillo.live:1936/live` (conexión cifrada)
  con la misma clave; la clave ya no viaja en claro. Los ajustes guardados con el RTMP de siempre pasan solos al RTMPS.
  Twitch, YouTube, Kick, Facebook y Personalizado no cambian.
- Si tu red bloquea el puerto 1936, Streamer Pro lo intenta **una vez** por RTMP normal (1935) y te avisa arriba.
- Rendimiento: la misma transmisión 1080p60 a 8 Mbps medida contra Corillo gastó 1.0–1.25 % de un núcleo por RTMP y
  1.1–1.7 % por RTMPS (cliente FFmpeg/OpenSSL; libobs usa mbedTLS); en el servidor, sin diferencia medible.

### Arreglado
- **Pantalla negra con HDR**: la fuente Pantalla usa WGC cuando la pantalla está en HDR (antes, DXGI podía dejar la
  vista negra sin avisar). En el ⚙ de la fuente se puede escoger **Método de captura: Automático / DXGI / WGC**; las
  escenas guardadas quedan en Automático. El registro dice qué método se usó y por qué.
- **Juegos con anti-trampas** (p. ej. Roblox): si la fuente Juego no engancha en ~10 s, sale un aviso arriba (no roba el
  foco del juego) con **Cambiar a Ventana**, que pone una fuente Ventana del mismo juego en el mismo lugar y tamaño.
  Antes la vista quedaba negra en silencio.

## [v4.0.0-beta.7] - 2026-12-21 (Streamer Pro 4, beta)

Beta 7 de **Streamer Pro 4**. Todo lo nuevo es opcional y viene apagado de fábrica.

### Nuevo
- **Stream Deck**: plugin oficial con 12 acciones (En vivo, Grabar, Clip, Marcador, Pausar grabación, Clips sí / no,
  Captura, Escena, Micrófono / canal, Volumen, Fuente, LUT). Se prende en Ajustes → Stream Deck y botoneras; solo
  escucha en tu PC y pide token. El `.streamDeckPlugin` va en el release.
- **Marcador**: Ctrl+Alt+M (o el botón del Stream Deck) marca el momento chévere mientras transmites o grabas; queda como
  capítulo dentro del MP4 y en un `.txt` al lado.
- Teclas globales opcionales para pausar la grabación, prender/apagar clips, silenciar el micrófono y sacar captura.
- **AMD e Intel**: Ajustes → Video → Codificador («Automático» de fábrica) usa la tarjeta AMD o Intel si la tienes, en
  vez del procesador. Si la tarjeta falla, sigue con el procesador y avisa.
- **Enviar informe**: si algo falla, un botón manda un informe (sin claves, usuario, correos ni IP) y te da un código
  corto para decirlo en el Discord de Corillo. Nada se envía sin que le des a Enviar.
- **Clips apagados**: pedir un clip con los clips apagados ya no hace nada en silencio: sale un aviso con
  **Prender clips** (no roba el foco del juego).

### Arreglado
- 🎧 Escuchar ya no llena el registro con avisos de libobs cada vez que se toca.

## [v3.1.0] - 2026-12-17

Versión de estabilidad y el nuevo tema Corillo. Cada arreglo lleva su prueba: 221 unitarias, 8 de integración con un
servidor de streaming real y 4 contra la plataforma Corillo. Ahora Streamer Pro es software libre (GPL-3.0-or-later).

### Nuevo
- Tema **Corillo** (por defecto) con los colores de la marca y el ícono nuevo; los temas Pro y Arc siguen disponibles.
- Interfaz en español; créditos al día (OBS Studio, FFmpeg, x264, MediaMTX, Corillo).
- El indicador de servidor prueba el puerto cuando el ping no contesta (Corillo dice «En línea» de verdad).
- Las actualizaciones verifican tamaño y SHA-256 antes de instalarse, sin .bat (funciona con acentos y ñ).

### Arreglado
- **Carpeta y Highlights no arrancaban con el FFmpeg actual (9.x).**
- Carpeta se recupera sola si se corta la conexión a mitad de un video (antes se quedaba colgada).
- Videos dañados o borrados se saltan; el primer video sin audio ya no deja muda la transmisión.
- El vigilante reinicia un FFmpeg congelado y ya no mata las reconexiones; reconexión sin límite (espera máxima 30 s).
- Sin ventanas de error que detengan la reconexión; un fallo interno ya no apaga la transmisión.
- Programado: Iniciar a mano con algo programado funciona; lo programado no sale solo al terminar un vivo y se cancela en vivo.
- Doble clic en Iniciar, y Stop + Start rápido, ya no rompen la sesión.
- La dirección de Corillo es `rtmp://media.corillo.live/live/` y se corrige sola en ajustes y favoritos.

### Cambios que notarás
- La transmisión ya no se detiene sola por errores: hay que darle a Stop.
- Se rechazan videos que no sean H.264 o HEVC (por ejemplo .webm), con su mensaje en el historial.
- En Carpeta el audio se convierte siempre a AAC 48 kHz estéreo.


## [3.0.3] - 2026-12-17

### Fixed
- The Corillo.live preset now streams to `rtmp://media.corillo.live/live/`. The old address (`rtmp://corillo.live/live/`) stopped accepting RTMP after Corillo's infrastructure move.
- Saved settings and favorites that still point to the old Corillo address are rewritten automatically on load.

## [3.0.2] - 2026-04-03

### Changed
- Polished the overlay/logo controls so the select and clear actions fit the refreshed UI better.
- Added operational documentation for source modes, logging behavior, and scheduled start usage.

## [3.0.1] - 2026-04-03

### Changed
- Reworked `Folder` mode around a Persistent Streamer Pipeline so clip rotation no longer depends on a fragile concat playlist timeline.
- Documented the new `Folder` architecture and linked it from the project documentation.

### Fixed
- Improved folder stability by keeping a persistent RTMP streamer alive while per-clip suppliers feed MPEG-TS into it.
- Fixed folder selection so the active visible folder is the one actually used at stream start.
- Fixed false FFmpeg popups caused by benign lag warnings and recoverable EOF-style muxer messages.
- Improved local logging so publish-folder builds can write a `streamer.log` next to the executable when possible.

## [3.0.0] - 2026-04-03

### Added
- Added Scheduled Start so Streamer Pro can automatically begin a stream at a chosen local date and time while the app remains open or minimized to tray.

### Changed
- Elevated the app's overall presentation with a refreshed control-room layout, improved hierarchy, refined ARC mode, and a polished Credits window.

### Fixed
- Scheduled start now uses its own countdown timer and avoids cross-thread config save issues when the scheduled launch triggers.

## [2.2.8] - 2026-04-03

### Changed
- Refreshed the visual design across the main window with a cleaner control-room layout, improved spacing, stronger hierarchy, and more polished action panels.
- Refined ARC mode so it keeps its identity while using more restrained accents and less noisy borders.
- Updated the Credits window with brighter iconography and a more polished presentation.

## [2.2.7] - 2026-04-03

### Changed
- GitHub Releases now build and attach the self-contained `Streamer.Pro.exe` asset automatically from GitHub Actions when a version tag is pushed.

### Fixed
- Added a common startup preflight so invalid RTMP URLs, missing FFmpeg binaries, missing stream key, and missing overlay files are caught before FFmpeg launches.
- Cleaned the remaining build warnings so the project now compiles with `0 warnings` and `0 errors`.

## [2.2.6] - 2026-04-03

### Changed
- Windows distribution now uses a self-contained single-file publish profile so users can run Streamer Pro without installing the .NET Desktop Runtime separately.
- Release and contributor docs now describe the real distribution model: `Streamer Pro.exe` is the main asset, while FFmpeg binaries are downloaded into the same folder when needed.

### Fixed
- FFmpeg detection now requires both `ffmpeg.exe` and `ffprobe.exe`, keeping the top-bar status aligned with the app's real dependency state.
- Capture mode now refreshes its monitor/audio device lists after installing FFmpeg, validates audio device selection before start, and performs a capture preflight before launching the stream.

## [2.2.5] - 2026-04-03

### Changed
- Release workflows now create draft releases with GitHub CLI and tolerate repos that rely on runtime FFmpeg download instead of committed binaries.

### Fixed
- The FFmpeg download pill now opens correctly regardless of the active UI language by checking the real binary state instead of matching Spanish text.

## [2.2.4] - 2026-04-03

### Changed
- FFmpeg binaries are now optional at build time so the app can rely on runtime download when they are missing.
- Force YUV420p and Save Logs now control the real streaming behavior instead of acting as visual-only options.

### Fixed
- Loop Infinito and Duración máx. now apply correctly across online, file, folder, and highlights modes.
- Overlay streaming now tolerates sources without audio instead of failing on strict audio mapping.
- Audio/video sync was improved for long-running streams with explicit CFR video normalization and audio resampling.
- Highlights mode now waits for files to stabilize before enqueuing them and ignores duplicate watcher events.




## [2.0.2] - 2025

### Added
- Stream Key hidden by default with PasswordBox (OBS-style) + show/hide toggle button (??/??)
- GPU% metric in status bar using nvidia-smi for real-time GPU utilization
- Loop Infinito now works in online mode (restarts source when video ends)
- GPU vendor label shown next to Hardware Acceleration checkbox (NVIDIA/Intel/AMD/No GPU)
- PasswordBoxStyle for dark theme consistency

### Changed
- Audio Bitrate standardized to 160k AAC across all quality profiles (Twitch standard)
- Removed 4K profile (not practical for streaming use case)
- GPU polling runs on background thread every 2s with cached value (no UI freeze)
- All threading issues fixed: ConfigureAwait, Dispatcher.Invoke ? BeginInvoke, async init
- PerformanceCounter and preferences loading moved off UI thread for faster startup
- DetectHwEncoderAsync drains stdout/stderr with 10s timeout to prevent hangs
- nvidia-smi query drains stderr and has 2s kill timeout

### Fixed
- HW Acceleration: removed -hwaccel auto (caused DXVA2 filter incompatibility), GPU only used for encoding
- HW encoder: auto-detect GPU vendor, vendor-specific presets, fallback to libx264
- Video filters (-vf scale/pad) now work correctly with HW acceleration
- Pixel format always yuv420p for maximum compatibility
- Stream Key encrypted with DPAPI in favorites (was plain text)
- Favorites loading uses async file IO (was blocking UI thread)
- Source DisplayText fixed corrupted character
- Empty event handlers removed from XAML and code-behind
- History debounced (saves 3s after last change instead of every entry)
- History shows 100 entries in UI, persists last 20 to disk
- Logger integrated into FFmpeg flow for diagnostics
- AppData unified to CorilloStreamer (was split with StreamerPro)
- Old synchronous ExecuteFFmpeg methods removed

## [2.0.1] - 2025

### Added
- Complete UI redesign: dark premium dashboard matching professional mockup
- New color palette with tokens: BgPrimary (#0F1720), BgPanel (#141C26), AccentYellow (#F5B72E), etc.
- Custom CheckBox and RadioButton templates with dark theme and yellow accent
- Rounded button templates (PrimaryButton, DangerButton, BigPrimaryButton, BigDangerButton)
- StatusPill style for transmitting/stopped indicator
- BadgeStyle for version badge in header
- Auto-reconnect with exponential backoff for online streaming (max 5 attempts: 2s, 4s, 8s, 16s, 30s)
- Hardware encoder detection (h264_nvenc, h264_qsv, h264_amf) with automatic fallback
- Per-process CPU and memory tracking for FFmpeg (instead of system-wide)
- Circular buffer for stderr/stdout to prevent unbounded memory growth in long streams
- Keyframe interval (-g) set to 2 seconds for RTMP server compatibility
- Rate control: -maxrate and -bufsize for stable RTMP bitrate delivery
- FLV flags: -flvflags no_duration_filesize to suppress FFmpeg warnings
- DetectHwEncoderAsync helper for probing GPU encoder availability
- IsFFmpegProgressLine filter and AddToCircularBuffer utility methods
- Professional status bar with inline metrics (Bitrate, FPS, CPU, MEM, Speed)
- Server status indicator with connectivity and latency in header
- Action buttons column with Iniciar Stream and Detener plus live timer
- Typography tokens (TitleFontSize, SectionTitleFontSize, LabelFontSize, etc.)
- Dark scrollbar styles matching the theme
- SparklinePolyline style for real-time graphs
- Two-column layout: Config + Advanced Options side by side
- Profiles row with 6 pill buttons (480p, 720p, 1080p, 1080p60, 4K, Personalizado)
- Favorites and History sections with InputBg backgrounds
- Credits window with proper emoji rendering using XML character entities
- Comprehensive README with badges, screenshots, feature documentation

### Changed
- Window background updated to #0F1720
- Window width increased to 1080px for better breathing room
- Outer padding increased to 20px
- Card border radius standardized to 10px
- Input height standardized to 34px
- All font sizes aligned to design tokens (14px labels, 16px section titles, 26px title)
- Profile labels simplified (e.g. "1080p - Alto" instead of "1080p - 4500k")
- Header simplified: removed heavy CardShadow, added border
- Footer redesigned as single status bar with inline metrics and action buttons
- Credits footer text uses XML entities for cross-encoding compatibility
- ExecuteFFmpegAsync now uses WaitForExitAsync (native .NET 8) instead of 200ms polling loop
- Stderr UI dispatching reduced: progress lines (frame=, size=) are filtered out from history
- MessageBox after FFmpeg exit only shows last 30 non-progress error lines on non-zero exit code
- StringBuilders replaced with circular Queue buffers (max 200 lines) for memory efficiency
- HW acceleration now switches encoder to h264_nvenc with mapped NVENC presets
- BuildEncodingArguments includes -maxrate, -bufsize, -g, and -flvflags for RTMP optimization

### Fixed
- StreamTimeCompact timer now syncs with main StreamTime
- StartBig/StopBig buttons now properly enable/disable with stream state
- Heart and satellite emoji in CreditsWindow render correctly (XML char entities)
- Duplicate x:Name conflicts resolved (MetricBitrate, MetricFps, etc.)
- File encoding issues with emoji characters resolved
- CPU metric now tracks FFmpeg process specifically instead of system-wide PerformanceCounter
- Memory metric (MEM) now shows FFmpeg working set in real-time
- Online stream no longer silently dies on server disconnect (auto-reconnect)

## [1.5] - Previous
### Added
- Minimize to tray support and reliable tray icon lifecycle.
- App-level global exception handlers and safe shutdown cleanup.
- Process job assignment to ensure ffmpeg child processes are terminated if the app crashes.
- Shared HttpClient and limited concurrency for source validation.
- Non-blocking UI history updates and other stability improvements.
- Basic file logging to `%AppData%/CorilloStreamer/streamer.log`.
- Explicit disposal and unsubscription of tray menu handlers.

### FFmpeg binaries included

- ffmpeg.exe SHA256: `5AF82A0D4FE2B9EAE211B967332EA97EDFC51C6B328CA35B827E73EAC560DC0D`
- ffprobe.exe SHA256: `192A1D6899059765AC8C39764FC3148D4E6049955956DC2029F81F4BD6A8972D`

### Fixed
- Align "Loop" and "Random" checkboxes in folder mode UI.
- Ensure BUILD and version updated to 1.5.

### Notes
- Build target: .NET 8 (WPF)
- Binaries: ffmpeg.exe and ffprobe.exe are included as content and copied to output.

