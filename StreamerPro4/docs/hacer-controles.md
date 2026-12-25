# Haz tus propios complementos para Streamer Pro 4

Streamer Pro 4 se deja controlar por otros programas: el plugin de Stream Deck, el módulo de Companion, el comando
`sp4` y lo que tú hagas. Esta guía explica cómo trabaja, cómo conectarse y las reglas, con ejemplos que funcionan.
Si lo vas a hacer con inteligencia artificial, lee la sección [Hazlo con IA](#hazlo-con-ia).

> El detalle completo del protocolo (cada campo, cada error) está en [stream-deck.md](stream-deck.md#protocolo-versión-1).
> Esta guía es la entrada.

## Cómo trabaja Streamer Pro

- Streamer Pro 4 usa el **motor de OBS** (libobs) por dentro para capturar, mezclar, codificar y transmitir. Gracias a
  OBS y a su comunidad por ese motor. Streamer Pro le pone encima su propia interfaz, el vertical, los clips, los
  marcadores y el control local.
- El **control local** es un servidor WebSocket chiquito que Streamer Pro abre **solo si lo prendes** (Ajustes → Stream
  Deck y botoneras → «Control local»). Escucha en `127.0.0.1` (solo tu PC, nunca la red), puerto `4466` de fábrica.
- Un complemento se conecta con el **token** que sale en ese mismo lugar, manda **comandos** en JSON y recibe el
  **estado** cada vez que algo cambia (en vivo, grabando, escena, micrófono, kbps…).
- Todo pasa por lo mismo que los botones de la app: salir en vivo desde un complemento hace las mismas revisiones que el
  botón SALIR EN VIVO. Un complemento no puede hacer nada que la persona no pueda hacer con la app.
- Apagado no existe: sin el control local prendido no hay servidor, ni puerto abierto, ni costo.

## Lo que ya hay

| Complemento | Para qué | Dónde |
|---|---|---|
| Plugin de Stream Deck | Stream Deck de Elgato con su programa oficial | `streamdeck/` · `.streamDeckPlugin` en cada beta |
| Módulo de Companion | Botoneras de cualquier marca, X-keys, MIDI, y botones en el teléfono o la tablet | `companion/` · `.tgz` en cada beta |
| Comando `sp4` | Scripts, AutoHotkey, botones del ratón, Streamer.bot, el Programador de tareas | `sp4.exe` junto a `StreamerPro4.exe` |
| Streamer.bot | Que el chat o los puntos del canal marquen el momento o guarden un clip | [streamerbot.md](streamerbot.md) |

Antes de escribir código, mira si el **comando `sp4`** te basta: cualquier programa que pueda abrir otro programa ya
puede controlar Streamer Pro con `sp4 clip`, `sp4 marcador`, `sp4 escena Juego`… (`sp4 ayuda` enseña todo).

## Conectarse

```
ws://127.0.0.1:4466/
Authorization: Bearer <token>
```

Reglas de la conexión (si no se cumplen, Streamer Pro dice que no):

| Regla | Si no | Por qué |
|---|---|---|
| `Authorization: Bearer <token>` | **401** | Solo quien tiene el token controla |
| **Sin** cabecera `Origin` | **403** | Ninguna página web que abras puede controlar tu stream. Por eso un complemento es un **programa** (Node, Python, C#…), no una página en el navegador |
| `Host` = `127.0.0.1:<puerto>` o `localhost:<puerto>` | **403** | Contra el truco del DNS rebinding |
| Como mucho 8 conectados y 20 comandos por segundo | **503** / error `limite` | Que nadie trabe la app |

Al conectar, Streamer Pro manda un saludo y el estado:

```json
{"tipo":"hola","app":"Streamer Pro 4","version":"4.0.0-beta.10","protocolo":1}
{"tipo":"estado","listo":true,"vivo":"inactivo","escena":"Principal","escenas":["Principal","Juego"], ...}
```

## Comandos

Un comando es un objeto JSON con `comando` y, si quieres, un `id` (vuelve igual en la respuesta):

```json
{"id": 1, "comando": "escena", "escena": "Juego"}
```

| Comando | Parámetros | Qué hace |
|---|---|---|
| `estado` | — | Responde con el estado completo |
| `vivo.iniciar` | — | SALIR EN VIVO (las mismas revisiones del botón) |
| `vivo.terminar` | `confirmacion` | TERMINAR, con dos toques (ver abajo) |
| `grabar.iniciar` · `grabar.parar` · `grabar.alternar` | — | El botón GRABAR |
| `grabar.pausar` · `grabar.reanudar` · `grabar.pausa` | — | Pausa la grabación |
| `clip` | — | Guarda un clip |
| `marcador` | — | Marca el momento (en vivo o grabando) |
| `clips.prender` · `clips.apagar` · `clips.alternar` | — | «Clips con tecla» |
| `escena` | `escena` | Cambia de escena |
| `mic.silenciar` · `mic.activar` · `mic.alternar` | `canal` (opcional) | Micrófono o un canal del mezclador |
| `volumen` | `canal`, `paso_db` (−20 a 20, sin 0) | Sube o baja un canal |
| `fuente.mostrar` · `fuente.ocultar` · `fuente.alternar` | `fuente`, `escena` (opcional) | El ojo de una fuente |
| `lut` | `fuente`, `lut` (`""` lo quita) | LUT de la lista del estado |
| `captura` | — | PNG del lienzo |

Las respuestas:

```json
{"tipo":"respuesta","id":1,"ok":true,"escena":"Juego"}
{"tipo":"respuesta","id":2,"ok":false,"error":"no_encontrado","mensaje":"No hay una escena «Jeugo».","escenas":["Principal","Juego"]}
```

Enséñale a la persona el `mensaje` cuando `ok` es `false`: ya viene escrito para ella.

**TERMINAR con dos toques.** El primer `vivo.terminar` no termina: responde `"error":"confirmar"` con un código en
`confirmacion` que vale 5 segundos. Solo un segundo `vivo.terminar` con ese código termina. Lo exige Streamer Pro, así
que ningún complemento se lo puede saltar. En un botón: el primer toque dice «¿Terminar? Toca otra vez».

## El estado

Llega entero cada vez que algo cambia (nunca más de una vez cada 0.4 s, y nada si no cambió):

```json
{"tipo":"estado","listo":true,"vivo":"en_vivo","en_vivo":true,"grabando":false,"escena":"Juego",
 "escenas":["Principal","Juego"],"mic_silenciado":false,"kbps":5980,"perdidos":0,"marcadores":2,
 "ultimo_marcador":"00:12:34","canales":[{"id":"…","nombre":"Micrófono","db":-3.2,"silenciado":false,"mic":true}],
 "fuentes":[{"id":"…","nombre":"Cámara","escena":"Juego","visible":true,"visual":true,"lut":null}],
 "luts":[{"id":"incluido:calido","nombre":"Cálido"}]}
```

`vivo` puede ser `inactivo`, `conectando`, `en_vivo`, `reconectando` o `terminando`. Pinta tus botones con el estado
(rojo en vivo, etc.) en vez de adivinar: así siempre dicen la verdad, aunque el cambio se haya hecho en la app.

## Ejemplos que funcionan

Dos botones mínimos que cambian de escena y alternan el micrófono. Están probados contra el servidor real del control
local (el mismo código que corre en Streamer Pro):

- Python: [ejemplos/boton.py](ejemplos/boton.py) (`pip install websockets`, luego `python boton.py <token> Juego`)
- Node.js: [ejemplos/boton.mjs](ejemplos/boton.mjs) (`npm install ws`, luego `node boton.mjs <token> Juego`)

En C#: `ClientWebSocket` con `Options.SetRequestHeader("Authorization", "Bearer " + token)`; no manda `Origin`, así que
sirve tal cual. El comando `sp4` es un ejemplo completo: [`StreamerPro4.Core/Control/ControlClient.cs`](../StreamerPro4.Core/Control/ControlClient.cs).

## Reglas para un buen complemento

1. **Nunca publiques ni guardes el token en texto a la vista** (ni en capturas, ni en el registro, ni en la línea de
   comandos). Guárdalo donde guarda sus ajustes el programa anfitrión (Stream Deck, Companion…) o cifrado.
2. **Nunca armes comandos con texto de otra persona** (el chat, un formulario): usa acciones fijas.
3. **Reconecta solo**: si Streamer Pro está cerrado, prueba otra vez a los 1, 2, 4… hasta 10 segundos. Con 401 o 403,
   espera más (15 s): el token está mal y no se va a arreglar solo.
4. **No pidas el estado en un ciclo**: llega solo cuando algo cambia.
5. **Dile a la persona lo que pasó**: el `mensaje` de un error, «sin conexión» si no hay Streamer Pro.
6. **Nada que termine o salga en vivo sin querer**: respeta los dos toques de TERMINAR.
7. **No abras Streamer Pro a la red.** Si tu complemento necesita el teléfono (como Companion), que el teléfono hable
   con tu programa en la PC, y tu programa con Streamer Pro por `127.0.0.1`. Pero ojo: entonces **tu programa** es la
   puerta. Que pida contraseña o PIN para los botones (no solo para su configuración), que no ponga SALIR EN VIVO ni
   TERMINAR en el teléfono, y que no tenga APIs abiertas a la red sin clave.

## Hazlo con IA

Puedes pedirle a Claude, ChatGPT u otra IA que te haga un complemento. Para que salga bien a la primera:

1. Abre [para-ia.md](para-ia.md) y **cópialo entero** en la conversación (tiene el protocolo y las reglas en corto).
2. Dile qué quieres, por ejemplo:
   - «Hazme un plugin de Touch Portal que tenga botones de Clip, Marcador y Micrófono para Streamer Pro 4.»
   - «Hazme un script de AutoHotkey: F9 marca el momento y F10 guarda un clip.» (con `sp4.exe` es una línea)
   - «Hazme un programa en Python que cambie a la escena "Pausa" cuando abro Discord.»
3. Pruébalo con Streamer Pro abierto y el control local prendido. Si algo sale mal, pégale a la IA el mensaje de error
   que te dio Streamer Pro: casi siempre dice qué falta.

## Cómo probarlo

- Con `sp4 estado` sabes si el control local está prendido y el token sirve.
- Revisa que tu complemento: conecta, cambia algo y el botón cambia de color; muestra el error con una escena que no
  existe; vuelve a conectar si cierras y abres Streamer Pro; y no se cae con el token malo.
- En la app, **Ajustes → Stream Deck y botoneras** dice cuántos programas están conectados.

## Compártelo

¿Hiciste algo que les sirve a otros? Escríbenos en el Discord de Corillo o abre un *issue* en
[github.com/marcosstgo/Streamer](https://github.com/marcosstgo/Streamer/issues) con el enlace. Si lo probamos y está
bien, lo ponemos en la página de complementos con tu nombre.
