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

1. Baja `live.corillo.streamerpro.streamDeckPlugin` (artefacto **streamer-pro-streamdeck-plugin** del CI «Stream Deck (SP4)»,
   o la versión publicada) y ábrelo con doble clic: Stream Deck lo instala. Requiere **Stream Deck 7.1 o más nuevo** en Windows 10/11.
2. En Stream Deck aparece la categoría **Streamer Pro** con 6 acciones: En vivo, Grabar, Clip, Escena, Micrófono y Volumen.
3. Pon una acción en una tecla, y en su panel de ajustes (Property Inspector) pega el **token** y deja el **puerto** (4466).
   Esos dos son del plugin entero: se ponen una vez. El punto verde dice «Conectado · SP4 4.0.0-…».

| Acción | Qué hace | Estado en la tecla |
|---|---|---|
| **En vivo** | SALIR EN VIVO; si ya está en vivo, TERMINAR con **dos toques en 5 s** («¿Terminar? Toca otra vez») | Roja mientras transmite, con el bitrate («EN VIVO 5.9 Mbps») y los cuadros perdidos si hay |
| **Grabar** | GRABAR / PARAR (el botón GRABAR de SP4) | Punto rojo y borde mientras graba |
| **Clip** | Guarda los últimos segundos (como Ctrl+Alt+C) | ✓ si se guardó; «Clips apagados» si no están prendidos en Ajustes |
| **Escena** | Cambia a la escena escogida (lista en el panel) | Naranja cuando es la que sale |
| **Micrófono** | Silencia / activa el micrófono (u otro canal escogido) | Tachado en rojo cuando está silenciado |
| **Volumen** | Tecla: sube o baja N dB (paso con signo, +2 de fábrica). Stream Deck +: la perilla gira el volumen y al apretarla o tocar la pantalla silencia | El canal y sus dB |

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

Al conectar SP4 manda `{"tipo":"hola","app":"Streamer Pro 4","version":"4.0.0-beta.6","protocolo":1}` y el último estado.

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

### Respuestas

```json
{"tipo":"respuesta","id":7,"ok":true,"escena":"Juego"}
{"tipo":"respuesta","id":8,"ok":false,"error":"no_encontrado","mensaje":"No hay una escena «Jeugo».","escenas":["Principal","Juego"]}
```

Errores: `json` (no es un objeto JSON), `comando_desconocido`, `parametro`, `no_listo` (el motor arrancando),
`ocupado`, `confirmar`, `no_salio` (con el motivo en `mensaje`), `no_encontrado`, `clips_apagados`, `limite`, `interno`.
`"ya": true` en una respuesta buena quiere decir que ya estaba así (p. ej. `grabar.iniciar` grabando).

### Estado (SP4 → cliente)

Se manda entero cada vez que algo cambia (mientras haya algún cliente se revisa cada 0.4 s; si nada cambió, no se manda nada):

```json
{"tipo":"estado","listo":true,"vivo":"en_vivo","en_vivo":true,"grabando":false,"boton_grabar":false,
 "clips":true,"clips_guardados":2,"escena":"Juego","escenas":["Principal","Juego"],"mic_silenciado":false,
 "canales":[{"id":"…","nombre":"Micrófono","db":-3.2,"silenciado":false,"mic":true}],
 "kbps":5980,"perdidos":0,"perdidos_pct":0.0}
```

`vivo`: `inactivo`, `conectando`, `en_vivo`, `reconectando` o `terminando`. `db` es `null` para −∞.

### SALIR EN VIVO y TERMINAR

- **Salir**: el comando corre el mismo método que el botón (`MainWindow.StartLiveCheckedAsync`): primero la sugerencia de
  la prueba de conexión (una vez al día si nunca se probó; desde la botonera SP4 se trae al frente para que se vea, y si
  se escoge «Probar ahora» no se sale: error `no_salio`), y luego todas las revisiones de `StartLiveAsync` (clave,
  servidor, vertical…). Si algo falta, `no_salio` con el mismo aviso que muestra la app.
- **Terminar**: en la app el botón pregunta «¿Terminar la transmisión?». Desde la botonera, el primer `vivo.terminar`
  **no termina**: responde `error: "confirmar"` con `confirmacion` (código de un solo uso) y `segundos: 5`. Solo un
  `vivo.terminar` con ese código, antes de 5 s, termina. Cada código nuevo invalida al anterior, y el código es de la transmisión que estaba al aire: si esa termina o empieza otra, ya no vale. Lo exige SP4, así que
  ningún cliente se lo puede saltar. El plugin lo muestra como «¿Terminar? Toca otra vez».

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
     con la segunda pulsación sí;
   - SP4 mide 30 s más con ese cliente conectado, lo apaga en Ajustes (y revisa que el puerto se cierre);
   - ffprobe de la grabación y el clip que pidió el cliente.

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
