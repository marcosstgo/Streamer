# Streamer Pro — instrucciones para Claude

- Hablarle a Marcos siempre en español. Él trabaja dictando: pasos cortos, uno a la vez.
- Esta carpeta (`C:\Streamer Pro\Streamer`) la crea `tools/preparar-pc.ps1`. La app compilada queda en `C:\Streamer Pro\app\`
  (doble clic en `PROBAR STREAMER PRO.bat`). Para recompilar después de un cambio, volver a correr el script.
- Todo cambio de código: rama, commit y push el mismo día (el repo es público: nada de claves, IPs ni datos personales).
  Nada de tags ni de publicar releases sin el sí de Marcos: un release publicado le llega a todos por el auto-update.
- Hay otra sesión de Claude en corillo-server que mide del lado del servidor (si la señal llega a Corillo, bitrate, fps, cortes).
  Coordinar con ella con SendMessage (ListAgents para ver su nombre) cuando se esté transmitiendo a Corillo.

## Prueba de la v3.0.3 (primera tarea)

1. Si ya había una versión vieja instalada con Corillo guardado, abrir la nueva y comprobar que el servidor dice
   `rtmp://media.corillo.live/live/` (la app corrige sola la dirección vieja).
2. Plataforma Corillo.live, la clave de Marcos, una fuente (archivo o carpeta), perfil 720p o 1080p, Start.
3. Dejarlo 10 minutos. Avisar a la sesión de corillo-server para que mida. Guardar el log (`streamer.log` junto al .exe).
4. Probar Stop y Start otra vez, y qué pasa si se desconecta el internet unos segundos (debe reconectar sola).
5. Resultado en una tabla: qué se probó, qué pasó, cuánto tardó.

La agenda completa de revisión y pruebas la lleva la sesión de corillo-server.
