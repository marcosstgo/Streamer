# Streamer Pro — instrucciones para Claude

- La nota para todo el equipo (rendimiento, revisiones y reglas) está en @AGENTS.md. Va primero.
- Hablarle a Marcos siempre en español. Él trabaja dictando: pasos cortos, uno a la vez.
- Esta carpeta (`C:\Streamer Pro\Streamer`) la crea `tools/preparar-pc.ps1` (si se clonó a mano, puede estar en otra ruta, p. ej. `C:\Proyectos\Streamer`). La app compilada queda en `C:\Streamer Pro\app\`
  (doble clic en `PROBAR STREAMER PRO.bat`). Para recompilar después de un cambio, volver a correr el script.
- Todo cambio de código: rama, commit y push el mismo día (el repo es público: nada de claves, IPs ni datos personales).
  Nada de tags ni de publicar releases sin el sí de Marcos: un release publicado le llega a todos por el auto-update.
- Hay otra sesión de Claude en corillo-server que mide del lado del servidor (si la señal llega a Corillo, bitrate, fps, cortes).
  Coordinar con ella con SendMessage (ListAgents para ver su nombre) cuando se esté transmitiendo a Corillo.

## Tareas en la PC (al día: 17-dic-2026)

Contexto: la revisión de diciembre encontró 14 errores graves (`docs/REVISION-2026-12.md` en la rama `marca-corillo`).
Ya están arreglados y probados en el CI: 221 unitarias, 8 de integración con MediaMTX y 4 contra el canal de pruebas de Corillo.
Falta lo que el CI no puede probar: una PC de verdad, con GPU NVIDIA, escritorio real e internet de casa.

### Tarea 1: Streamer Pro 3.1.0 (ya publicado; `marca-corillo` está en master)
1. Lo más fácil: bajar `Streamer.Pro.exe` del release v3.1.0 a `C:\Streamer Pro\app-nueva\` y comprobar su `.sha256` (no hace falta el SDK).
   Si hay que compilar (necesita el SDK de .NET 8):
   `git -C "C:\Streamer Pro\Streamer" fetch` y luego `git -C "C:\Streamer Pro\Streamer" checkout master`, y después
   `dotnet publish "C:\Streamer Pro\Streamer\Streamer\Streamer.csproj" -p:PublishProfile='Properties\PublishProfiles\Release-win-x64.pubxml' -p:PublishDir="C:\Streamer Pro\app-nueva\"`
   (el mismo perfil que usa `tools/preparar-pc.ps1`).
2. Cerrar la copia que Marcos usa a diario (si está abierta) y abrir la nueva. Revisar a ojo con Marcos:
   - el tema Corillo y el logo;
   - la ventana de Créditos (logo arriba; Claude, x264, OBS Studio, MediaMTX, Corillo; licencia GPL-3.0);
   - que el servidor de Corillo diga «En línea».
3. **La clave la escribe Marcos en la app. Nunca por el chat.**
   Prueba: modo **Carpeta** con 3–4 videos cortos de la PC, perfil 1080p, con NVENC. Start y 10 min al aire en su canal.
   Avisar a la sesión de corillo-server (ListAgents → SendMessage) al empezar y al terminar, para que mida.
4. Durante esos 10 min:
   - desconectar el internet (WiFi o cable) unos 20 s: debe volver solo;
   - Stop y Start rápido;
   - mirar el uso de CPU y GPU en el Administrador de tareas.
5. Modo **Pantalla** 2 min con NVENC (la captura que usa hoy: ddagrab).
6. Guardar `streamer.log` y hacer una tabla de resultados (qué, qué pasó, cuánto tardó).
   Mandar la tabla a la sesión de corillo-server, y a Marcos en corto.

### Tarea 2: prototipo con el núcleo de OBS (rama `obs-prototipo`)
1. Seguir `ObsProto/README.md` de esa rama: bajar el artefacto **ObsProto-pc** del último run de `obs-prototipo.yml`
   (`gh run download`), o compilar `ObsProto/` con el script de ese README.
2. Destino: el canal de Marcos (`rtmp://media.corillo.live/live/`), con la clave escrita por él con `Read-Host -MaskInput`.
   Sale en vivo en corillo.live mientras dure: avisarle.
3. Pruebas, en orden:
   - `--source monitor` con NVENC, 2 min;
   - audio del sistema y micrófono;
   - `--source game` en un juego **sin anticheat estricto**.
   **No probar `game` en Battlefield 6 en partida.** Si acaso, solo en el campo de tiro y con el sí de Marcos (Javelin: riesgo sin confirmar).
4. Comparar con la Tarea 1 (CPU, GPU, calidad a ojo) y con lo que usa Marcos en OBS.
   Resultado en una tabla, a la sesión de corillo-server.

La agenda completa de revisión y pruebas la lleva la sesión de corillo-server.
