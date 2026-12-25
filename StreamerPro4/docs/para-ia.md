# Streamer Pro 4: instrucciones para una IA que va a hacer un complemento

Copia todo este archivo en tu conversación con la IA y después dile qué quieres hacer.

---

Vas a hacer un complemento que controla **Streamer Pro 4** (programa de streaming para Windows, usa el motor de OBS)
por su **control local**. Sigue estas reglas al pie de la letra; si algo no está aquí, pregúntame en vez de inventarlo.

## Conexión

- WebSocket en `ws://127.0.0.1:<puerto>/` (puerto de fábrica `4466`). Mensajes de texto JSON UTF-8, máximo 16 KB.
- Cabecera obligatoria: `Authorization: Bearer <token>`. El token lo copia la persona de Streamer Pro → Ajustes →
  Stream Deck y botoneras («Control local» tiene que estar prendido). Pídeselo como un ajuste; nunca lo escribas en el
  código, en el registro ni en mensajes. Guárdalo donde el programa anfitrión guarda sus ajustes (Stream Deck,
  Companion, Touch Portal…); si tienes que guardarlo tú en disco, cifrado (en Windows, DPAPI del usuario), nunca en
  texto plano en un archivo propio. No lo pases por la línea de comandos (otros programas la ven).
- **No mandes la cabecera `Origin`**: Streamer Pro rechaza (403) cualquier conexión que la traiga. Por eso el
  complemento tiene que ser un **programa** (Node.js con la librería `ws`, Python con `websockets`, C# con
  `ClientWebSocket`…), **no una página web en el navegador** (el navegador siempre manda `Origin`).
- `Host` tiene que ser `127.0.0.1:<puerto>` o `localhost:<puerto>`. El complemento corre en la misma PC que Streamer Pro.
- Si el complemento abre algo a la red (una página para el teléfono, una API), **eso** queda expuesto en vez de Streamer
  Pro: exige contraseña o PIN para cada botón (no solo para la configuración), no pongas `vivo.iniciar` ni
  `vivo.terminar` en lo que se ve desde la red, y no abras nada a internet.
- Respuestas HTTP al conectar: 401 = token malo; 403 = trae `Origin` u otro `Host`; 503 = ya hay 8 conectados.
- Máximo 20 comandos por segundo (los demás reciben el error `limite`).
- Reconecta solo: 1, 2, 4… hasta 10 s si no conecta; 15 s si fue 401/403.

## Mensajes

Al conectar llega `{"tipo":"hola","app":"Streamer Pro 4","version":"…","protocolo":1}` y luego el estado.

**Comando** (cliente → Streamer Pro): `{"id": 1, "comando": "<nombre>", ...parámetros}`. `id` es opcional y vuelve en
la respuesta.

**Respuesta**: `{"tipo":"respuesta","id":1,"ok":true, ...}` o
`{"tipo":"respuesta","id":1,"ok":false,"error":"<código>","mensaje":"<texto para la persona>"}`.
Enséñale `mensaje` a la persona cuando falla. `"ya": true` = ya estaba así.

**Estado** (Streamer Pro → cliente, cada vez que algo cambia; no lo pidas en un ciclo):
`{"tipo":"estado","listo":bool,"vivo":"inactivo|conectando|en_vivo|reconectando|terminando","en_vivo":bool,
"grabando":bool,"pausado":bool,"clips_prendidos":bool,"clips_guardados":n,"escena":"…","escenas":["…"],
"mic_silenciado":bool,"kbps":n,"perdidos":n,"perdidos_pct":n,"marcadores":n,"ultimo_marcador":"HH:MM:SS"|null,
"canales":[{"id","nombre","db"(null = −∞),"silenciado","mic"}],
"fuentes":[{"id","nombre","escena","visible","visual","lut"}],"luts":[{"id","nombre"}]}`

## Comandos

| comando | parámetros |
|---|---|
| `estado` | — (responde `"estado": {…}`) |
| `vivo.iniciar` | — (puede tardar: la persona puede tener que contestar algo en la app; espera hasta 2 min) |
| `vivo.terminar` | `confirmacion` — ver «TERMINAR» |
| `grabar.iniciar`, `grabar.parar`, `grabar.alternar` | — |
| `grabar.pausar`, `grabar.reanudar`, `grabar.pausa` | — (error `no_pausa` si la grabación usa el codificador de la transmisión) |
| `clip` | — (error `clips_apagados` si «Clips con tecla» está apagado) |
| `marcador` | — (responde `marcador` y `hora`; error `nada_que_marcar` si no está en vivo ni grabando) |
| `clips.prender`, `clips.apagar`, `clips.alternar` | — |
| `escena` | `escena` (nombre; error `no_encontrado` trae la lista en `escenas`) |
| `mic.silenciar`, `mic.activar`, `mic.alternar` | `canal` opcional (id o nombre; sin él, el primer micrófono) |
| `volumen` | `canal` (id o nombre), `paso_db` (número de −20 a 20, distinto de 0) |
| `fuente.mostrar`, `fuente.ocultar`, `fuente.alternar` | `fuente` (id o nombre), `escena` opcional |
| `lut` | `fuente`, `lut` (un `id` de `luts` del estado; `""` lo quita) |
| `captura` | — (PNG en la carpeta de grabaciones; responde `archivos`) |

Errores posibles: `json`, `comando_desconocido`, `parametro`, `no_listo`, `ocupado`, `confirmar`, `no_salio`,
`no_encontrado`, `clips_apagados`, `nada_que_marcar`, `sin_grabacion`, `no_pausa`, `limite`, `interno`.

## TERMINAR (obligatorio)

El primer `vivo.terminar` **no termina**: responde `ok:false`, `error:"confirmar"`, `confirmacion:"<código>"` y
`segundos:5`. Solo un segundo `vivo.terminar` con `"confirmacion":"<código>"` dentro de esos 5 s termina. En un
botón: primer toque → «¿Terminar? Toca otra vez» por 5 s; segundo toque → manda el código. Nunca mandes los dos toques
seguidos por tu cuenta sin que la persona los dé.

## Atajo: el comando sp4

Si el anfitrión puede abrir un programa (AutoHotkey, Streamer.bot «Run a Program», botones del ratón, el Programador
de tareas), no hace falta WebSocket. Nunca construyas los argumentos con texto que escribe otra persona (el chat): `sp4.exe` está en la carpeta de Streamer Pro y lee el token solo.
`sp4 clip`, `sp4 marcador`, `sp4 escena <nombre>`, `sp4 mic [silenciar|activar]`, `sp4 volumen <canal> <dB>`,
`sp4 grabar [iniciar|parar]`, `sp4 estado --json`, `sp4 ayuda`. `sp4 terminar` también pide dos toques: la primera vez
pregunta, y solo otro `sp4 terminar` antes de 5 s termina. Código de salida: 0 bien, 1 Streamer Pro dijo que no,
2 mal escrito, 3 no conecta, 4 token malo.

## Cómo entregarlo

- Que la persona ponga el token y el puerto en un ajuste del complemento.
- Pinta los botones con el estado (rojo en vivo, etc.), no con lo que crees que pasó.
- Dile a la persona qué pasó cuando algo falla (el `mensaje` de Streamer Pro, o «Streamer Pro no está abierto / el
  control local está apagado»).
- Incluye instrucciones cortas para instalarlo y una lista para probarlo: conecta; cambia de escena y el botón cambia;
  una escena que no existe enseña el error; cerrar y abrir Streamer Pro reconecta; un token malo dice «token malo».
