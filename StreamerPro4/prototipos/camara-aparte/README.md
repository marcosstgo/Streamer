# Prototipo: la cámara en un programa aparte

**No es parte de la app todavía.** Responde a una pregunta: si el filtro DirectShow de una cámara virtual (GoPro Webcam y
parecidas) falla, ¿se puede caer solo la cámara y que la transmisión siga?

## Cómo va

- `Ayudante` (`sp4-camara.exe`) abre la cámara y copia cada cuadro a una memoria compartida de cuatro puestos.
- `Prueba/CamaraRemota.cs` es el lado de la app: lo lanza, pasa los cuadros a libobs, y lo vuelve a lanzar si se cae o si
  pasa 3 s sin cuadros. No se fía de los números que llegan: los revisa contra el tamaño que reservó.
- Si la app se cierra, aunque sea de golpe, Windows cierra también el programa de la cámara.

## Medido (RTX 4090, lienzo de 1080p60, 2-ene-2027)

| Qué | Resultado |
|---|---|
| Retraso añadido, 1080p60 | 1.5 ms (99 %: 2.7 ms) |
| Retraso añadido, 4K30 | 5.6 ms (99 %: 8.1 ms) |
| Cuadros perdidos | 0 |
| CPU con el filtro de GoPro, dentro de la app → aparte (suma de los dos) | 38 % → 34 % de un núcleo (aparte se descartan los cuadros de más antes de copiarlos) |
| RAM del programa aparte | 89 MB con el filtro de GoPro |
| Imagen contra `dshow_input` | idéntica |

Fallos a propósito (dos seguidos cada uno): leer memoria prohibida, dañar el montón y congelarse. La app siguió sin un cuadro
de retraso y la cámara volvió sola (corte de 1.3 s; 4.4 s si se congela). Con basura y medidas falsas en el canal, también.

## Falta

- **Probarlo con una GoPro de verdad mandando video.** Lo medido es con su pantalla de espera, y el cierre que se busca
  evitar no se ha repetido aquí.
- Medirlo en una PC sencilla y en tarjetas AMD e Intel, con un juego corriendo.
- Al quitar una cámara trancada, cerrar tarda hasta 3.5 s: en la app va fuera del hilo de la interfaz.
- Solo video sin comprimir (YUY2, UYVY, NV12, I420, RGB32) y sin audio: es para cámaras virtuales. Las webcams y capturadoras
  normales seguirían como hoy.
- Integrarlo en la app: qué cámaras van aparte, aviso en pantalla, ajustes de color y formato, y que solo arranque si se usa.

## Correrlo

    dotnet build Ayudante -c Release -r win-x64 --self-contained true -o <a>
    dotnet build Prueba   -c Release -r win-x64 --self-contained true -o <b>
    <b>\prueba-camara.exe <carpeta obs> <a>\sp4-camara.exe salida.json retraso|comparar|fallas|veces|huerfano ["GoPro Webcam:"] [veces]

## Con una GoPro HERO9 de verdad (2-ene-2027)

- Da su pantalla de espera unos 3 s, a veces un instante de color liso, y a los ~4 s el video. Igual dentro de la app que aparte (`mirar-dentro`, `mirar-aparte`).
- La forma de hoy, app entera: 12 arranques con la cámara libre y 5 con otra copia de la app usándola o soltándola. Ningún cierre: el fallo de la HERO10 no se ha repetido.
- Falta: que la tenga otro programa distinto (Meld), y una HERO10.
