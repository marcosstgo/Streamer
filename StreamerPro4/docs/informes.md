# Informes de diagnóstico (Enviar informe)

Aprobado por Marcos el 19-dic-2026. Sale en la beta 7 (rama `sp4-informes`). El receptor está instalado en
`https://api.corillo.live/api/sp4/informe` (21-dic): **Enviar** ya llega.

## Qué ve la persona

- **Enviar informe** está siempre en la barra de arriba (el bichito), arriba de **Actividad** (resalta cuando hubo un error) y en Créditos; también en el aviso rojo de error.
  Es una ventana: «¿Qué pasó?» (opcional), cuatro interruptores de lo que va (registro, equipo, configuración, números
  de la transmisión), **Ver lo que se envía**, **Guardar en un archivo…**, **No enviar** y **Enviar**.
- **Nada se envía solo.** Ni tras un error ni tras un cierre: siempre se ofrece y la persona decide.
- Al enviar sale un código corto (**SP4-7K2Q**, sin 0/O/1/I/L/U) con «Copiar», para decirlo en el Discord de Corillo.
- Si no se puede enviar: mensaje claro (sin conexión, el servidor tardó, ya mandaste varios, demasiado grande) y
  «Intentar otra vez» o «Guardar en un archivo…».

## Cuándo se ofrece

| Caso | Qué pasa |
|---|---|
| Cierre inesperado (excepción no manejada, proceso muerto, apagón) | `sesion-abierta.json` en la carpeta de datos se escribe al abrir y se borra al cerrar bien. Si al abrir sigue ahí y su proceso no existe, pregunta «¿Nos envías el informe?» (Sí, ver el informe / No). La pila del error queda en `sp4.log` (`AppLog.Crash`). |
| Error en la interfaz que no tumba la app (Dispatcher) | Pila en el registro, aviso discreto con el botón; la transmisión sigue. |
| Error en una tarea (TaskScheduler) | Pila en el registro y evento en el resumen. |
| Falla al iniciar: no está `obs\`, libobs no arranca, faltan módulos esenciales (obs-ffmpeg, obs-x264, obs-outputs, win-capture, win-wasapi), ajustes/escenas dañados | Aviso con el botón en la ventana. Si ni la ventana abre, se ofrece el informe ahí mismo; si tampoco se puede, la marca se queda y se pregunta al próximo arranque. |
| Codificador que no arranca, transmisión caída (reconexiones agotadas), vertical que no sale, grabación o clips que fallan (disco lleno incluido) | Lo que ya iba a Actividad como error: evento con contexto (versión, codificador, lienzo, bitrate, formato, destino sin la clave) en `sp4.log` y en el resumen, y el botón arriba de Actividad. Nunca una ventana encima del juego. |
| Picos de cuadros perdidos (red), con retraso (render) o saltados (codificación) | Ventanas de 10 s con el reloj de 1 s que ya existía: pico = 5 cuadros o más y 2 % o más. Aviso en el registro y evento (uno por tipo por minuto); el peor pico de cada tipo va al resumen. |

## Qué lleva el informe (JSON, gzip al enviar)

`formato`, `version_formato`, `codigo`, `creado`, `motivo` (manual, error, cierre), `version_app`, `que_paso`,
`cierre_anterior` (versión y hora de la sesión que se cayó, y en `windows` lo que Windows anotó de ese proceso en su
registro de eventos: el archivo que falló con su versión, código y lugar, si se quedó trancada, o la pila de .NET; vacío =
la cerraron desde afuera o se apagó la PC; `windows_error` = no se pudo leer), `equipo` (Windows con su compilación, procesador, núcleos,
memoria, tarjetas de video con driver y fecha, pantallas; del registro de Windows, sin WMI), `configuracion` (formato,
lienzo, bitrate, codificador, plataforma sin canal ni clave, cuántas plataformas tienen clave, módulos y codificadores
de libobs, fuentes por tipo), `transmision` (estado, números de ahora y de la última, línea de contexto y `sesion`:
transmisiones, minutos en vivo, MB, cuadros y perdidos, reconexiones, caídas, fallas de grabación, peor pico de 10 s
de cada tipo y los **últimos 40 eventos**), y `registro` (el final de `sp4.log`, hasta 1.5 MB, completado con
`sp4.1.log` si acaba de rotar). Comprimido queda muy por debajo de los 2 MB que acepta el servidor.

## Qué se tacha antes de salir (`StreamerPro4.Core/Diagnostics/ReportRedactor.cs`)

1. Las claves que hay en la PC, tal cual y escapadas: las de cada plataforma (descifradas con DPAPI solo en memoria),
   cualquier ajuste `Protected…` o con Token/Secret/Password en el nombre (el token del Stream Deck incluido) y las
   que la app ya registró.
2. Formatos: Twitch `live_…`, YouTube `xxxx-xxxx-xxxx-xxxx-xxxx`, Kick `sk_…`, Facebook `FB-…`, `?secret=`, `key=`,
   `token=`, `streamid=`/`passphrase=` (SRT), la clave en la ruta de `rtmp://servidor/app/CLAVE` (en corillo.live el canal
   se deja: es público), `usuario:clave@`, `Bearer …`, JWT, tokens de Discord, webhooks (Discord, Slack, `/webhooks/`),
   `password:`/`token:`/`clave:`… y cadenas al azar largas (última capa, medida: 99.6 % de 40 000 claves de 32 letras).
3. La persona: `C:\Users\<nombre>` (y `/`, `\\?\`, `%5C`, `%20`, Usuarios), el nombre de usuario y del equipo sueltos,
   `\\SERVIDOR\carpeta`, correos e IP (IPv4 e IPv6; se dejan 127.0.0.1 y las versiones de driver).

El servidor lo vuelve a tachar con las mismas reglas por si acaso, y no guarda la IP.

## Costo

Mientras no se abre la ventana: escribir y borrar `sesion-abierta.json` (al abrir y al cerrar), anotar en memoria los
eventos que ya iban a Actividad (40 como mucho) y sumar tres números por segundo en el reloj que ya existía. Ningún
reloj ni hilo nuevo. Todo lo pesado (leer el registro, tachar, comprimir, enviar) va fuera del hilo de la interfaz,
con 20 s de límite por intento y un solo reintento.

## Configuración

`ajustes.json` → `ReportUrl` (de fábrica `https://api.corillo.live/api/sp4/informe`); `--report-url` para pruebas.
Solo HTTPS (o HTTP a la misma PC).

## Pruebas

- Unitarias (`StreamerPro4.Tests/ReportRedactorTests.cs`): claves reales de cada plataforma, rutas de Windows de
  todas las formas, líneas normales que no deben cambiar (sacadas de registros reales del CI), el informe completo,
  el recorte del registro, la marca de sesión, el envío (reintento único, límite de tiempo, 429/413, respuesta rara),
  picos y resumen.
- CI (`AutoTest.Report.cs` y el paso «Informe de diagnóstico»): se plantan claves en `sp4.log` y en los ajustes, se
  abre la ventana real, se ve, se guarda y se envía por HTTP a un receptor local; el autotest y el CI (con su propia
  copia de las claves, la del canal de pruebas, el usuario y el equipo del runner) revisan que no quede nada; se mide
  que la interfaz no se trabe y que sin servidor falle rápido. `--autotest-reopen` revisa que se note el cierre
  inesperado. Capturas 95–99.
