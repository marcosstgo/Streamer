# Prueba de conexión y bitrate que se ajusta solo

Rama `sp4-conexion` (20-dic-2026). Este documento se escribió **antes** de poner nada en la interfaz, para que se pueda
revisar el algoritmo (Codex, Copilot, Marcos) contra las mediciones del CI. Las secciones «Mediciones» se llenan con
corridas reales; nada de aquí se publica sin el sí de Marcos.

Reglas que valen para las dos cosas: opcionales, apagadas de fábrica, costo cero cuando están apagadas, medidas.

---

## 1. El bitrate dinámico de libobs 33.0.3 (lo que ya trae OBS)

Código: `plugins/obs-outputs/rtmp-stream.c` y `rtmp-stream.h` en la etiqueta `33.0.3` de obsproject/obs-studio.
En OBS se llama «Cambiar el bitrate dinámicamente para manejar la congestión» (Avanzado → Red, marcado «Beta»).

### Cómo se prende

- Ajuste de la salida `rtmp_output`: `dyn_bitrate = true` (`OPT_DYN_BITRATE`, `rtmp-stream.h:25`). Está apagado si no se pone.
- Se lee al conectar (`init_send`, `rtmp-stream.c:1436`):
  `dbr_enabled = dbr_capable && obs_data_get_bool(settings, OPT_DYN_BITRATE)`.
- `dbr_capable` exige que **cada** codificador de video tenga `OBS_ENCODER_CAP_DYN_BITRATE` (`rtmp-stream.c:1401-1418`).
  Los que usa Streamer Pro 4 lo tienen:
  - `obs_x264` (`plugins/obs-x264/obs-x264.c:864`); cambia con `x264_encoder_reconfig` (`obs-x264.c:596`).
  - `obs_nvenc_h264_tex` y `obs_nvenc_h264_soft` (`plugins/obs-nvenc/nvenc.c:1407` y `:1471`), solo si la tarjeta
    dice `NV_ENC_CAPS_SUPPORT_DYN_BITRATE_CHANGE` (`nvenc.c:354`). Si no lo dice, `nvenc_update` no hace nada y el
    bitrate no cambia aunque libobs crea que sí.
- Se apaga solo si hay retraso de transmisión (`obs_output_get_delay != 0`, `rtmp-stream.c:1438`). Streamer Pro 4 no usa retraso.
- Tabla de interpolación: sin `interpolation_table_data` usa dos puntos {0, bitrate original} (`rtmp-stream.c:1379-1423`),
  o sea que el bitrate del codificador es exactamente el que decide el algoritmo.

### Cómo mide

- En el hilo que envía, cada paquete se cronometra alrededor del `send` (`rtmp-stream.c:667-693`).
- `dbr_add_frame` (`rtmp-stream.c:588-614`) guarda una ventana de 1 a 2 s de paquetes (`MIN/MAX_ESTIMATE_DURATION_MS`,
  líneas 46-47) y estima: `est = bytes de la ventana × 8 / duración − bitrate de audio`, con un mínimo de 50 kbps.
- Ojo: mide cuánto tarda `send()` en volver, no lo que llegó al servidor. Mientras el búfer del socket de Windows tenga
  espacio, `send()` vuelve enseguida y el estimado sale **más alto** que la subida real.

### Cuándo baja

- En cada paquete de video que entra a la cola (`add_video_packet` → `check_to_drop_frames`, `rtmp-stream.c:1752-1818`):
  `buffer_duration = último DTS en cola − primer DTS de video en cola`.
- Si `buffer_duration ≥ 200 ms` (`DBR_TRIGGER_USEC`, línea 45) llama `dbr_bitrate_lowered` (línea 1623):
  - si hay estimado y es menor que el bitrate actual → **nuevo = estimado redondeado hacia abajo a 100 kbps** (mínimo 50);
  - vacía la ventana de medición (así no baja otra vez hasta tener ≥ 1 s de datos nuevos);
  - pone el reloj de subida a 4 s (`DBR_INC_TIMER`, línea 44).
- **No hay piso**: puede bajar hasta 50 kbps.

### Cuándo sube

- `dbr_inc_bitrate` (línea 1738): 4 s después de la última bajada sube **+10 % del bitrate original**, y repite cada 4 s
  hasta volver al original.
- Sube **a ciegas**: no mira si la cola está vacía ni si la red aguanta. Si no aguanta, la cola pasa de 200 ms y vuelve a bajar.
  En una red con techo fijo eso da un serrucho (sube 10 % cada 4 s, se llena la cola, baja al estimado).

### Lo que cambia por dentro al prenderlo

