# Codificadores: NVIDIA, AMD, Intel y el procesador

En la beta 7 (rama `sp4-amd-intel`, 20-dic-2026, aprobado por Marcos). Antes SP4 solo escogía NVENC o x264: quien tenía una Radeon o
gráficos Intel transmitía con el CPU. Streamer Pro 3 (v3.1.0) sí usaba QSV y AMF: probaba `h264_nvenc`, `h264_qsv` y
`h264_amf` con FFmpeg (`DetectHwEncoderAsync`, `MainWindow.xaml.cs` 2377) y usaba el primero que codificara un cuadro.
SP4 no tiene FFmpeg suelto: usa los codificadores de libobs 33.0.3, que ya traen su propia prueba.

## Qué escoge «Automático»

En este orden, el primero que libobs haya registrado (`obs_enum_encoder_types`):

| Marca | id de libobs 33.0.3 | De dónde sale |
|---|---|---|
| NVIDIA | `obs_nvenc_h264_tex` (luego `jim_nvenc`, `obs_nvenc_h264_soft`) | `plugins/obs-nvenc` |
| AMD | `h264_texture_amf` | `plugins/obs-ffmpeg/texture-amf.cpp:1802` |
| Intel | `obs_qsv11_v2` (luego `obs_qsv11`, el viejo) | `plugins/obs-qsv11/obs-qsv11.c:1327` |
| Procesador | `obs_x264` | `plugins/obs-x264` |

Son los mismos que usa el modo simple de OBS 33 (`frontend/utility/SimpleOutput.cpp:97-110`).

**Por qué esos ids y no otros**

- `h264_texture_amf` y `obs_qsv11_v2` codifican directo de la textura de la tarjeta (sin copiar cada cuadro a la memoria).
  Si la textura no se puede compartir (el juego en otra tarjeta, escalado en el CPU), libobs los reenvía solos a su
  versión por memoria (`h264_fallback_amf`, `obs_qsv11_soft_v2`), que están marcadas como internas: Streamer Pro nunca
  las pide directo.
- `obs_qsv11` (v1) está marcado obsoleto en OBS 33; solo se usa si faltara el v2.
- HEVC y AV1 no: el RTMP de Corillo, Twitch y Kick es H.264.

**Cómo se sabe que funcionan de verdad**: libobs solo registra el codificador si pasó su prueba al cargar el módulo,
igual que OBS. `obs-ffmpeg` corre `obs-amf-test.exe` (`texture-amf.cpp:2682`; registra AMF solo si algún adaptador dice
`is_amd=true` y `supports_avc=true`), `obs-qsv11` corre `obs-qsv-test.exe` (`common_utils_windows.cpp:163`) y
`obs-nvenc` corre `obs-nvenc-test.exe`. libobs los busca **junto al .exe de la app** (`os_get_executable_path_ptr`), por
eso el CI los copia ahí y falla si falta alguno. Si un id sale en la lista, la tarjeta y su driver ya dijeron que sí.

## Escogido a mano

Ajustes → Video → **Codificador**: «Automático (recomendado)», «NVIDIA», «AMD», «Intel», «Procesador». Solo se ven las
marcas que libobs encontró en esa PC (y la guardada, si ya no está, para que se vea qué pasa). Debajo dice qué se va a
usar de verdad.

- Lo guardado antes no cambia: `auto` sigue siendo automático (y en una PC con NVIDIA sigue usando NVENC); `nvenc` y
  `x264` siguen igual. En `ajustes.json` se agregan `amf` y `qsv`.
- Una marca escogida a mano que no está en esa PC usa x264, como siempre hizo `nvenc` sin NVIDIA. Nunca se cambia sola
  de marca.

## Ajustes de cada uno

**Transmitir** (`EncoderChoice.StreamSettings`): todos en CBR al bitrate del usuario, cuadro clave cada 2 s y **sin
cuadros B** (el HLS de MediaMTX se cae con «too many reordered frames» cuando se botan cuadros, y WebRTC no los acepta).
Ojo: AMF trae `bf = 2` y QSV `bframes = 3` de fábrica en OBS 33, así que se apagan a mano.

| | Preset | Perfil | Otros |
|---|---|---|---|
| NVENC | `p5`, `tune=hq`, `multipass=qres` | high | `bf=0` |
| AMF | `quality` (lo de fábrica de OBS 33, «AMDPreset») | high | `bf=0` |
| QSV | `target_usage=TU4` (equilibrado, lo de fábrica) | high | `bframes=0` y `bf=0` (si `bf` viene, gana), `latency=normal` |
| x264 | `veryfast` | main | `bframes=0` |

