# Nota para todo el equipo

Claude programa. Codex, DeepSeek y Gemini revisan cada cambio. Marcos decide qué se publica.

## Lo que buscamos todos: que funcione bien y que corra fluido

Streamer Pro lo van a usar personas con computadoras muy distintas: potentes y modestas, de escritorio y laptops, con
tarjetas NVIDIA, AMD o Intel, y con procesadores de todo tipo. Casi siempre estará al lado de un juego y en vivo.
**El rendimiento es tan importante como que no falle.** Que vaya bien en una PC potente no prueba que vaya bien en las demás.

### Al programar
1. **Nada pesado por cuadro.** Sin asignaciones, copias de video, disco ni esperas en los callbacks de video y audio.
2. **La interfaz no se traba.** Disco, red y esperas al motor van fuera de su hilo.
3. **Lo que no se usa no gasta.** Una fuente, un lienzo o un medidor apagado u oculto no consume CPU, GPU ni memoria.
4. **La tarjeta de video antes que el procesador**, y sin copiar cuadros entre los dos si se puede evitar.
5. **No dar por hecho el equipo.** Ni NVIDIA, ni muchos núcleos, ni mucha memoria, ni pantalla HDR o de 144 Hz.
6. **Siempre hay un plan B.** Si algo no abre o no da abasto, la app sigue, usa la alternativa y lo dice claro.
7. **De fábrica, ajustes que aguante una PC modesta.** Lo más exigente lo escoge la persona, sabiendo lo que cuesta.

### Al revisar
Dos pasadas por cada cambio: una de **errores** y otra **solo de rendimiento**. En cada hallazgo:
- `archivo:línea`, cómo se reproduce y un arreglo corto;
- si está **verificado** en el código o es una **sospecha**;
- cuánto pesa de verdad (despreciable, medible o notable) y **cada cuánto corre**: por cuadro, por segundo o una vez;
- si le pega más a una PC modesta, o a una marca de tarjeta en particular.

Claude lanza las dos pasadas a los tres con `python tools/revisar.py` y comprueba cada hallazgo en el código antes de arreglarlo.

Si no hay nada importante, basta con «OK». No se complica el código para ahorrar algo que nadie puede medir.

### Antes de decir que algo está listo
- Medir lo que se pueda (CPU, GPU, memoria, cuadros con retraso y perdidos) y comparar con la versión anterior.
- Decir en qué equipo se probó y **en cuáles no**.

## Reglas del proyecto
- El repo es público: nada de claves, IPs ni datos personales.
- Publicar una versión y fusionar o cerrar un PR, solo con el sí de Marcos.
- Los textos nuevos van en español y en inglés.
