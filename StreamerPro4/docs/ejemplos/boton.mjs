// Botón mínimo para Streamer Pro 4 en Node.js 18+: cambia de escena y alterna el micrófono.
// Necesita la librería ws:  npm install ws
// Uso:  node boton.mjs <token> [escena]
import WebSocket from "ws";

const PUERTO = 4466;                 // el de Ajustes → Stream Deck y botoneras
const TOKEN = process.argv[2];       // el token de ese mismo lugar (nunca lo publiques)
const ESCENA = process.argv[3] ?? "Juego";

// Solo el token en la cabecera. Sin «Origin»: Streamer Pro rechaza las páginas web.
const ws = new WebSocket(`ws://127.0.0.1:${PUERTO}/`, { headers: { Authorization: `Bearer ${TOKEN}` } });
const pendientes = new Set([1, 2]);

ws.on("message", (data) => {
  const msg = JSON.parse(data.toString());
  if (msg.tipo === "hola") {
    console.log(`Conectado a ${msg.app} ${msg.version} · protocolo ${msg.protocolo}`);
    ws.send(JSON.stringify({ id: 1, comando: "escena", escena: ESCENA }));
    ws.send(JSON.stringify({ id: 2, comando: "mic.alternar" }));
  } else if (msg.tipo === "estado") {
    console.log(`Estado: escena ${msg.escena} · mic silenciado: ${msg.mic_silenciado}`);
  } else if (msg.tipo === "respuesta") {
    pendientes.delete(msg.id);
    console.log(`Respuesta ${msg.id}`, msg.ok ? "OK" : `error ${msg.error}: ${msg.mensaje ?? ""}`);
    if (pendientes.size === 0) ws.close();
  }
});
ws.on("unexpected-response", (_req, res) => { console.error(`Streamer Pro dijo ${res.statusCode} (401 = token malo)`); process.exit(1); });
ws.on("error", (e) => { console.error("No conecta: ¿Streamer Pro abierto y el control local prendido?", e.message); process.exit(1); });
