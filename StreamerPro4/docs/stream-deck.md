# Stream Deck y botoneras (control local)

Streamer Pro 4 se puede controlar desde un **Stream Deck** (físico, **Virtual Stream Deck** o Stream Deck +) con el
plugin oficial de Streamer Pro, y desde cualquier programa que hable el protocolo de abajo.

- **Apagado de fábrica.** Sin la opción prendida no hay servidor, no se abre ningún puerto y no se mira nada (costo cero).
- **Solo esta PC**: escucha en `127.0.0.1`, nunca en la red.
- **Con token**: lo genera SP4; se ve, se copia y se regenera en Ajustes.
- **Una página web no puede controlarlo**: cualquier conexión con cabecera `Origin` se rechaza (los navegadores siempre la mandan).
- Lo que se hace desde la botonera pasa por **lo mismo que los botones de la app** (no hay una segunda lógica de
  transmisión, grabación ni clips). SALIR EN VIVO tiene las mismas revisiones; TERMINAR pide confirmación.

## Prenderlo

Ajustes → **Stream Deck y botoneras** → «Permitir control desde Stream Deck y otras botoneras» → Guardar.

| Campo | De fábrica | Notas |
|---|---|---|
| Puerto | `4466` | 1024–65535. Si otro programa lo usa, SP4 lo dice en la actividad y en Ajustes. |
| Token | se genera al prenderlo | 32 caracteres al azar. Se guarda cifrado con DPAPI (como las claves). «Regenerar» vale al guardar. |

Debajo dice «Escuchando en 127.0.0.1:4466 · conectados: N».

## Instalar el plugin

