<p align="center">
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-anuncio.webp" alt="Streamer Pro 4 en acción: horizontal y vertical a la vez, y la cámara cambiando de estilo en dos clics" width="900"/>
</p>

<h1 align="center">Streamer Pro 4</h1>

<p align="center">
  <b>Transmite y graba tus partidas con el motor de OBS Studio, en una sola pantalla sencilla.</b><br/>
  Gratis, en español, sin cuenta, sin anuncios y sin rastreo. Hecho en Puerto Rico 🇵🇷
</p>

<p align="center">
  <a href="https://github.com/marcosstgo/Streamer/releases"><b>⬇ Descargar la beta</b></a> ·
  <a href="https://corillo.live/streamer-pro">corillo.live/streamer-pro</a> ·
  <a href="https://discord.gg/ZYNcxv5H2R">Soporte en Discord</a>
</p>

---

## Por qué Streamer Pro

Por dentro lleva el **motor de OBS Studio**, el proyecto libre que usan millones de streamers: la misma captura, la misma
codificación y la misma calidad. Streamer Pro lo envuelve en una sola pantalla pensada para salir en vivo rápido, con lo
más común (cámara con estilo, vertical, clips, color) listo con un clic.

- **Confiable.** Si se cae tu internet, vuelve a conectar solo. No te deja a mitad del stream.
- **Liviano.** Con tarjeta NVIDIA, AMD o Intel, la tarjeta hace el trabajo del stream y el procesador queda para tu juego.
- **Seguro.** Tus claves se guardan cifradas en tu PC y nunca se mandan a otra plataforma.
- **Nítido.** Horizontal y vertical a 1080p de fábrica. También con el monitor en **HDR**, sin que se vea negro ni quemado.

## Lo que te resuelve

| | |
|---|---|
| 🎮 **Horizontal y vertical a la vez** | Twitch o YouTube y TikTok desde una sola escena. O transmites el horizontal y el vertical se graba para tus reels. |
| 📹 **Cámara con estilo en dos clics** | Esquinas redondas, círculo, borde y sombra, listos para escoger. |
| 🎨 **Color de cine, si lo quieres** | Más de 350 looks (LUT) listos, incluidos los de cámaras que graban en Log: Sony, Panasonic, Canon, Fujifilm, Nikon y DJI. |
| ✂️ **Clips con una tecla** | Pasó la jugada: Ctrl+Alt+C y se guardan los últimos segundos, aunque estés dentro del juego. |
| ⏺ **Graba sin transmitir** | Guarda la partida para editarla: horizontal, vertical o los dos. Sin clave y sin internet. |
| 🎙 **Audio claro** | El juego baja solo cuando hablas y el ruido del micrófono se va. Todo viene apagado: tú decides. |
| 📶 **El bitrate ideal para tu internet** | Antes de salir, mide tu conexión y te dice qué calidad aguanta sin que se trabe. |
| 🔄 **Se actualiza con un clic** | Te avisa cuando hay versión nueva y se pone al día sin tocar tus escenas. Nunca mientras estás en vivo. |
| 🎛 **Control desde el Stream Deck** | Sal en vivo, cambia de escena y guarda clips con un botón. El plugin viene en la descarga. |
| 🛡 **Juegos con anti-trampas** | Si un juego no deja capturarse (como Roblox), te avisa y lo cambia a «Ventana» con un botón. |

Sale a **Corillo, Twitch, YouTube, Kick, Facebook, TikTok** o a cualquier servidor RTMP o RTMPS.

<p align="center">
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-horizontal-y-vertical.webp" alt="Horizontal y vertical a la vez: el juego con la cámara en 16:9 y en 9:16 en la misma pantalla" width="880"/>
</p>

<p align="center">
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-camara-con-estilo.webp" alt="Panel de estilo: la cámara con borde anaranjado y sombra sobre el juego" width="436"/>
  &nbsp;
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-vertical.webp" alt="Solo vertical 9:16: la cámara arriba y el juego abajo, listo para TikTok" width="436"/>
</p>

<p align="center">
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-plataformas.webp" alt="Ajustes: escoge tu plataforma y pega tu clave" width="436"/>
  &nbsp;
  <img src="https://corillo.live/streamer-pro/v4/github/sp4-stream-deck.webp" alt="Ajustes: control desde el Stream Deck" width="436"/>
</p>

<p align="center">
  <img src="docs/sp4/galeria-luts.webp" alt="Galería de LUTs: looks de color para cámaras en Log y looks de Corillo" width="720"/>
</p>

## De la descarga a en vivo

