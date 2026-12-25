## Streamer Pro 4

Controla [Streamer Pro 4](https://corillo.live/streamer-pro/4/) desde Companion: cualquier botonera que Companion
maneje (Stream Deck de cualquier modelo, X-keys, controles MIDI…) y los **botones en el teléfono o la tablet**
(Companion → «Web buttons» / «Emulator»).

### Cómo conectarlo

1. En Streamer Pro: **Ajustes → Stream Deck y botoneras** → prende **«Control local»** y copia el **token**.
2. En Companion: agrega la conexión **Streamer Pro 4**, pega el token y deja el puerto (4466, el de Ajustes).
3. Arrastra los botones listos de **Botones → Presets → Streamer Pro 4**.

Companion tiene que correr en **la misma PC** que Streamer Pro: el control local solo escucha en esa PC y nunca en la
red. El teléfono habla con Companion, no con Streamer Pro.

### Seguridad: quién más puede tocar tus botones

**SALIR EN VIVO y TERMINAR vienen apagados** en la conexión: aunque alguien llegue a tus botones, no te pone en vivo ni
te saca del aire. Si los quieres (por ejemplo en una botonera en tu escritorio), prende «Permitir SALIR EN VIVO y
TERMINAR desde Companion» en la conexión, después de proteger Companion como dice aquí.

Streamer Pro sigue escuchando solo en tu PC, pero **Companion sí escucha en tu red**, y cualquier botón de Companion
lo puede apretar quien llegue a Companion. La contraseña de administración de Companion («Admin UI Password») solo
protege la configuración: **no protege los botones**. Por eso:

1. En Companion, **Settings → Protocols**: apaga **«HTTP API»** (viene prendida y deja apretar botones desde la red sin
   contraseña) y cualquier otro protocolo que no uses (TCP, UDP, OSC, «Enable Button Subscriptions API» de Satellite).
2. Si no usas el teléfono, en la configuración de Companion pon la dirección de administración en `127.0.0.1` (solo
   esta PC).
3. Si usas el teléfono: haz una **página aparte** solo con lo que quieres ahí (clip, marcador, micrófono, escenas),
   **sin SALIR EN VIVO ni TERMINAR**, y en **Surfaces** limita esa superficie a esa página («Page Permissions»).
   Prende el **PIN** («Enable PIN Lockout») para que pida un número.
4. Úsalo solo en la red de tu casa. Nunca abras el puerto de Companion a internet.

### Acciones

| Acción | Qué hace |
|---|---|
| SALIR EN VIVO | Igual que el botón de la app, con sus revisiones. **Apagado de fábrica** (ver abajo) |
| TERMINAR | Dos toques: el primero pide confirmación por 5 s, el segundo termina. **Apagado de fábrica** |
| GRABAR | Alternar, empezar o parar |
| Pausa | Pausa o sigue la grabación (si la grabación usa su propio codificador) |
| Clip | Guarda los últimos segundos (con «Clips con tecla» prendido) |
| Marcador | Marca el momento: queda en un `.txt` y como capítulo del MP4 |
| Clips sí / no | Prende o apaga «Clips con tecla» sin cortar la grabación |
| Escena | Cambia de escena |
| Micrófono / canal | Silencia, activa o alterna (vacío = el primer micrófono) |
| Volumen | Sube o baja un canal (±1 a 20 dB) |
| Fuente | Muestra, oculta o alterna una fuente |
| LUT | Pone o quita un LUT de los incluidos o favoritos |
| Captura | PNG del lienzo en la carpeta de grabaciones |

### Colores de los botones (feedbacks)

En vivo, conectando, grabando, en pausa, clips prendidos, micrófono silenciado, escena que sale, fuente visible,
TERMINAR esperando el segundo toque y sin conexión.

### Variables

`$(sp4:vivo)`, `$(sp4:escena)`, `$(sp4:kbps)`, `$(sp4:perdidos)`, `$(sp4:perdidos_pct)`, `$(sp4:grabando)`,
`$(sp4:marcadores)`, `$(sp4:ultimo_marcador)`, `$(sp4:clips_guardados)`, `$(sp4:conexion)`, `$(sp4:version)`.
(Cambia `sp4` por el nombre que le pusiste a la conexión.)

Si algo no funciona, el registro de la conexión en Companion dice lo que contestó Streamer Pro.
