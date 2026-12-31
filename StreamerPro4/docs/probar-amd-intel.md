# Probar Streamer Pro 4 con tarjeta AMD (o Intel)

Gracias por probar. Son unos 15 minutos y al final mandas **un solo archivo**.

## 1. Bajarlo

- Papi te puede mandar el zip directo, **o** bájalo tú (hay que entrar con una cuenta de GitHub):
  GitHub → `marcosstgo/Streamer` → **Actions** → **Streamer Pro 4** → la corrida de la rama `sp4-amd-intel` con la ✓
  verde → abajo, en **Artifacts**, **StreamerPro4-pc**.
- Clic derecho en el zip → **Extraer todo…** → `C:\StreamerPro4`.
- Abre `C:\StreamerPro4\StreamerPro4.exe`. Si Windows dice «Windows protegió su PC»: **Más información** →
  **Ejecutar de todas formas**. No hay que instalar nada.

## 2. Prender el diagnóstico

1. **Ajustes** (el engranaje, arriba a la derecha).
2. En **Video → Codificador** debe estar marcado **Automático (recomendado)** y decir debajo «Esta PC tiene tarjeta AMD…».
   Si dice otra cosa, sácale foto a esa parte.
3. Baja a **General** → **Empezar diagnóstico** → **Guardar**.

## 3. Jugar 5 minutos

Usa **Rust** o **Rainbow Six Siege** (Rainbow tiene el anticheat BattlEye: es buena prueba de que la captura del juego
funciona). Si quieres, después un rato de **Roblox**. Pon el juego en **Pantalla completa sin bordes** (borderless).
Streamer Pro de fábrica graba la pantalla entera. Para probar la captura del juego (la que pelea con BattlEye): con el
juego abierto, **Agregar fuente → Juego** → escoge Rainbow Six. Si en la vista previa el juego sale negro, sácale foto
y dilo.

- **Prueba 1 (obligatoria, no hace falta cuenta):** en Streamer Pro dale a **GRABAR**, juega 5 minutos y dale otra vez
  para parar.
- **Prueba 2 (si te da tiempo):** arriba de la vista previa, en **Formato**, escoge **Horizontal + Vertical**. En Ajustes → **Grabar en
  esta PC** → *Qué grabar*: **Los dos** → Guardar. **GRABAR**, 5 minutos, parar.
- **Prueba 3 (solo si Papi te pasó un canal de prueba):** Ajustes → Corillo → canal y clave que te dio → **SALIR EN
  VIVO**, 5 minutos, **TERMINAR**.

Si sale un aviso amarillo o rojo arriba, sácale foto.

## 4. Mandar

Cierra Streamer Pro con la **X** (eso cierra el diagnóstico). En el **Escritorio** queda
`StreamerPro4-diagnostico-<fecha>.txt`. Mándale **ese archivo** a Papi (WhatsApp o Discord), con las fotos si hubo.

Dile también:
- qué tarjeta es (en Windows: Administrador de tareas → Rendimiento → GPU; el nombre sale arriba a la derecha),
- si el juego se sintió más lento que sin grabar,
- con qué juegos probaste,
- y si los videos de `Videos\Streamer Pro` se ven bien (no hace falta mandarlos).
