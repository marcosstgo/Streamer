# La cámara en un programa aparte

`sp4-camara.exe` abre la cámara **GoPro Webcam** fuera de la app. La pieza de GoPro corre dentro del programa que la abre, y a
una persona (HERO10) le cerró Streamer Pro 4 tres veces al prenderla. Así, si falla se cae este programa: la app y la
transmisión siguen, la cámara vuelve sola y en el registro y el informe queda qué archivo falló. Las demás cámaras siguen en
`dshow_input`, como siempre.

## Cómo va

- `StreamerPro4.Obs/Camara/CamaraAparte.cs` dice qué cámaras van aparte (por el nombre).
- `ObsCameraAside.cs` es la fuente de libobs (`sp4_camara_aparte`): entiende los mismos ajustes que `dshow_input`.
- `CamaraRemota.cs` lanza el programa, pasa los cuadros y lo vuelve a lanzar si se cae o si pasa 3 s sin cuadros. Un canal nuevo cada vez.
- `Canal.cs` es la memoria compartida, de cuatro puestos. La app no se fía de lo que llega: revisa cada número.
- Si la app se cierra, aunque sea de golpe, Windows cierra también este programa.
- Si falta `sp4-camara.exe`, la GoPro se abre como las demás.
- Las listas: con una GoPro instalada, las cámaras las lista este programa (`dshow_input` carga la pieza de todas para listarlas).

**Límite:** al abrir **otra** cámara, `dshow_input` recorre todas las instaladas y carga un momento la pieza de GoPro dentro de la
app, sin prenderla.

## Medido (RTX 4090, lienzo de 1080p60, 2-ene-2027)

| Qué | Resultado |
|---|---|
| Retraso añadido, 1080p60 | 1.5 ms (99 %: 2.7 ms) |
| CPU con la pieza de GoPro, dentro de la app → aparte (suma de los dos) | 38 % → 34 % de un núcleo |
| RAM del programa aparte | 89 MB |
| Imagen contra `dshow_input` | idéntica |
| GoPro HERO9 real | video a los ~4 s, igual dentro que aparte |

Con fallas a propósito (leer memoria prohibida, dañar la memoria, congelarse) la app no se atrasa un cuadro. Sin imagen: de
1.2 a 3.3 s si se cae (casi todo es Windows anotando qué falló) y 3.5 a 4.3 s si se congela.

## Falta

- Una HERO10, que es con la que falló.
- Una PC sencilla y tarjetas AMD e Intel, con un juego corriendo.
- Solo video sin comprimir y sin audio: es para cámaras virtuales.

## Probarlo

    StreamerPro4.exe --autotest --solo-camara-aparte …
    sp4-camara.exe lista
    sp4-camara.exe modos "GoPro Webcam:"
