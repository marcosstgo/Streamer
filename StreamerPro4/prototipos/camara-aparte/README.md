# Prototipo: la cámara en un programa aparte

**No es parte de la app todavía.** Responde a una pregunta: si el filtro DirectShow de una cámara virtual (GoPro Webcam y
parecidas) falla, ¿se puede caer solo la cámara y que la transmisión siga?

## Cómo va

- `Ayudante` (`sp4-camara.exe`) abre la cámara y copia cada cuadro a una memoria compartida de tres puestos.
- `Prueba/CamaraRemota.cs` es el lado de la app: lo lanza, pasa los cuadros a libobs, y lo vuelve a lanzar si se cae o si
  pasa 3 s sin cuadros. No se fía de los números que llegan: los revisa contra el tamaño que reservó.
- Si la app se cierra, aunque sea de golpe, Windows cierra también el programa de la cámara.

## Medido (RTX 4090, lienzo de 1080p60, 2-ene-2027)

| Qué | Resultado |
|---|---|
| Retraso añadido, 1080p60 | 1.4 ms (99 %: 2.3 ms) |
| Retraso añadido, 4K30 | 5.3 ms (99 %: 6.3 ms) |
| Cuadros perdidos | 0 |
| CPU con el filtro de GoPro, dentro de la app → aparte (suma de los dos) | 38 % → 41 % de un núcleo |
| RAM del programa aparte | 88 MB con el filtro de GoPro |
| Imagen contra `dshow_input` | idéntica |

Fallos a propósito (dos seguidos cada uno): leer memoria prohibida, dañar el montón y congelarse. La app siguió sin un cuadro
de retraso y la cámara volvió sola (corte de 1.3 s; 4.4 s si se congela). Con basura y medidas falsas en el canal, también.

## Falta

- **Probarlo con una GoPro de verdad mandando video.** Lo medido es con su pantalla de espera, que va a su propio ritmo
  (60–87 cuadros por segundo aunque se pidan 30).
- Solo video sin comprimir (YUY2, UYVY, NV12, I420, RGB32) y sin audio: es para cámaras virtuales. Las webcams y capturadoras
  normales seguirían como hoy.
- Integrarlo en la app: qué cámaras van aparte, aviso en pantalla, ajustes de color y formato, y que solo arranque si se usa.

## Correrlo

    dotnet build Ayudante -c Release -r win-x64 --self-contained true -o <a>
    dotnet build Prueba   -c Release -r win-x64 --self-contained true -o <b>
    <b>\prueba-camara.exe <carpeta obs> <a>\sp4-camara.exe salida.json retraso|comparar|fallas|veces|huerfano ["GoPro Webcam:"] [veces]
