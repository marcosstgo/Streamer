# Avisos de terceros / Third-party notices

Streamer Pro © 2026 Marcos Santiago — distribuido bajo **GPL-3.0-or-later** (ver `LICENSE`).
Los nombres «Streamer Pro» y «Corillo», y sus logos, no están cubiertos por esta licencia.

Streamer Pro usa o distribuye estos componentes de terceros:

| Componente | Licencia | Dónde |
|---|---|---|
| **OBS Studio / libobs** (núcleo de captura y transmisión) — https://github.com/obsproject/obs-studio | GPL-2.0-or-later | Streamer Pro 4 (en desarrollo, rama `streamer-pro-4`): se distribuye un subconjunto del paquete oficial de OBS 33.0.3 sin modificar, en la carpeta `obs\`. Código fuente de esa versión: https://github.com/obsproject/obs-studio/tree/33.0.3. Streamer Pro no está afiliado con el proyecto OBS. |
| **obs-vst3** (efectos VST3, del código de OBS Studio 33.1.0) — https://github.com/obsproject/obs-studio | GPL-2.0-or-later | Streamer Pro 4: `obs\core\sp-vst3\`, versión modificada (sin Qt). Los cambios y cómo compilarla están en `StreamerPro4/nativo/vst3` de nuestro repositorio. |
| **VST 3 SDK** 3.8.0 — © Steinberg Media Technologies GmbH — https://github.com/steinbergmedia/vst3sdk | MIT | Streamer Pro 4: dentro de `sp-vst3.dll` y `sp-vst3-lista.exe`; texto de la licencia en `licencias\VST3-SDK-MIT.txt`. VST es una marca registrada de Steinberg Media Technologies GmbH. |
| **ZL Equalizer 2** y **ZL Compressor** — © ZL Audio — https://github.com/ZL-Audio | AGPL-3.0 | No van incluidos: si la persona lo pide, la app los baja sin modificar de la página de su autor. Streamer Pro no está afiliado con ZL Audio. |
| **FFmpeg** — https://ffmpeg.org | GPL (compilación con x264) | La app lo descarga (compilación de gyan.dev); ver `LICENSE-FFMPEG.txt`. |
| **x264** — https://www.videolan.org/developers/x264.html | GPL-2.0-or-later | Incluido en las compilaciones de FFmpeg y OBS. |
| **Outfit** (tipografía) — https://github.com/Outfitio/Outfit-Fonts — © 2021 The Outfit Project Authors | SIL Open Font License 1.1 | Streamer Pro 4 (incluida en la app; texto de la licencia en `licencias\Outfit-OFL.txt`). |
| **Tipografías de los títulos**: Abril Fatface, Anton, Archivo Black, Audiowide, Bangers, Bebas Neue, Cinzel, Courier Prime, Great Vibes, Kaushan Script, Limelight, Montserrat, Oswald, Pacifico, Playfair Display, Press Start 2P, Righteous, Russo One, Share Tech Mono, Sora y Tilt Neon — https://fonts.google.com | SIL Open Font License 1.1 | Streamer Pro 4 (incluidas en la app; la licencia y los autores de cada una, en `licencias\<nombre>-OFL.txt`). Cinzel, Montserrat, Oswald, Playfair Display, Sora y Tilt Neon llevan el grosor fijo y se llaman «SP4 …» porque son versiones modificadas. |
| **Visual C++ Runtime** (`vcruntime140.dll`, `vcruntime140_1.dll`, `msvcp140.dll`) — © Microsoft Corporation | Términos de redistribución de Microsoft Visual Studio | Streamer Pro 4: copias sin modificar junto a la app, porque OBS las necesita. No se instalan en Windows. |
| **MediaMTX** — https://github.com/bluenviron/mediamtx | MIT | Solo en las pruebas automáticas (CI), no se distribuye con la app. |

El código fuente completo de Streamer Pro está en https://github.com/marcosstgo/Streamer.
Los códigos fuente de OBS Studio, FFmpeg y x264 están en sus enlaces de arriba.