1. Desde la beta 12 viene incluido (`complementos\` junto al .exe): Ajustes → **Stream Deck y botoneras** → «Instalar en mi
   Stream Deck». Lo abre en el programa de Elgato, prende el control y copia el token; falta pegarlo en el plugin y «Guardar».
   Después de actualizar SP4 se toca otra vez para poner el plugin al día.
   También se puede bajar `live.corillo.streamerpro.streamDeckPlugin` del release de GitHub (desde la beta 7 va junto al zip;
   o el artefacto **streamer-pro-streamdeck-plugin** del CI «Stream Deck (SP4)») y ábrelo con doble clic: Stream Deck lo instala. Requiere **Stream Deck 7.1 o más nuevo** en Windows 10/11.
   Stream Deck solo instala encima un plugin con versión **mayor** (con la misma, el doble clic no hace nada). Por eso
   `tools/version.mjs` la pone sola en cada build, monótona igual que la app: la etiqueta `v4.0.0-beta.B` → `4.0.B.0`; la
   final `v4.0.0` → `4.0.1999.0` (encima de todas sus betas); una rama después de la última etiqueta (`git describe`) →
   la de esa etiqueta con la corrida al final (después de beta.6: `4.0.6.<corrida>`, entre beta.6 y beta.7); sin
   etiquetas v4, `0.2.<corrida>.0`. Pruebas: `node --test tools/version.test.mjs`. El CI revisa la que lleva el paquete.
2. En Stream Deck aparece la categoría **Streamer Pro** con 14 acciones: En vivo, Grabar, Clip, Marcador, Pausar grabación,
   Replay, Destino, Anuncio, Captura, Escena, Micrófono / canal, Volumen, Fuente y LUT.
3. Pon una acción en una tecla, y en su panel de ajustes (Property Inspector) pega el **token** y deja el **puerto** (4466).
   Esos dos son del plugin entero: se ponen una vez. El punto verde dice «Conectado · SP4 4.0.0-…».

| Acción | Qué hace | Estado en la tecla |
|---|---|---|
| **En vivo** | SALIR EN VIVO; si ya está en vivo, TERMINAR con **dos toques en 5 s** («¿Terminar? Toca otra vez») | Roja mientras transmite, con el bitrate («EN VIVO 5.9 Mbps») y los cuadros perdidos si hay |
| **Grabar** | GRABAR / PARAR (el botón GRABAR de SP4) | Punto rojo y borde mientras graba |
| **Clip** | Guarda los últimos segundos (como Ctrl+Alt+C) | ✓ si se guardó; «Clips apagados» si no están prendidos en Ajustes |
| **Marcador** | Marca el momento (como Ctrl+Alt+M; ver [Marcadores](#marcadores)) | Apagada (gris) sin nada que marcar; naranja con borde en vivo o grabando, con «MARCAR · N marcas» de la sesión. Al marcar destella 2 s con «✓ 00:12:34» (también si se marcó con el teclado); sin nada que marcar dice «Nada que marcar» |
| **Pausar grabación** | Pausa / reanuda el archivo que se graba ([ver límite](#más-acciones)) | Fondo naranja «EN PAUSA»; «PAUSA (sin grabar)», «PAUSA (no se puede)» si usa el codificador del stream |
| **Replay** (antes «Clips sí / no») | El botón REPLAY: los últimos segundos listos aunque no se transmita ni se grabe; grabando, no corta el archivo | Gris «apagado»; naranja con borde «listo» |
| **Destino** | El switch de un destino escogido en el panel (Corillo, Twitch… o el vertical). En vivo no se cambia | Gris «apagado»; naranja con borde «prendido» |
| **Anuncio** | Saca el [anuncio](#más-acciones) que toca (se turnan), o uno fijo escogido en el panel, y se va solo; si está puesto, lo quita. También se puede escoger otro estilo | «ANUNCIO» o el nombre del fijo; borde naranja y «QUITAR» mientras está en pantalla |
| **Captura** | Foto del lienzo de programa en PNG (horizontal y vertical si hay) | «✓ PNG» 2 s |
| **Escena** | Cambia a la escena escogida (lista en el panel) | Naranja cuando es la que sale |
| **Micrófono / canal** | Silencia / activa el micrófono, o **cualquier canal** escogido en el panel (el mismo UUID y ajuste `canal` de antes: las teclas puestas siguen igual) | Tachado en rojo cuando está silenciado; con otro canal, su nombre |
| **Volumen** | Tecla: sube o baja N dB (paso con signo, +2 de fábrica). Stream Deck +: la perilla gira el volumen y al apretarla o tocar la pantalla silencia | El canal y sus dB |
| **Fuente** | Muestra / oculta una fuente (el ojo de la lista). En el panel: escena (o «La que sale») y fuente | Ojo naranja con borde «visible»; tachado gris «oculta» |
| **LUT** | Pone en una fuente el LUT escogido (incluidos y favoritos de la galería); si ya lo tiene, lo quita. «Sin LUT» lo quita | Fondo naranja «puesto» |

Sin SP4 abierto (o con el control apagado) las teclas dicen «SP4 apagado»; con el token malo, «Token malo». El plugin
vuelve a intentar solo (1 s, 2 s… hasta 10 s; con el token malo cada 15 s).

## Protocolo (versión 1)

WebSocket en `ws://127.0.0.1:<puerto>/`, mensajes de texto JSON (UTF-8, máximo 16 KB, sin binario).

### Conexión

La petición de WebSocket tiene que traer:

- `Authorization: Bearer <token>` → si falta o no es igual: **401**.
- **Ninguna** cabecera `Origin` → si viene (cualquier valor, aunque el token sea bueno): **403**.
- `Host: 127.0.0.1:<puerto>` o `localhost:<puerto>` → otro: **403** (contra DNS rebinding).
- Máximo 8 clientes a la vez (**503**), y 20 comandos por segundo por cliente (los de más reciben el error `limite`).

Al conectar SP4 manda `{"tipo":"hola","app":"Streamer Pro 4","version":"4.0.0-beta.7","protocolo":1}` y el último estado.

### Comandos (cliente → SP4)

```json
{"id": 7, "comando": "escena", "escena": "Juego"}
```

`id` es opcional (número o texto) y vuelve igual en la respuesta.

| Comando | Parámetros | Qué hace |
|---|---|---|
| `estado` | — | Responde con `"estado": {…}` |
| `vivo.iniciar` | — | SALIR EN VIVO con las revisiones del botón (ver abajo). Responde cuando empieza a conectar |
| `vivo.terminar` | `confirmacion` (texto) | TERMINAR con confirmación (ver abajo) |
| `grabar.iniciar` / `grabar.parar` / `grabar.alternar` | — | El botón GRABAR |
| `clip` | — | «Guardar clip» (error `clips_apagados` si no hay clips activos) |
| `escena` | `escena` (nombre) | Cambia de escena. Si no existe: `no_encontrado` con la lista en `escenas` |
| `mic.silenciar` / `mic.activar` / `mic.alternar` | `canal` (opcional: id o nombre) | Sin `canal`, el primer micrófono del mezclador |
| `volumen` | `canal` (id o nombre), `paso_db` (−20…20, sin 0) | Mueve el deslizador. Desde −∞ sube a −40 dB; por debajo de −60 dB queda en −∞ |
| `grabar.pausar` / `grabar.reanudar` / `grabar.pausa` | — | Pausa / reanuda todas las grabaciones de archivo. `sin_grabacion` si no se graba; `no_pausa` si alguna usa el codificador de la transmisión o libobs no lo permite |
| `clips.prender` / `clips.apagar` / `clips.alternar` | — | Cambia «Clips con tecla» (Ajustes) y pone el plan de grabación: si ya se graba, el búfer se prende o apaga **sin cortar el archivo** |
| `fuente.mostrar` / `fuente.ocultar` / `fuente.alternar` | `fuente` (id o nombre), `escena` (opcional) | Sin `escena`: primero la que sale, luego las demás. `no_encontrado` si no está |
| `replay.prender` / `replay.apagar` / `replay.alternar` | — | El botón REPLAY: prende el búfer sin transmitir ni grabar, o lo apaga |
| `destino.prender` / `destino.apagar` / `destino.alternar` | `destino` (id de la lista `destinos`, o `vertical`) | El switch del destino. En vivo: `ocupado` |
| `anuncio.mostrar` / `anuncio.quitar` / `anuncio.alternar` | Al sacarlo, opcionales: `anuncio` (id de la lista `anuncios`; sin él, el que toca) y `estilo` (`franja`, `tarjeta`, `logo` o `qr`) | Saca el anuncio o lo despide con su salida. Con otro puesto, `alternar` cambia al que se pide. `no_encontrado` si ese anuncio ya no está |
| `captura` | — | PNG del lienzo horizontal (y del vertical si existe) en la carpeta de grabaciones: «Captura horizontal 2026-12-20 21-30-05.png». Responde `archivos` (`lienzo`, `archivo`, `ancho`, `alto`, `ms`) |
| `lut` | `fuente` (id o nombre), `lut` (id; `""` = quitarlo), `escena` (opcional) | Solo los LUT de la lista `luts` del estado (los incluidos y los favoritos que existen): la botonera no puede hacer que libobs abra otro archivo (`no_encontrado`). En una fuente sin imagen: `parametro` |
| `marcador` (o `marker`) | — | Marca el momento. Responde `marcador` (número en la sesión), `hora` («00:12:34»), `segundos` y `archivos` (`tipo`: `transmision`/`horizontal`/`vertical`, `archivo`, `hora`, `segundos`). Sin estar en vivo ni grabando: `nada_que_marcar` |

### Respuestas

```json
{"tipo":"respuesta","id":7,"ok":true,"escena":"Juego"}
{"tipo":"respuesta","id":8,"ok":false,"error":"no_encontrado","mensaje":"No hay una escena «Jeugo».","escenas":["Principal","Juego"]}
```

Errores: `json` (no es un objeto JSON), `comando_desconocido`, `parametro`, `no_listo` (el motor arrancando),
`ocupado`, `confirmar`, `no_salio` (con el motivo en `mensaje`), `no_encontrado`, `clips_apagados`, `nada_que_marcar`,
`sin_grabacion`, `no_pausa`, `limite`, `interno`.
`"ya": true` en una respuesta buena quiere decir que ya estaba así (p. ej. `grabar.iniciar` grabando).

### Estado (SP4 → cliente)

Se manda entero cada vez que algo cambia (mientras haya algún cliente se revisa cada 0.4 s; si nada cambió, no se manda nada):

```json
{"tipo":"estado","listo":true,"vivo":"en_vivo","en_vivo":true,"grabando":false,"boton_grabar":false,
 "clips":true,"clips_guardados":2,"escena":"Juego","escenas":["Principal","Juego"],"mic_silenciado":false,
 "canales":[{"id":"…","nombre":"Micrófono","db":-3.2,"silenciado":false,"mic":true}],
 "kbps":5980,"perdidos":0,"perdidos_pct":0.0,"marcadores":2,"ultimo_marcador":"00:12:34",
 "pausado":false,"pausa_posible":true,"clips_prendidos":true,
 "fuentes":[{"id":"…","nombre":"Cámara","escena":"Juego","visible":true,"visual":true,"lut":"incluido:calido"}],
 "luts":[{"id":"incluido:calido","nombre":"Cálido"}],
 "destinos":[{"id":"twitch","nombre":"Twitch","prendido":true},{"id":"vertical","nombre":"Vertical","prendido":false}],
 "anuncio":false,"anuncio_id":null,"anuncios":[{"id":"ab12cd34","nombre":"Mi estudio","estilo":"franja"}]}
```

`vivo`: `inactivo`, `conectando`, `en_vivo`, `reconectando` o `terminando`. `db` es `null` para −∞. `marcadores`: cuántos
van en la sesión (vuelve a 0 cuando empieza otra transmisión o grabación con nada activo); `ultimo_marcador`: la hora del
último, o `null`. `fuentes`: cada fuente de cada escena (una fuente en dos escenas sale dos veces); `visual` = tiene imagen
(puede llevar LUT). `luts`: los incluidos y los favoritos de la galería que existen (la lista se rehace solo si cambian
los favoritos o el idioma; no se mira el disco en cada estado).

### SALIR EN VIVO y TERMINAR

- **Salir**: el comando corre el mismo método que el botón (`MainWindow.StartLiveCheckedAsync`): primero la sugerencia de
  la prueba de conexión (una vez al día si nunca se probó; desde la botonera SP4 se trae al frente para que se vea, y si
  se escoge «Probar ahora» no se sale: error `no_salio`), y luego todas las revisiones de `StartLiveAsync` (clave,
  servidor, vertical…). Si algo falta, `no_salio` con el mismo aviso que muestra la app.
- **Terminar**: en la app el botón pregunta «¿Terminar la transmisión?». Desde la botonera, el primer `vivo.terminar`
  **no termina**: responde `error: "confirmar"` con `confirmacion` (código de un solo uso) y `segundos: 5`. Solo un
  `vivo.terminar` con ese código, antes de 5 s, termina. Cada código nuevo invalida al anterior, y el código es de la transmisión que estaba al aire: si esa termina o empieza otra, ya no vale. Lo exige SP4, así que
  ningún cliente se lo puede saltar. El plugin lo muestra como «¿Terminar? Toca otra vez».

## Marcadores

Pedido de Marcos (20-dic): «me falta un botón para marcar las escenas que son chéveres; si pasa algo, le doy y lo marco».

- **Cómo**: la tecla global **Ctrl+Alt+M** (funciona con el juego enfocado), el botón **Marcador** del Stream Deck o el
  comando `marcador`. Los tres pasan por lo mismo (`StudioViewModel.MarkAsync`).
- **Cuándo**: en vivo o grabando. Si no hay nada, no se escribe nada y se dice «No hay nada que marcar» (en la actividad
  y en la tecla). La tecla global **solo se registra en vivo o grabando** (como la de clips): fuera de eso no se le roba
  a ningún programa. Si otro programa ya la tiene, se avisa una vez y queda el botón del Stream Deck.
- **Cambiar la tecla**: Ajustes → Stream Deck y botoneras → «Tecla para marcar un momento». Ctrl, Alt o Win con una
  letra, un número o F1–F24 (`Ctrl+Shift+K`, `Win+F5`); **F13–F24 pueden ir solas** (las mandan las botoneras baratas y
  ningún teclado las tiene). Vacía = sin tecla. No puede ser Ctrl+Alt+C (la de clips). Funciona aunque el control
  local esté apagado.
- **Qué queda** (todo en la carpeta de grabaciones, de fábrica `Videos\Streamer Pro`):
  - **Grabando**: al lado de cada archivo, uno con el mismo nombre y `.marcadores.txt`
    («Horizontal 2026-12-20 21-30-05.marcadores.txt», «Vertical …»), con la hora **relativa al inicio de esa grabación**
    (el horizontal y el vertical tienen cada uno la suya). Un renglón por marcador:
    ```
    00:00:12  Marcador 1
    00:12:34  Marcador 2
    ```
    Es el formato de los capítulos de YouTube y se busca a mano en cualquier reproductor o editor.
  - **Capítulos en el MP4**: cada marcador también entra como capítulo («Marcador N») dentro del MP4 (`add_chapter` de
    `mp4_output`, OBS 30.2+). libobs lo guarda en memoria y lo escribe al cerrar el archivo: no toca el video. libobs agrega por su cuenta un
    capítulo «Iniciar» en el segundo 0 y uno de cierre («Dummy») al final del archivo (así lo lee ffprobe; falta ver
    si algún reproductor lo enseña). Medido en el CI (runs 50704865883 y 50705641836): cada capítulo cae 0.07–0.3 s
    después de la hora del .txt (el .txt va en segundos completos, hacia abajo). Un marcador en el último instante antes de
    parar (medido: 20 ms antes) queda en el .txt pero no como capítulo: libobs no guarda un capítulo sin cuadros
    después. Los ve el
    reproductor que lea capítulos de MP4 (p. ej. VLC: Reproducción → Capítulo); qué editores los importan falta probarlo en la PC. Si alguna vez se graba con `ffmpeg_muxer`, queda solo el .txt.
  - **En vivo sin grabar**: «Transmisión 2026-12-20 21-30-05.marcadores.txt» (la fecha y hora en que salió al aire), con
    la hora **relativa a cuando salió al aire** (la misma del reloj de la app). Si después se empieza a grabar en esa
    misma transmisión, ese archivo sigue recibiendo los marcadores además del de la grabación.
- **Número**: «Marcador N» cuenta en la sesión (de que empieza a transmitir o grabar hasta que no queda nada activo):
  el mismo marcador lleva el mismo número en el horizontal, el vertical y la transmisión.
- **Aviso en la app**: «Marcador 2 · 00:12:34» en la actividad (la hora de la transmisión si está en vivo; si no, la de la grabación).
- **Costo**: ninguno mientras no se marca. No hay temporizadores ni se procesa video: al empezar a grabar o a transmitir se
  guarda un número (`Stopwatch`), y al marcar se resta y se escribe un renglón (fuera del hilo de la interfaz). La hora
  de la grabación cuenta desde que arrancó su salida en libobs: puede ir unas décimas por delante del archivo; el capítulo
  del MP4 sí es exacto.
- **Siguiente paso (necesita el sí de Marcos, toca el servidor)**: capítulos en los VODs de Corillo con los marcadores de
  la transmisión, y un clip automático en el servidor alrededor de cada marcador.

## Más acciones

Aprobadas por Marcos el 20-dic. Todas usan lo que ya hace la app, sin una segunda lógica:

| Acción | Usa | Tecla global (Ajustes → Stream Deck y botoneras → «Otras teclas») |
|---|---|---|
| Pausar / reanudar grabación | `obs_output_pause` sobre la salida de la grabación (`ObsRecorder.Pause`) | sí, sin asignar de fábrica |
| Clips sí / no | el mismo ajuste «Clips con tecla» y el plan de grabación (`ApplyRecordPlanAsync`) | sí, sin asignar |
| Silenciar micrófono / canal | el botón del mezclador (`AudioChannelVM.Muted`) | sí, sin asignar (el primer micrófono; otro canal, desde el Stream Deck) |
| Anuncio en pantalla | el botón ANUNCIO (`StudioViewModel.ToggleAd`); lo que dice se pone en la rueda del lado | sí, sin asignar |
| Captura del lienzo | el mismo cuadro que copia el autotest (`GrabCanvas` / `ObsCanvas.Grab`) y PNG de WPF | sí, sin asignar |
| Mostrar / ocultar fuente | el ojo de la lista de fuentes (`SourceVM.Visible`) | **no**: hay que escoger escena y fuente, y eso se hace en el panel del Stream Deck |
| LUT de una fuente | la galería (`ApplyLut` / `RemoveLut`) | **no**: hay que escoger fuente y LUT (en el panel del Stream Deck) |

- **Teclas**: ninguna de fábrica (la de marcar, Ctrl+Alt+M, ya estaba). Se escriben como la de marcar (`Ctrl+Alt+P`, `F13`…).
  No se pueden repetir ni ser Ctrl+Alt+C (Ajustes no guarda y lo dice). Solo existe la que se asigna; al borrarla se
  suelta. Si otro programa la tiene, se avisa una vez en la actividad.
- **Pausar: límite de libobs.** libobs pausa el **codificador** entero. Si la grabación usa el codificador de la
  transmisión («Grabar al salir en vivo», o GRABAR prendido después de salir en vivo), pausarla pausaría el stream: SP4
  dice que no (`no_pausa`, «empieza a grabar con GRABAR antes de salir en vivo»), igual que OBS. Con codificador propio
  (GRABAR sin transmitir, o antes de salir) sí se pausa; los clips de ese mismo codificador también se detienen mientras.
  `mp4_output` y `ffmpeg_muxer` lo permiten (`obs_output_can_pause`, se pregunta una vez por grabación). Los marcadores
  descuentan la pausa (un marcador en pausa queda donde se pausó) y el capítulo del MP4 también.
- **Clips sí / no a mitad de una grabación**: antes, cambiar los clips rehacía el grabador y cortaba el archivo. Ahora el
  búfer se apaga (`DropClips`) o se prende (`StartClips`) sobre el mismo codificador y el archivo sigue (lo revisa el CI:
  el marcador después de apagar/prender va al mismo archivo). Al prender vuelve al lienzo que estaba escogido antes.
- **Captura**: copia un cuadro del lienzo (detiene el hilo de gráficos lo que tarda la copia) y comprime el PNG fuera de
  la interfaz. El tiempo de cada una sale en la respuesta (`ms`) y en el registro.
- **Costo**: ninguno si no se usan (sin temporizadores). Con un cliente conectado, el estado lleva además `fuentes` y
  `luts` (se arma cada 0.4 s y se manda solo si cambió); lo mide «prendido con cliente» del CI.

## Seguridad, en corto

| Amenaza | Qué la para |
|---|---|
| Otra PC en la red | Solo `127.0.0.1` (probado: la IP de la red no conecta) |
| Una página web abierta en el navegador | Cabecera `Origin` → 403, aunque adivine el puerto y el token |
| DNS rebinding | `Host` tiene que ser 127.0.0.1/localhost con el puerto |
| Otro programa de la PC sin el token | 401 (comparación de tiempo constante; 250 ms de espera por intento) |
| Cliente trabado o abusivo | 16 KB por mensaje, 20 comandos/s, cola de salida limitada (si no lee, se cierra), 8 clientes, y como mucho 4 conexiones a medio saludo (las demás se cierran al aceptarlas) |
| Terminar sin querer | Confirmación de dos toques exigida por SP4, amarrada a la transmisión que estaba al aire (si esa termina o empieza otra, el código ya no vale) |

El token vive cifrado con DPAPI en `ajustes.json`; en el plugin lo guarda Stream Deck en sus ajustes globales (en la
misma PC). El plugin nunca lo escribe en su registro (nivel `info`, sin `trace`).

## Qué probó el CI

Workflow **Stream Deck (SP4)** (`.github/workflows/streamdeck.yml`):

1. **plugin** (Ubuntu): `npm ci`, tipos estrictos, `rollup`, `streamdeck validate` y `streamdeck pack` → artefacto
   `streamer-pro-streamdeck-plugin` con el `.streamDeckPlugin`.
2. **punta-a-punta** (Windows, SP4 real con libobs 33.0.3):
   - las pruebas xUnit (`ControlTests.cs`: JSON roto, comando desconocido, parámetros, token malo o ausente, Origin, Host,
     confirmación vencida o repetida, límite por segundo, mensajes binarios y gigantes, solo loopback);
   - SP4 con `--autotest --control` (`Services/AutoTestControl.cs`): mide 30 s con el control **apagado** (y revisa que el
     puerto esté cerrado), lo prende **en Ajustes** como una persona, mide 30 s escuchando sin clientes, deja `control.json`
     y espera al cliente;
   - el cliente (`streamdeck/tools/prueba-control.mjs`, con el **mismo** `cliente.ts` del plugin) revisa los rechazos (sin
     token, token malo, Origin, Host), errores de protocolo, escena, mic, volumen ±3 dB, grabar → clip → parar, y en vivo
     a un MediaMTX local: el estado trae el bitrate, TERMINAR sin confirmar / con un código falso / con el viejo no termina,
     con la segunda pulsación sí; **marcadores**: sin nada activo `nada_que_marcar` (también `marker`), grabando marca dos
     veces a 3 s, revisa que entre los dos pasó lo mismo que en su reloj (±0.5 s), el estado (`marcadores`,
     `ultimo_marcador`) y, al parar, que el `.marcadores.txt` tenga los 2 renglones con las horas que respondió SP4; en
     vivo sin grabar, que vaya al archivo de la transmisión;
   - SP4 mide 30 s más con ese cliente conectado; luego **graba 30 s sin marcar y 30 s marcando cada segundo** (medida
     de CPU y memoria) y revisa que el .txt tenga un renglón por marcador, en orden; lo apaga en Ajustes (y revisa que el
     puerto se cierre);
   - **más acciones** (el mismo cliente): silenciar otro canal, ocultar/mostrar una fuente (por nombre y por id), una
     que no existe, LUT puesto/quitado, un archivo fuera de la lista rechazado, LUT en una fuente sin imagen, captura
     (lee el encabezado del PNG: ancho y alto del lienzo), pausar sin grabar, clips sí/no sin grabar; y una grabación
     con pausa de 3 s (el marcador en pausa queda donde se pausó, el siguiente cuenta solo lo grabado) y clips
     apagados/prendidos a mitad sin cortar el archivo;
   - **teclas globales de verdad**: SP4 asigna en Ajustes captura (Ctrl+Alt+F9) y pausa (Ctrl+Alt+F10), las aprieta con
     `keybd_event` junto con Ctrl+Alt+M grabando, revisa que hicieron lo suyo, las borra y revisa que ya no hacen nada;
   - ffprobe de las grabaciones y el clip: que se lean enteros, que los **capítulos «Marcador N» del MP4 sean tantos como
     los renglones del .txt** y que cada uno caiga en el mismo segundo que su renglón.

### Medida de rendimiento

Run [50690752709](https://github.com/marcosstgo/Streamer/actions/runs/50690752709) (commit `d7a8a8a`, runner de Windows de
GitHub, sin GPU: SP4 codificando con x264 y el video de prueba, 30 s cada medida, una detrás de la otra en el mismo proceso):

| Control | CPU prom. | CPU máx. | Memoria (working set) prom. | Privada prom. | Hilos | Cuadros |
|---|---|---|---|---|---|---|
| Apagado (de fábrica) | 71.3 % | 78.5 % | 241.1 MB | 158.0 MB | 40 | 30 fps |
| Prendido, sin clientes | 71.2 % | 76.2 % | 253.7 MB | 168.5 MB | 41 | 30 fps |
| Prendido, 1 cliente conectado | 69.3 % | 76.2 % | 278.1 MB | 173.2 MB | 39 | 30 fps |

- **CPU**: sin diferencia (dentro del ruido; casi todo es x264).
- **Memoria**: sube 10–15 MB de memoria privada entre la primera y la última medida. Las tres corren en orden en el mismo
  proceso, así que incluye lo que la app crece sola al abrir Ajustes y grabar (en la medida «con cliente» ya grabó y
  guardó un clip). El servidor en sí: un `TcpListener`, un hilo de espera y, por cliente, un búfer de 16 KB y una cola.
  Falta medirlo en la PC de Marcos, en el mismo orden y al revés, para separar las dos cosas.
- Cliente: 30 de 30 revisiones bien, 18 comandos atendidos, 5 conexiones rechazadas, grabación (11.7 s) y clip (8.1 s)
  H.264 1280×720 sin errores en ffprobe; el puerto queda cerrado al apagarlo.

## Para desarrollar el plugin

```bash
cd StreamerPro4/streamdeck
npm ci
npm run build          # plugin (rollup) + build/cliente.js para la prueba
npm run iconos         # vuelve a generar los SVG/PNG desde tools/iconos.mjs
npm run validar
npm run empaquetar     # dist/live.corillo.streamerpro.streamDeckPlugin
npx streamdeck link live.corillo.streamerpro.sdPlugin   # en la PC con Stream Deck, para probar sin empaquetar
```

El UUID `live.corillo.streamerpro` (y los de las acciones, `live.corillo.streamerpro.<acción>`) **no se cambia nunca**:
Stream Deck identifica las teclas puestas por ese UUID.