1. **Descarga** el `.zip` de la [beta más reciente](https://github.com/marcosstgo/Streamer/releases) y descomprímelo
   en una carpeta, por ejemplo `C:\Streamer Pro`. No hace falta instalar nada: ni .NET ni OBS.
2. **Abre** `StreamerPro4.exe`. La primera vez arma la escena con tu pantalla, el audio del escritorio y tu micrófono.
3. En **Ajustes** (el engranaje) escoge tu plataforma y pega tu clave.
4. Dale a **SALIR EN VIVO**.

**Necesitas:** Windows 10 u 11 de 64 bits. Tarjeta NVIDIA, AMD o Intel recomendada (sin ella codifica con el procesador).

> **Es una beta.** Cada versión se prueba en PCs reales con NVIDIA, AMD y HDR. Si algo falla, en Créditos está
> **Enviar informe**: manda el registro de la app, con tus claves tachadas, y te da un código para que lo busquemos.

## Cómo se construye cada versión

Cada cambio pasa por pruebas automáticas en GitHub antes de publicarse:

1. **Pruebas de la lógica** (`dotnet test`): ajustes, clave cifrada, direcciones de cada plataforma, actualizaciones.
2. **Motor de OBS oficial**: baja el paquete oficial de OBS Studio 33.0.3 del GitHub de OBS, sin modificarlo.
3. **La app transmite de verdad**: abre `StreamerPro4.exe`, sale en vivo al canal de pruebas de Corillo y exige bytes
   enviados, vista previa, medidores moviéndose y 0 cuadros perdidos. Guarda capturas de cada pantalla.
4. **Prueba de red**: con la conexión limitada y con el puerto cifrado bloqueado, comprueba que se adapta y sigue en vivo.
5. **Prueba del actualizador**: con un paquete dañado no cambia nada; si la versión nueva falla, vuelve atrás sola.
6. **Publica** solo con una etiqueta `v4…`: el `.zip` y su huella SHA-256.

Además, cada cambio lo leen dos revisores automáticos (Codex y DeepSeek) y se prueba en las PCs de los probadores.

El código de Streamer Pro 4 está en la rama [`streamer-pro-4`](https://github.com/marcosstgo/Streamer/tree/streamer-pro-4)
(carpeta `StreamerPro4/`, .NET 8 y WPF). Para compilarlo:

```
git clone -b streamer-pro-4 https://github.com/marcosstgo/Streamer.git
cd Streamer/StreamerPro4
dotnet build StreamerPro4/StreamerPro4.csproj -c Release
dotnet test StreamerPro4.Tests
```

## Equipo

<p align="center">
  <img src="docs/sp4/creditos.png" alt="Ventana de Créditos de Streamer Pro 4 beta 9" width="420"/>
</p>

- **Marcos Santiago**: idea, dirección, diseño y pruebas en vivo.
- **Claude (Anthropic)**: código, arquitectura y pruebas automáticas con Claude Code.
- **Marco Antonio, Adrián Yaziel y Loann Javier**: probadores de cada beta en sus PCs (NVIDIA, AMD y HDR).
- **[Corillo](https://corillo.live)**: la comunidad y la plataforma de streaming de Puerto Rico.

**Tecnología:** [OBS Studio / libobs](https://obsproject.com) (captura, composición, codificación, RTMP y RTMPS, HDR),
[FFmpeg](https://ffmpeg.org) y x264. Gracias al equipo y a la comunidad de OBS Studio: sin su trabajo libre, Streamer Pro
no existiría. Streamer Pro no está afiliado con el proyecto OBS.

---

## In English

**Streamer Pro 4** is a free Windows app to stream and record your games, built on the **OBS Studio engine (libobs)**
with a simpler, single-screen interface: horizontal and vertical at the same time, camera styles in two clicks, 350+
color LUTs, one-key clips, auto-reconnect, encrypted stream keys and HDR monitor support. No account, no ads, no
tracking. Available in Spanish and English. [Download the beta](https://github.com/marcosstgo/Streamer/releases).

---

## Streamer Pro 3 (versión anterior)

Streamer Pro 3.x, basado en FFmpeg (listas de reproducción, carpetas, URL y captura), **ya no se desarrolla**.
Su última versión sigue en [Releases → Latest](https://github.com/marcosstgo/Streamer/releases/latest) y su código está en
`Streamer/` de esta rama. Notas técnicas: [`RELEASE.md`](RELEASE.md), [`docs/FOLDER_MODE.md`](docs/FOLDER_MODE.md),
[`docs/OPERATIONS.md`](docs/OPERATIONS.md).

---

## Licencia

Streamer Pro es software libre bajo **GPL-3.0-or-later** (ver [`LICENSE`](LICENSE)). Componentes de terceros
(OBS Studio/libobs, FFmpeg, x264): [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). Los nombres y logos de
Streamer Pro y Corillo no están cubiertos por la licencia.

*Hecho con cariño en Puerto Rico* 🇵🇷