**Grabar** con codificador propio (`EncoderChoice.RecordSettings`): calidad constante para editar, como «Grabación de
alta calidad» de OBS 33: CQP 18 en NVENC, AMF (preset quality) y QSV (TU4); CRF 18 en x264. Si el lienzo ya se
transmite, la grabación y los clips reusan el codificador de la transmisión (no se codifica dos veces).

**Bitrate dinámico** (apagado de fábrica): AMF y QSV tienen `OBS_ENCODER_CAP_DYN_BITRATE`. AMF en CBR cambia el bitrate
sin vaciar el codificador pero fuerza un cuadro clave en cada cambio (`texture-amf.cpp:1437-1450`), como NVENC. QSV lo
cambia con `qsv_encoder_reconfig` (`obs-qsv11.c:735`).

## Respaldo por salida (nunca se cae el stream por el codificador)

Cada salida —transmisión horizontal, vertical, grabación y clips— prueba su cadena: la tarjeta y, si no abre, x264
(`EncoderChoice.Chain`). Solo esa salida cambia: si el vertical no logra abrir su sesión de AMF, el horizontal sigue con
AMF y el vertical con x264.

- **Al arrancar**: `obs_output_start` inicializa el codificador ahí mismo (`rtmp_stream_start` →
  `obs_output_initialize_encoders`); si falla, la salida se suelta y se arma otra vez con x264. Se avisa arriba y en la
  actividad: «Vertical: la tarjeta AMD no abrió (…). Va con el procesador (x264); lo demás sigue igual.»
- **En vivo**: si libobs para la salida con el código −8 (`OBS_OUTPUT_ENCODE_ERROR`) y el codificador era de tarjeta,
  la salida se vuelve a conectar sola con x264 (mismo tiempo en vivo, misma música) en vez de terminar la sesión.
- Dos sesiones a la vez (horizontal + vertical, o transmisión + grabación propia) son dos codificadores aparte. Cuántas
  aguanta y a qué velocidad depende de la tarjeta y del driver (no se ha medido): si alguna no abre, cae a x264 solo ella.

## Diagnóstico (para quien prueba)

Ajustes → General → **Empezar diagnóstico**. Apagado de fábrica: mientras no se prende no existe nada (costo cero). Crea
`StreamerPro4-diagnostico-<fecha>.txt` en el Escritorio y lo va guardando línea por línea (si la app se cae, el
archivo tiene todo hasta ese momento). Se termina con el botón o al cerrar Streamer Pro. Trae:

- Windows, procesador, tarjetas y versión del driver (del registro de Windows).
- Lo que registró libobs, las opciones de Ajustes, qué escogería «Automático», lo escogido y la cadena de respaldo.
- Lo que dicen `obs-nvenc-test.exe`, `obs-amf-test.exe` y `obs-qsv-test.exe` (se corren otra vez, 10 s máximo cada una,
  en segundo plano).
- Cada 5 s: estado, CPU de la app y de toda la PC, tarjeta (3D y codificador de video, con los contadores «GPU Engine»
  del Administrador de tareas), fps del lienzo, cuadros retrasados y saltados por el codificador, y por cada salida qué
  codificador usa, sus kbps y sus cuadros perdidos.
- Las líneas del registro sobre codificadores (avisos de respaldo, errores de AMF o QSV).
- Un resumen al final (máximos y promedios, y lo último de cada salida).

## Lo que se probó y lo que falta

- **Pruebas unitarias** (`StreamerPro4.Tests/EncoderTests.cs`): el orden de «Automático» con PCs de mentira (runner,
  AMD, Intel, NVIDIA, las tres), lo guardado de antes, que nunca escoge un id interno, la cadena de respaldo, las opciones
  de Ajustes, los ajustes de cada marca (sin cuadros B en todas), y el diagnóstico (uso de la tarjeta, salida de las
  pruebas de OBS, totales).
- **CI** (sin tarjeta): «Automático» escoge `obs_x264` y transmite sin un solo error de codificador en el registro; en
  «Horizontal + Vertical» el vertical pide `h264_texture_amf` (que el runner no tiene, como una tarjeta que no abre) y
  tiene que seguir con x264 y avisar, con el horizontal intacto; y el archivo del diagnóstico de ese minuto tiene todo.
- **Falta con tarjeta de verdad** (el CI no tiene y Marcos tiene NVIDIA): ver [probar-amd-intel.md](probar-amd-intel.md).
  Que AMF y QSV abran y transmitan, cuánto cargan la tarjeta y si el juego pierde cuadros, dos sesiones a la vez, el
  respaldo en vivo (código −8) con una falla real, y los contadores de la tarjeta.
