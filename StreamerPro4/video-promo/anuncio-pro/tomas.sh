#!/usr/bin/env bash
# Saca las 3 tomas de la cámara del clip «Enthusiastic Gamer Playing Video Game at Night» (Envato, no va en git):
#   c1 = concentrado jugando (escena 1, en grande) · camara = sonriendo, ida y vuelta (burbujas) · c5 = celebra con los brazos arriba («Clip guardado»).
# Uso: ./tomas.sh CLIP.mov   y luego ./hacer.sh (sin argumento).
set -euo pipefail
cd "$(dirname "$0")"; F="$1"
V="crop=iw:ih*0.88:0:0,scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720,fps=30"
rm -rf assets/camara assets/c1 assets/c5 && mkdir -p assets/camara assets/c1 assets/c5
ffmpeg -hide_banner -loglevel error -y -ss 4.4 -t 4 -i "$F" -vf "$V" -q:v 2 assets/c1/%04d.jpg
ffmpeg -hide_banner -loglevel error -y -ss 8.75 -t 4 -i "$F" -vf "$V" -q:v 2 assets/c5/%04d.jpg
ffmpeg -hide_banner -loglevel error -y -ss 13.3 -t 3 -i "$F" -filter_complex "[0:v]$V,split[a][b];[b]reverse[r];[a][r]concat=n=2:v=1:a=0,setpts=N/30/TB" -q:v 2 assets/camara/%04d.jpg
echo "tomas: c1 $(ls assets/c1 | wc -l) · camara $(ls assets/camara | wc -l) · c5 $(ls assets/c5 | wc -l)"
