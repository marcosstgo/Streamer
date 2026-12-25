# Streamer.bot + Streamer Pro 4: que el chat marque los mejores momentos

Con [Streamer.bot](https://streamer.bot) (gratis, para Twitch, YouTube y Kick) tu chat o tus moderadores pueden
**guardar un clip** o **marcar el momento** sin que sueltes el control: un `!clip` en el chat o un canje de puntos del
canal, y Streamer Pro lo hace.

Funciona con el comando `sp4.exe`, que viene en la carpeta de Streamer Pro 4. No hace falta instalar nada más.

> Estado: los pasos están armados con el comando `sp4` (probado contra Streamer Pro en Windows). Falta probarlo dentro
> de Streamer.bot en una PC; cuando se pruebe, aquí irá también un paquete para importar de un solo clic.

## Antes

1. En Streamer Pro: **Ajustes → Stream Deck y botoneras** → prende **«Control local»** (guarda).
2. Busca dónde está `sp4.exe`: en la misma carpeta que `StreamerPro4.exe`. Copia la ruta completa, por ejemplo
   `C:\Programas\StreamerPro4\sp4.exe`.
3. Pruébalo: abre la terminal (Windows + R → `cmd`) y escribe la ruta con `estado` al final:
   `"C:\Programas\StreamerPro4\sp4.exe" estado`. Tiene que contestar algo como «sin transmitir · escena Principal».

`sp4` lee el token solo de los ajustes de Streamer Pro en esa PC: no lo tienes que pegar en Streamer.bot.

## Acción «SP4 · Clip» con !clip

1. En Streamer.bot, pestaña **Actions** → clic derecho → **Add** → nombre: `SP4 · Clip`.
2. En **Sub-Actions** → clic derecho → **Core → System → Run a Program**:
   - **Target**: la ruta de `sp4.exe`
   - **Arguments**: `clip --silencio`
3. (Opcional) Otro sub-action **Twitch → Chat → Send Message to Channel**: `🎬 ¡Clip guardado!`
4. Pestaña **Commands** → clic derecho → **Add**:
   - **Command**: `!clip`
   - **Permissions**: solo **Moderators** y **VIPs** (o quien tú quieras)
   - **Global Cooldown**: `30` segundos
   - **Action**: `SP4 · Clip`

Para que `!clip` funcione, Streamer Pro tiene que tener **«Clips con tecla»** prendido (Ajustes) y estar en vivo o
grabando.

## Acción «SP4 · Marcar» con !marca o puntos del canal

Igual que la de clip, con **Arguments**: `marcador --silencio`. El marcador queda en el `.txt` al lado de la grabación
(y como capítulo del MP4), así encuentras el momento al editar.

- Con el chat: comando `!marca`, para todos, con **User Cooldown** de 60 s y **Global Cooldown** de 15 s.
- Con puntos del canal: crea la recompensa en Twitch («Marca este momento»), y en la acción agrega el trigger
  **Twitch → Channel Reward → Reward Redemption** con esa recompensa.

## Otras ideas

| Quieres | Arguments |
|---|---|
| Que una recompensa cambie a la escena de la cámara | `escena Solo cámara --silencio` |
| Silenciar el micrófono desde un botón del panel de Streamer.bot | `mic silenciar --silencio` |
| Que un raid entrante guarde clip | `clip --silencio` con el trigger **Twitch → Raid** |
| Captura de pantalla con un comando de moderador | `captura --silencio` |

**No pongas en el chat** `vivo` ni `terminar`: eso solo desde la app o tus botones.

**Nunca metas texto del chat en Arguments** (variables como `%rawInput%`, `%input0%` o el nombre del usuario). Escribe
los argumentos fijos, como en esta guía. Si pones lo que escribe alguien, esa persona podría añadir otras órdenes
(cambiar de escena, apagar el micrófono…). Si quieres que el chat escoja entre varias cosas, haz una acción fija por
cada opción.

## Si no funciona

Abre la terminal y corre lo mismo que tiene la acción, sin `--silencio`: `sp4` dice qué pasa.

| Dice | Arréglalo |
|---|---|
| «El control local está apagado» | Ajustes → Stream Deck y botoneras → «Control local» |
| «No conecta con Streamer Pro» | Abre Streamer Pro |
| «No: Los clips están apagados…» | Ajustes → prende «Clips con tecla» |
| «No: No hay nada que marcar…» | Tienes que estar en vivo o grabando |