- **Con DBR prendido libobs nunca bota cuadros** (`check_to_drop_frames` hace `return` antes de `drop_frames`,
  líneas 1792-1810). Nuestros umbrales de 2000/2500 ms dejan de aplicar. Si la red da menos que lo que manda el
  codificador (p. ej. cae por debajo de audio + 50 kbps, o se corta del todo), la cola crece sin límite: el retraso del
  directo sube y la memoria también, hasta que el `send` falle y entre la reconexión.
- **NVENC: cada cambio de bitrate fuerza un cuadro clave** (`nvenc_update`: `resetEncoder = 1; forceIDR = 1`,
  `nvenc.c:118-119`). Justo cuando la red está apretada se manda un cuadro clave (el más pesado), y mientras sube cada 4 s
  manda uno cada 4 s. x264 no fuerza cuadro clave (`x264_encoder_reconfig`).
- Al terminar o caerse la conexión devuelve el bitrate original (`rtmp-stream.c:725-731`).
- libobs no avisa por señal cuando cambia el bitrate (solo lo escribe en el registro: «bitrate decreased to»). Para
  avisar en Actividad hay que leer `obs_encoder_get_settings(...)["bitrate"]` cada segundo.
- El «nuevo código de red» (`new_socket_loop_enabled`, solo Windows) manda desde otro hilo con su propio búfer: ahí el
  cronómetro de `send` no mide la red. Streamer Pro 4 no lo prende (de fábrica viene apagado, `rtmp-stream.c:1910`),
  y con RTMPS se apaga solo (línea 1486).

### Riesgos, en resumen

| Riesgo | Por qué (código) | Efecto |
|---|---|---|
| Baja demasiado | sin piso; estimado puede caer a 50 kbps en un tropiezo de 1 s | imagen hecha cuadritos por un hipo de la red |
| Sube a ciegas | +10 % cada 4 s sin mirar la cola | serrucho en redes con techo fijo |
| Retraso sin límite | con DBR no se botan cuadros | el directo se atrasa segundos si la red da menos que el mínimo |
| Estimado optimista | mide `send()` y no la entrega | baja menos de lo necesario; necesita varias bajadas |
| Cuadro clave en cada cambio (NVENC) | `forceIDR = 1` | pico de bytes justo en la congestión |
| No hay forma de poner piso dentro de libobs | la tabla de interpolación con un primer punto > 0 hace que por debajo de él use el **último** punto (`dbr_set_bitrate`, `rtmp-stream.c:1684-1699`: la base empieza en `num − 1`) | un piso hecho con la tabla subiría al máximo justo en la congestión: no sirve |

## 2. Qué se decide con las mediciones

El CI (`streamer-pro-4.yml`, paso «Red») transmite con la app real por un **proxy que limita la subida** (no hay `tc`
en Windows; el proxy es `ThrottledProxy` en `StreamerPro4.Core`, con búfer chico para que la congestión llegue a libobs
como en una casa) a un MediaMTX local, primero sin DBR y después con DBR, con el mismo guion:

```
0-20 s libre · 20-60 s techo 1500 kbps · 60-90 s libre · 90-110 s techo 700 kbps · 110-140 s libre
```

(bitrate configurado 4000 kbps + 160 de audio). Cada segundo se guarda: kbps enviados, bitrate del codificador,
cola en ms (`obs_output_get_congestion` × umbral) y cuadros perdidos.

Criterios para exponerlo (todos):

1. Con techo, la cola vuelve a < 1 s en menos de ~5 s y se queda ahí.
2. Pierde menos cuadros que sin DBR.
3. Al quitar el techo vuelve al bitrate original en < 45 s.
4. Con el techo de 700 kbps la cola no crece sin límite.

Si pasa: se expone como «Ajustar la calidad si el internet se traba», **apagado**, con aviso en Actividad cuando baja o
sube, y el piso como **aviso** (ver 4). Si no pasa: se documenta y queda la propuesta de la sección 5, sin implementarla.

### Mediciones

_(se llenan con las corridas del CI: id de corrida, tabla por fase y conclusión)_

## 3. Prueba de conexión: cómo mide

Antes de salir en vivo, sin publicar en el canal del usuario.

| Plataforma | Subida | Latencia y variación |
|---|---|---|
| Twitch | RTMP real con `?bandwidthtest=true` en la clave (Twitch recibe pero no sale en vivo; es lo que hace el asistente de OBS) | conexiones TCP al servidor de entrada |
| Corillo | subida HTTP a un punto neutral (ver abajo) hasta que Corillo tenga ruta de prueba (propuesta en 6) | conexiones TCP a `media.corillo.live:1935` |
| YouTube, Kick, Facebook, Personalizado | subida HTTP a un punto neutral; la pantalla dice que no es hacia la plataforma | conexiones TCP al servidor de entrada (puerto 1935 o 443) |

