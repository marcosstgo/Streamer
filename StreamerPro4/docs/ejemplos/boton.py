# Botón mínimo para Streamer Pro 4: cambia de escena y alterna el micrófono.
# Necesita Python 3.9+ y la librería websockets:  pip install websockets
# Uso:  python boton.py <token> [escena]
import asyncio, json, sys
import websockets

PUERTO = 4466                     # el de Ajustes → Stream Deck y botoneras
TOKEN = sys.argv[1]               # el token de ese mismo lugar (nunca lo publiques)
ESCENA = sys.argv[2] if len(sys.argv) > 2 else "Juego"

async def main():
    url = f"ws://127.0.0.1:{PUERTO}/"
    # Solo el token en la cabecera. Sin «Origin»: Streamer Pro rechaza las páginas web.
    async with websockets.connect(url, additional_headers={"Authorization": f"Bearer {TOKEN}"}) as ws:
        hola = json.loads(await ws.recv())
        print("Conectado a", hola["app"], hola["version"], "· protocolo", hola["protocolo"])

        await ws.send(json.dumps({"id": 1, "comando": "escena", "escena": ESCENA}))
        await ws.send(json.dumps({"id": 2, "comando": "mic.alternar"}))

        pendientes = {1, 2}
        while pendientes:
            msg = json.loads(await ws.recv())
            if msg["tipo"] == "estado":
                print("Estado: escena", msg.get("escena"), "· mic silenciado:", msg.get("mic_silenciado"))
            elif msg["tipo"] == "respuesta":
                pendientes.discard(msg.get("id"))
                print("Respuesta", msg.get("id"), "OK" if msg["ok"] else f'error {msg["error"]}: {msg.get("mensaje", "")}')

asyncio.run(main())
