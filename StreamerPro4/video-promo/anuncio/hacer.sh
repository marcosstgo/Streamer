#!/usr/bin/env bash
# Arma el anuncio completo: video mudo (16:9 y 9:16) con anuncio.html y luego el audio con mezclar.py.
# Con la cámara: ./hacer.sh CLIP_DE_LA_CAMARA.mov [segundo_de_inicio]  (saca los cuadros a assets/camara/ y la usa
# en todas las escenas: en grande en la primera y en la burbuja después). Sin argumento: usa lo que haya en assets/camara/.
set -euo pipefail
cd "$(dirname "$0")"
N=""; curl -s 127.0.0.1:9997/v3/paths/list | grep -q '"name":"[^p]' && N="nice -n 15"
if [ $# -ge 1 ]; then
  rm -rf assets/camara assets/c1 assets/c5 && mkdir -p assets/camara
  # 4 s de la cámara, 30 fps, recorte 16:9 de la parte de arriba (la cara; abajo suele haber teclado o laptop)
  $N ffmpeg -hide_banner -loglevel error -y -ss "${2:-0}" -t 4 -i "$1" \
    -vf "crop=iw:ih*0.86:0:0,scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720,fps=30" -q:v 3 assets/camara/%04d.jpg
  echo "cámara: $(ls assets/camara | wc -l) cuadros"
fi
mkdir -p salida
$N node render.js video salida/mudo-16x9.mp4
$N node render.js video salida/mudo-9x16.mp4 v
python3 mezclar.py salida/mudo-16x9.mp4 anuncio-16x9.mp4
python3 mezclar.py salida/mudo-9x16.mp4 anuncio-9x16.mp4
ffmpeg -hide_banner -loglevel error -y -i anuncio-16x9.mp4 -vf "fps=1/2.5,scale=480:-2,tile=4x3" -frames:v 1 anuncio-16x9-hoja.png
ffmpeg -hide_banner -loglevel error -y -i anuncio-9x16.mp4 -vf "fps=1/2.5,scale=270:-2,tile=6x2" -frames:v 1 anuncio-9x16-hoja.png
echo "listo: anuncio-16x9.mp4 y anuncio-9x16.mp4"