- **Subida HTTP**: una sola conexión (como RTMP), `POST` de datos al azar a `https://speed.cloudflare.com/__up`
  (la misma que usa speed.cloudflare.com). Cada envío dura ~0.75 s (el tamaño se ajusta), se resta el tiempo de ida y
  vuelta medido con un envío vacío, ~8 s en total, y para antes si ya pasó 3 veces el máximo de la plataforma
  (para no gastar datos de más: tope 60 MB).
- **Latencia**: 10 conexiones TCP al servidor de entrada (abre y cierra, no manda nada), una cada 200 ms, 2 s de
  límite cada una. Latencia = mediana; variación (jitter) = promedio de la diferencia entre conexiones seguidas;
  fallidas = pérdida.
- **RTMP (Twitch y el CI)**: la app transmite con su lienzo y codificador reales ~15 s a un bitrate de prueba
  `(max(máximo de la plataforma, bitrate actual) + 200) / 0.75` (entre 3000 y 10 000; así, si la red lo aguanta, el recomendado llega al máximo); se mide cada segundo lo enviado y los cuadros perdidos.

## 4. Recomendación (`ConnectionAdvisor`, con pruebas unitarias)

Entrada: muestras de subida (kbps), latencias (o fallidas), cuadros enviados y perdidos, techo de la prueba (si es
RTMP), audio, máximo de la plataforma, bitrate actual.

1. Se descarta la primera muestra (arranque lento de TCP).
2. **Subida estable = percentil 20** de las muestras (lo que se logra el 80 % del tiempo), no el promedio ni el pico.
3. **Bajando**: si el promedio del último tercio es < 80 % del primero, la estable es el percentil 20 del último tercio.
4. **Margen**: 25 %. Sube a 30 % si la variación de las muestras (desviación / promedio) pasa de 0.25, si el jitter
   pasa de 30 ms, si hubo conexiones fallidas o si se perdieron cuadros.
5. **Recomendado (video)** = `estable × (1 − margen) − audio`, redondeado hacia abajo a 100, entre 500 y el máximo de
   la plataforma. Si la prueba RTMP no se saturó (percentil 20 ≥ 90 % del techo y 0 perdidos), la subida es «al menos»
   el techo.
6. Veredicto: **buena** (nada de lo anterior y el recomendado ≥ el actual), **regular**, o **mala** (recomendado <
   1500, pérdida ≥ 20 % o cuadros perdidos ≥ 5 %).
7. El botón «Usar este bitrate» sale si lo actual pasa del recomendado, o si el recomendado es ≥ 10 % más alto. **Nada cambia sin que el
   usuario lo toque.**

El piso del bitrate dinámico, si se expone: un número que pone el usuario (de fábrica 50 % del bitrate). libobs no
deja ponerle piso (ver tabla de riesgos), así que el piso es un **aviso**: si libobs baja de ahí, Actividad dice
«tu internet no da ni para X kbps» y se recomienda la prueba de conexión. Forzar el piso desde afuera pelearía con
libobs y, como con DBR no se botan cuadros, atrasaría el directo sin límite.

## 5. Alternativa propia (propuesta, NO implementada)

Si las mediciones dicen que el de libobs no sirve, la propuesta es dejar `dyn_bitrate` apagado (así se siguen botando
cuadros como red de seguridad) y que Streamer Pro 4 controle el bitrate desde afuera cada 500 ms:

- Señal: la cola (`obs_output_get_congestion`) y los kbps enviados de verdad (`total_bytes` del output), suavizados.
- Bajar: cola > 400 ms por 1 s seguido → `min(actual × 0.8, enviado_suavizado × 0.9)`; nunca por debajo del piso
  (por debajo del piso se botan cuadros, como siempre).
- Subir: solo si la cola < 50 ms por 10 s seguidos y lo enviado sigue al codificador → +5 % del original; si la última
  subida causó congestión, la próxima espera el doble (hasta 60 s).
- Cambios de a máximo un paso por segundo; NVENC: agrupar cambios para no forzar más de un cuadro clave cada 10 s.
- Mismos criterios del CI de la sección 2.

## 6. Propuesta para Corillo (no se tocó el servidor)

Para medir de verdad contra Corillo sin salir en el canal: que el servicio de autenticación acepte publicar en
`pruebas/prueba-<canal>` con la **clave del propio canal** (hoy `pruebas/` solo acepta la clave del CI). Las rutas
`pruebas/` ya no salen en corillo.live, no graban VOD ni avisan en Discord. Con eso Streamer Pro 4 usaría la prueba RTMP
también con Corillo. Lo decide Marcos.
