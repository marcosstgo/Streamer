<p align="center">
  <img src="Streamer/streamerpro.svg" alt="Logo de Streamer Pro" width="112" height="112"/>
</p>

<h1 align="center">Streamer Pro</h1>

<p align="center">
  <strong>Transmite con el motor de OBS, sin la complicación.</strong><br/>
  <sub>Hecho con cariño para los gamers, en Puerto Rico 🇵🇷 · <a href="#english">English below</a></sub>
</p>

<p align="center">
  <a href="https://github.com/marcosstgo/Streamer/releases/tag/v3.1.0"><img src="https://img.shields.io/github/v/release/marcosstgo/Streamer?label=estable&color=2ea44f" alt="Versión estable"/></a>
  <a href="https://corillo.live/streamer-pro/4/"><img src="https://img.shields.io/github/v/release/marcosstgo/Streamer?include_prereleases&sort=semver&label=beta&color=ff6a3d" alt="Beta más reciente"/></a>
  <a href="https://github.com/marcosstgo/Streamer/releases"><img src="https://img.shields.io/github/downloads/marcosstgo/Streamer/total?label=descargas&color=173383" alt="Descargas"/></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/marcosstgo/Streamer?label=licencia&color=555" alt="Licencia GPL-3.0"/></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011%20(x64)-0078D4?logo=windows&logoColor=white" alt="Windows 10 y 11, 64 bits"/>
  <img src="https://img.shields.io/badge/Hecho%20en-Puerto%20Rico%20%F0%9F%87%B5%F0%9F%87%B7-06143f" alt="Hecho en Puerto Rico"/>
  <a href="https://github.com/marcosstgo/Streamer"><img src="https://img.shields.io/github/stars/marcosstgo/Streamer?label=estrellas&style=social" alt="Estrellas en GitHub"/></a>
</p>

<p align="center">
  <a href="https://corillo.live/streamer-pro/4/"><img src="https://img.shields.io/badge/Descargar-Streamer%20Pro%204%20beta-ff6a3d?style=for-the-badge&logo=windows&logoColor=white" alt="Descargar Streamer Pro 4 beta"/></a>
  &nbsp;
  <a href="https://github.com/marcosstgo/Streamer/releases/tag/v3.1.0"><img src="https://img.shields.io/badge/Estable-Streamer%20Pro%203.1.0-2ea44f?style=for-the-badge&logo=windows&logoColor=white" alt="Descargar Streamer Pro 3.1.0 estable"/></a>
</p>

<p align="center">
  <sub>La beta también está en <a href="https://github.com/marcosstgo/Streamer/releases?q=v4&amp;expanded=true">GitHub Releases</a> (archivo <code>StreamerPro4-…-win-x64.zip</code>, con su <code>.sha256</code>).</sub>
</p>

<!-- IMAGENES: capturas del CI (runner sin tarjeta de video, fuentes de prueba). Se cambian por capturas reales de la PC de Marcos. -->
<p align="center">
  <img src="docs/img/sp4-estudio-camara.webp" alt="Streamer Pro 4 en vivo: escenas y fuentes a la izquierda, vista previa con la cámara en círculo con borde al centro, mezclador de audio abajo y datos de la transmisión a la derecha" width="900"/>
  <br/>
  <sub>Streamer Pro 4 beta 4 transmitiendo, con la cámara en círculo con borde. Captura de una prueba automática con fuentes de prueba (sin tarjeta de video, por eso el CPU alto).</sub>
</p>

---

## Qué es

**Streamer Pro** es una app gratis y de código abierto para salir en vivo desde Windows. La versión 4 usa por dentro el
**mismo motor que OBS Studio** ([libobs](https://github.com/obsproject/obs-studio)), con una interfaz nueva pensada para
que configures menos y juegues más: abres, pones tu clave y le das a **SALIR EN VIVO**.

Está hecha para la comunidad de [Corillo](https://corillo.live) y para demostrar que en Puerto Rico podemos hacer buen software.
Transmite a Corillo, Twitch, YouTube, Kick, Facebook o cualquier servidor RTMP.

| Versión | Para quién | Qué es |
|---|---|---|
| **Streamer Pro 4** (beta) | Quien quiera escenas, cámara y mezclador | Motor de OBS, interfaz nueva. Le faltan cosas y puede fallar: es beta. |
| **Streamer Pro 3.1.0** (estable) | Quien transmite todos los días | Un solo `.exe` con FFmpeg: carpetas, archivos, fuentes en línea y pantalla. |

Las dos pueden estar en la misma PC sin tocarse.

## Por qué Streamer Pro

Cuatro cosas que no se negocian: **confiable, estable, seguro y nítido**. Y con pruebas, no con promesas.

| | Cómo se cumple |
|---|---|
| **Estable** | **63 minutos** de Battlefield 6 en partida transmitiendo **sin perder un cuadro**. 25 minutos de Bodycam con captura de juego: 0 cuadros perdidos. |
| **Nítido** | **NVENC** (la tarjeta NVIDIA hace el trabajo): 1080p a 6000 kbps de fábrica con ~7 % de CPU. Sin NVIDIA, usa x264 en el procesador. |
| **Compatible con anticheat** | La misma captura de juego de OBS. Probada 63 minutos en Battlefield 6 sin problemas. |
| **Seguro** | Las actualizaciones se **verifican con SHA-256** antes de instalar; si algo no cuadra, no se cambia nada, y si falla a medias vuelve a la versión anterior. Tu clave se guarda **cifrada con DPAPI** (solo tu usuario de Windows la puede leer), una por plataforma, y nunca sale en los registros. |
| **Confiable** | Todo lo extra es **opcional y viene apagado de fábrica**. Nunca se actualiza mientras estás en vivo. Cada función nueva se **mide (CPU, tarjeta, memoria y cuadros) antes de salir**: si empeora el rendimiento, no sale. |
| **Abierto** | Código completo aquí, bajo GPL-3.0. Lo puedes leer, compilar y auditar. |

## Qué trae

✅ = ya está en la **beta 4** (publicada) · 🔜 = **en la próxima beta** (hecho en una rama, todavía no publicado)

### Transmitir
- ✅ **Corillo, Twitch, YouTube, Kick, Facebook** o tu propio servidor (RTMP y RTMPS). Escoges la plataforma y pone la dirección sola.
- ✅ **Una clave por plataforma**: la de Corillo nunca se manda a Twitch ni a otra. Si falta la clave, te lo dice antes de salir.
- ✅ **NVENC o x264**, 1080p a 6000 kbps de fábrica, con bitrate, cuadros perdidos y CPU a la vista mientras transmites.

### Escenas y fuentes
- ✅ **Escenas** que cambias con un clic, en vivo, con vista previa de lo que sale al aire.
- ✅ Fuentes: **pantalla, ventana, captura de juego, cámara, video en loop, imagen** (con transparencia, sirve de overlay) y **audio**.
- ✅ **Mover y agrandar** cualquier fuente con el ratón, con imán a los bordes, y **plantillas de posición** con un clic.
- ✅ **Música de una carpeta**: en orden o aleatorio, con anterior, pausa y siguiente.

### Cámara con estilo
- ✅ **Limpia, redondeada, círculo o con borde** de color, con sombra suave. La tarjeta de video lo dibuja de una pasada; «Limpia» no gasta nada.
- 🔜 **Acercar y encuadrar** dentro de la forma (zoom de 1× a 3×).

### Audio
- ✅ **Mezclador** con volumen y medidor por fuente.
- ✅ **Bajar el juego cuando hablas** (ducking): escoges qué baja y un botón **Calibrar** mide tu voz. Opcional.
- ✅ **Quitar el ruido del micrófono** con RNNoise. Opcional.
- 🔜 **Escuchar 🎧**: oír una fuente en tus audífonos sin cambiar lo que sale al aire.

### Vertical 9:16 (próximamente)
- 🔜 **Horizontal y vertical a la vez**, con una sola captura: el vertical con sus propias plantillas (cámara arriba, juego abajo…), su propio estilo y su propia salida. Llega en la **beta 5**.

<!-- IMAGEN: captura del CI; se cambia por una real de la PC de Marcos. -->
<p align="center">
  <img src="docs/img/sp4-vertical-ambos.webp" alt="Streamer Pro 4 transmitiendo en horizontal y vertical a la vez: dos vistas previas lado a lado, cada una con su etiqueta EN VIVO" width="760"/>
  <br/>
  <sub>Adelanto de la próxima beta: horizontal y vertical en vivo a la vez (prueba automática). Todavía no está publicado.</sub>
</p>

### Color y LUTs (próximamente)
- 🔜 **LUTs** (`.cube` o `.png`) con intensidad de 0 a 100 %, para cámaras en Log (S-Log3, V-Log) o para darle un look a tu cámara.
- 🔜 **Galería de LUTs** con miniaturas, grupos, búsqueda, favoritos y tu propia carpeta.

<!-- IMAGEN: captura del CI; se cambia por una real de la PC de Marcos. -->
<p align="center">
  <img src="docs/img/sp4-galeria-luts.webp" alt="Galería de LUTs de Streamer Pro 4: miniaturas de cada LUT agrupadas por carpeta, con filtros por tipo de entrada y búsqueda" width="600"/>
  <br/>
  <sub>Galería de LUTs de la próxima beta (prueba automática). Todavía no está publicada.</sub>
</p>

### Actualizaciones automáticas
- ✅ Al abrir, te avisa si hay una versión nueva y se pone al día **con un clic**, sin tocar tus escenas ni tu clave. Verificada con SHA-256 y con vuelta atrás si algo falla.

## Streamer Pro vs OBS Studio

Streamer Pro 4 **no compite con OBS: lo usa**. OBS Studio es el motor, y es un proyecto enorme y excelente.
Streamer Pro le pone una interfaz más sencilla encima. Así está hoy, con honestidad:

| | Streamer Pro 4 | OBS Studio |
|---|---|---|
| Primera vez | Abre con una escena lista (pantalla, audio del escritorio y micrófono) | Armas tus escenas desde cero (tiene un asistente para el video) |
| Plataformas | Escoges la plataforma; una clave guardada por cada una | Lista de servicios; una clave a la vez |
| Cámara en círculo o con borde | Un clic | Con máscaras, filtros o plugins |
| Bajar el juego cuando hablas | Un interruptor y «Calibrar» | Compresor con sidechain, configurado a mano |
| Idioma | Pensado en español primero | Muchos idiomas |
| Plugins | ❌ No (todavía) | ✅ Miles |
| Fuentes de navegador (alertas, overlays web) | ❌ Todavía no | ✅ Sí |
| Filtros (croma, corrección de color, recorte…) | Pocos: estilo de cámara y quitar ruido | ✅ Muchísimos |
| Grabar a disco | ❌ Todavía no | ✅ Sí |
| Sistemas | Solo Windows 10/11 de 64 bits | Windows, macOS y Linux |

Si necesitas algo de la columna de OBS hoy, **usa OBS**. Si quieres salir en vivo rápido y bien, prueba Streamer Pro.

## Requisitos

- **Windows 10 u 11, 64 bits.**
- **Tarjeta NVIDIA recomendada** (para NVENC). Sin NVIDIA funciona igual con **x264** en el procesador, que trabaja más.
- No hay que instalar .NET ni OBS: todo va dentro de la carpeta.

## Instalar

1. Baja el `.zip` de la [página de Streamer Pro 4](https://corillo.live/streamer-pro/4/) o de [GitHub Releases](https://github.com/marcosstgo/Streamer/releases?q=v4&expanded=true).
2. Descomprímelo en una carpeta suya, por ejemplo `C:\StreamerPro4`.
3. Abre `StreamerPro4.exe`, pon tu plataforma y tu clave en **Ajustes** y dale a **SALIR EN VIVO**.

### Windows puede avisar (SmartScreen)

Streamer Pro **todavía no está firmado digitalmente**. Por eso Windows puede decir que es una app desconocida:
dale a **Más información → Ejecutar de todas formas**.

Antes, si quieres, **verifica que el archivo es el original** con su SHA-256. Cada versión trae un `.sha256` al lado del archivo.
En PowerShell, en la carpeta donde lo bajaste:

```powershell
# Calcula la huella del archivo que bajaste
Get-FileHash .\StreamerPro4-4.0.0-beta.4-win-x64.zip -Algorithm SHA256

# Compárala con la publicada (debe ser exactamente la misma)
Get-Content .\StreamerPro4-4.0.0-beta.4-win-x64.zip.sha256
```

Si no coinciden, **no lo abras** y avísanos.

## Ayuda, errores e ideas

- ¿Algo falló o tienes una idea? Abre un [issue](https://github.com/marcosstgo/Streamer/issues) o escríbenos en el [Discord de Corillo](https://corillo.live/discord/).
  Ayuda mucho el archivo `%APPDATA%\StreamerPro4\sp4.log` (no tiene tu clave).
- Si encuentras un **problema de seguridad**, no pongas los detalles en un issue público: avísanos por mensaje privado en el Discord.
- ¿Quieres aportar código? Mira [`CONTRIBUTING.md`](CONTRIBUTING.md). El código de Streamer Pro 4 está en la rama
  [`streamer-pro-4`](https://github.com/marcosstgo/Streamer/tree/streamer-pro-4/StreamerPro4), con su propio
  [README técnico](https://github.com/marcosstgo/Streamer/blob/streamer-pro-4/StreamerPro4/README.md).

<p align="center">
  <strong>⭐ Si te gusta, dale una estrella.</strong><br/>
  <sub>Es gratis, toma un segundo y ayuda a que otros streamers confíen en el proyecto.</sub>
</p>

<details>
<summary><strong>Streamer Pro 3 (estable): compilar y documentación</strong></summary>

Streamer Pro 3 usa FFmpeg: carpetas, archivos, fuentes en línea y captura de pantalla, con perfiles de calidad,
inicio programado, logo encima y recuperación automática si la transmisión se congela.

```
git clone https://github.com/marcosstgo/Streamer.git
cd Streamer
dotnet build Streamer/Streamer.csproj -c Release
dotnet publish Streamer/Streamer.csproj /p:PublishProfile="Properties\PublishProfiles\Release-win-x64.pubxml"
```

- Proceso de release y actualización automática: [`RELEASE.md`](RELEASE.md)
- Modo Carpeta: [`docs/FOLDER_MODE.md`](docs/FOLDER_MODE.md)
- Operación, registros y pruebas: [`docs/OPERATIONS.md`](docs/OPERATIONS.md)
- Cambios: [`CHANGELOG.md`](CHANGELOG.md)

</details>

<!-- CREDITOS: pendiente del sí de Marcos -->
## Créditos

- **Autor y arquitecto de software: Marcos Santiago** ([corillo.live](https://corillo.live)).
- Decisiones técnicas:
  - **libobs** (el motor de OBS Studio) como motor de captura, mezcla y transmisión.
  - **NVENC a 1080p y 6000 kbps** de fábrica.
  - **Captura de juego compatible con anticheat** (la de OBS).
  - **RTMP a Corillo** (servidor MediaMTX) y a cualquier plataforma.
- Implementación asistida por **Claude Code** (Anthropic).
- Gracias al **[OBS Project](https://obsproject.com)** y a sus colaboradores: Streamer Pro 4 existe porque OBS Studio es
  libre. Streamer Pro no está afiliado al OBS Project.
- Streamer Pro 3 usa [FFmpeg](https://ffmpeg.org/).
<!-- /CREDITOS -->

## Licencia

Streamer Pro es software libre bajo **GPL-3.0-or-later** (ver [`LICENSE`](LICENSE)). Incluye partes de
**OBS Studio / libobs** (GPL-2.0-or-later), además de FFmpeg y x264: ver [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
Los nombres y logos de Streamer Pro y Corillo no están cubiertos por la licencia.

---

<a id="english"></a>

## English

**Streamer Pro** — *Stream with the OBS engine, without the hassle.*

A free, open-source live-streaming app for Windows, made with care for gamers in Puerto Rico 🇵🇷.
Version 4 runs on the **same engine as OBS Studio** ([libobs](https://github.com/obsproject/obs-studio)) with a new,
simpler interface: open it, paste your key, hit **GO LIVE**. The interface is Spanish-first.

- **Download:** [Streamer Pro 4 beta](https://corillo.live/streamer-pro/4/) · [Stable 3.1.0](https://github.com/marcosstgo/Streamer/releases/tag/v3.1.0) · [All releases](https://github.com/marcosstgo/Streamer/releases)
- **Requirements:** Windows 10/11 x64. NVIDIA GPU recommended (NVENC); falls back to x264 on the CPU. No .NET or OBS install needed.

### Why

- **Stable:** 63 minutes of Battlefield 6 live with **0 dropped frames**.
- **Sharp:** NVENC, 1080p at 6000 kbps by default, ~7 % CPU.
- **Anti-cheat friendly:** uses OBS's own game capture (63 min in BF6, no issues).
- **Secure:** updates are **verified with SHA-256** and roll back if anything fails; stream keys are **encrypted with DPAPI**, one per platform, never written to logs.
- **Reliable:** every extra is **optional and off by default**; it never updates while you are live; performance is **measured before every release**.

### Features

✅ in the released **beta 4** · 🔜 **in the next beta** (built on a branch, not released yet)

- ✅ Stream to **Corillo, Twitch, YouTube, Kick, Facebook** or a custom RTMP/RTMPS server, one saved key per platform.
- ✅ **Scenes** and sources: screen, window, game capture, camera, looping video, image, audio; drag and resize with snapping.
- ✅ **Styled camera:** rounded, circle or bordered, with a soft shadow.
- ✅ **Audio:** mixer with meters, **ducking** with a Calibrate button, **RNNoise** mic noise removal.
- ✅ **Music from a folder** and **automatic updates**.
- 🔜 **Vertical 9:16** at the same time as horizontal (beta 5), **color and LUTs** with a LUT gallery, **monitoring 🎧**, zoom inside the camera shape.

### vs OBS Studio

Streamer Pro builds **on top of** OBS — huge thanks to the OBS Project. It is simpler for the common case (ready-made
first scene, one-click camera shapes, a ducking switch), but OBS still does much more: **plugins, browser sources,
lots of filters, recording, macOS and Linux**. If you need those today, use OBS.

### SmartScreen and SHA-256

The app is **not code-signed yet**, so Windows SmartScreen may warn: *More info → Run anyway*. Verify the download first:
`Get-FileHash <file>.zip -Algorithm SHA256` must match the `.sha256` file published next to it in the release.

### Help and contributing

Open an [issue](https://github.com/marcosstgo/Streamer/issues) or join the [Corillo Discord](https://corillo.live/discord/).
See [`CONTRIBUTING.md`](CONTRIBUTING.md). **⭐ If you like it, give it a star.**

### License

GPL-3.0-or-later ([`LICENSE`](LICENSE)); includes OBS Studio / libobs parts under GPL-2.0-or-later
([`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)). Not affiliated with the OBS Project.

<!-- CREDITOS (EN): pendiente del sí de Marcos -->
Author and software architect: **Marcos Santiago**. Implementation assisted by Claude Code (Anthropic).
<!-- /CREDITOS -->
