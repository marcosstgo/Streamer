// Prueba de punta a punta del control local (CI de Windows; ver ../../docs/stream-deck.md).
// SP4 corre con --autotest --control y deja control.json (puerto y token) en la carpeta --out. Esta prueba usa el MISMO
// cliente del plugin (build/cliente.js, compilado de src/cliente.ts) y además conexiones a mano para lo que se rechaza.
//
// Uso: node tools/prueba-control.mjs <carpeta-out> [--sin-vivo]
// Escribe cliente.json (cada revisión con bien/mal) y cliente-listo.json; luego se queda conectado hasta que SP4
// termine de medir (fin-medida.txt) contando los mensajes que llegan. Sale con 0 si todo salió bien.
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import WebSocket from "ws";
import { ClienteSP4 } from "../build/cliente.js";

const out = process.argv[2];
const sinVivo = process.argv.includes("--sin-vivo");
if (!out) {
	console.error("Uso: node tools/prueba-control.mjs <carpeta-out>");
	process.exit(2);
}
const esperar = (ms) => new Promise((r) => setTimeout(r, ms));
const revisiones = [];
const tiempos = {};
function revisar(nombre, ok, detalle = "") {
	revisiones.push({ nombre, bien: !!ok, detalle: String(detalle ?? "") });
	console.log(`${ok ? "BIEN" : "MAL "}  ${nombre}${detalle ? "  — " + detalle : ""}`);
}
async function hasta(cond, ms, paso = 100) {
	const t0 = Date.now();
	while (Date.now() - t0 < ms) {
		if (cond()) return Date.now() - t0;
		await esperar(paso);
	}
	return -1;
}

// 1. Esperar control.json
const archivo = path.join(out, "control.json");
const t0 = Date.now();
while (!existsSync(archivo) && Date.now() - t0 < 300_000) await esperar(500);
if (!existsSync(archivo)) {
	console.error("No apareció control.json en 5 min");
	process.exit(3);
}
await esperar(300);
const { puerto, token } = JSON.parse(readFileSync(archivo, "utf8"));
console.log(`SP4 escucha en 127.0.0.1:${puerto}`);

// 2. Conexiones que se tienen que rechazar (sin pasar por el cliente del plugin)
function conectarCrudo(headers, host = "127.0.0.1") {
	return new Promise((resolve) => {
		const ws = new WebSocket(`ws://${host}:${puerto}/`, { headers, handshakeTimeout: 4000 });
		ws.on("unexpected-response", (_req, res) => {
			resolve(res.statusCode);
			res.resume();
			ws.terminate();
		});
		ws.on("open", () => {
			resolve(101);
			ws.close();
		});
		ws.on("error", () => resolve(0));
	});
}
revisar("sin token → 401", (await conectarCrudo({})) === 401);
revisar("token malo → 401", (await conectarCrudo({ Authorization: "Bearer " + "x".repeat(32) })) === 401);
revisar("token bueno con Origin de una página → 403", (await conectarCrudo({ Authorization: `Bearer ${token}`, Origin: "https://pagina-mala.example" })) === 403);
revisar("token bueno con Host ajeno → 403", (await conectarCrudo({ Authorization: `Bearer ${token}`, Host: `evil.example:${puerto}` })) === 403);

// 3. El cliente del plugin
const sp4 = new ClienteSP4();
let mensajes = 0;
let estados = 0;
sp4.on("estado", () => estados++);
const tConexion = Date.now();
sp4.configurar({ puerto, token });
const ms = await hasta(() => sp4.conectado && sp4.estado, 10_000);
tiempos.conexion_ms = ms >= 0 ? Date.now() - tConexion : null;
revisar("conecta con el token y recibe hola + estado", ms >= 0, `versión ${sp4.version}`);
if (ms < 0) {
	writeFileSync(path.join(out, "cliente.json"), JSON.stringify({ bien: false, revisiones, motivo: sp4.motivo }, null, 2));
	console.error(`No conectó (${sp4.motivo})`);
	process.exit(4);
}

// Mensajes de estado que llegan (para la medida con el cliente conectado).
sp4.on("estado", () => mensajes++);

const e0 = sp4.estado;
revisar("estado: listo y sin transmitir", e0.listo === true && e0.vivo === "inactivo", JSON.stringify({ vivo: e0.vivo, escenas: e0.escenas, canales: e0.canales.map((c) => c.nombre) }));

// JSON roto y comando desconocido (con el socket del cliente: crudo)
{
	const ws = new WebSocket(`ws://127.0.0.1:${puerto}/`, { headers: { Authorization: `Bearer ${token}` } });
	const llegados = [];
	ws.on("message", (d) => llegados.push(JSON.parse(d.toString())));
	await new Promise((r) => ws.on("open", r));
	ws.send("{esto no es json");
	ws.send(JSON.stringify({ id: 77, comando: "borrar.todo" }));
	ws.send(JSON.stringify({ id: 78, comando: "volumen", canal: "x", paso_db: 99 }));
	await hasta(() => llegados.filter((m) => m.tipo === "respuesta").length >= 3, 5000);
	const rs = llegados.filter((m) => m.tipo === "respuesta");
	revisar("JSON roto → error json", rs.some((m) => m.error === "json"));
	revisar("comando desconocido → comando_desconocido con su id", rs.some((m) => m.error === "comando_desconocido" && m.id === 77));
	revisar("parámetro fuera de rango → parametro", rs.some((m) => m.error === "parametro" && m.id === 78));
	revisar("la conexión sigue abierta después de errores", ws.readyState === WebSocket.OPEN);
	ws.close();
}

// Escena
const otra = e0.escenas.find((n) => n !== e0.escena);
if (otra) {
	const t = Date.now();
	const r = await sp4.enviar("escena", { escena: otra });
	const llego = await hasta(() => sp4.estado?.escena === otra, 3000);
	tiempos.escena_ms = llego >= 0 ? Date.now() - t : null;
	revisar(`escena «${otra}»`, r.ok && llego >= 0, `${tiempos.escena_ms} ms hasta el estado`);
	const r2 = await sp4.enviar("escena", { escena: "No existe" });
	revisar("escena que no existe → no_encontrado", !r2.ok && r2.error === "no_encontrado");
	await sp4.enviar("escena", { escena: e0.escena });
	revisar("vuelve a la primera escena", (await hasta(() => sp4.estado?.escena === e0.escena, 3000)) >= 0);
} else revisar("hay dos escenas para cambiar", false);

// Micrófono
const mic = e0.canales.find((c) => c.mic);
if (mic) {
	const r1 = await sp4.enviar("mic.silenciar");
	revisar("mic.silenciar", r1.ok && (await hasta(() => sp4.estado?.mic_silenciado === true, 3000)) >= 0);
	const r2 = await sp4.enviar("mic.alternar");
	revisar("mic.alternar (vuelve a activo)", r2.ok && (await hasta(() => sp4.estado?.mic_silenciado === false, 3000)) >= 0);
} else revisar("hay micrófono en el mezclador", false, "sin canal mic");

// Volumen
const canal = e0.canales.find((c) => c.db !== null) ?? e0.canales[0];
if (canal) {
	const antes = canal.db;
	const r = await sp4.enviar("volumen", { canal: canal.id, paso_db: -3 });
	const bajo = await hasta(() => {
		const c = sp4.estado?.canales.find((x) => x.id === canal.id);
		return c && c.db !== null && antes !== null && Math.abs(c.db - (antes - 3)) < 0.15;
	}, 3000);
	revisar(`volumen −3 dB en «${canal.nombre}»`, r.ok && bajo >= 0, `${antes} → ${r.db}`);
	const r2 = await sp4.enviar("volumen", { canal: canal.nombre, paso_db: 3 });
	revisar("volumen +3 dB (por nombre) vuelve donde estaba", r2.ok && antes !== null && Math.abs(r2.db - antes) < 0.15, `${r2.db}`);
} else revisar("hay canales en el mezclador", false);

// Grabar + clip
{
	const t = Date.now();
	const r = await sp4.enviar("grabar.iniciar");
	const graba = await hasta(() => sp4.estado?.grabando === true, 8000);
	tiempos.grabar_ms = graba >= 0 ? Date.now() - t : null;
	revisar("grabar.iniciar → grabando", r.ok && graba >= 0, r.mensaje ?? `${tiempos.grabar_ms} ms`);
	revisar("grabar.iniciar otra vez no hace nada (ya)", (await sp4.enviar("grabar.iniciar")).ya === true);
	revisar("los clips están listos mientras graba", (await hasta(() => sp4.estado?.clips === true, 5000)) >= 0);
	await esperar(8000);
	const antes = sp4.estado?.clips_guardados ?? 0;
	const rc = await sp4.enviar("clip");
	const guardo = await hasta(() => (sp4.estado?.clips_guardados ?? 0) > antes, 20000);
	revisar("clip → se guardó", rc.ok && guardo >= 0, rc.mensaje ?? `${guardo} ms`);
	await esperar(2000);
	const rp = await sp4.enviar("grabar.parar");
	revisar("grabar.parar → deja de grabar", rp.ok && (await hasta(() => sp4.estado?.grabando === false, 8000)) >= 0);
	const rc2 = await sp4.enviar("clip");
	revisar("clip sin grabar ni transmitir → clips_apagados", !rc2.ok && rc2.error === "clips_apagados");
}

// En vivo con confirmación (a un MediaMTX local que arranca el workflow)
if (!sinVivo) {
	const t = Date.now();
	const r = await sp4.enviar("vivo.iniciar");
	const vivo = await hasta(() => sp4.estado?.vivo === "en_vivo", 30000);
	tiempos.vivo_ms = vivo >= 0 ? Date.now() - t : null;
	revisar("vivo.iniciar → en vivo", r.ok && vivo >= 0, r.mensaje ?? `${tiempos.vivo_ms} ms`);
	if (vivo >= 0) {
		await hasta(() => (sp4.estado?.kbps ?? 0) > 0, 8000);
		revisar("el estado trae el bitrate en vivo", (sp4.estado?.kbps ?? 0) > 0, `${sp4.estado?.kbps} kbps, perdidos ${sp4.estado?.perdidos}`);
		const p1 = await sp4.enviar("vivo.terminar");
		revisar("TERMINAR sin confirmar no termina (pide confirmación)", !p1.ok && p1.error === "confirmar" && typeof p1.confirmacion === "string");
		await esperar(1500);
		revisar("sigue en vivo después de la primera pulsación", sp4.estado?.vivo === "en_vivo");
		const p2 = await sp4.enviar("vivo.terminar", { confirmacion: "codigo-falso" });
		revisar("TERMINAR con un código falso no termina", !p2.ok && p2.error === "confirmar" && sp4.estado?.en_vivo === true);
		revisar("el código viejo ya no sirve (solo el último)", !(await sp4.enviar("vivo.terminar", { confirmacion: p1.confirmacion })).ok);
		const p3 = await sp4.enviar("vivo.terminar");
		const p4 = await sp4.enviar("vivo.terminar", { confirmacion: p3.confirmacion });
		revisar("TERMINAR con la segunda pulsación termina", p4.ok && (await hasta(() => sp4.estado?.vivo === "inactivo", 15000)) >= 0);
	}
}

// 4. Listo: SP4 mide con este cliente conectado hasta fin-medida.txt
const resumen = () => ({ bien: revisiones.every((r) => r.bien), revisiones, tiempos, estados_recibidos: estados });
writeFileSync(path.join(out, "cliente.json"), JSON.stringify(resumen(), null, 2));
writeFileSync(path.join(out, "cliente-listo.json"), JSON.stringify({ listo: true }));
const mensajesAntes = mensajes;
const tMedida = Date.now();
await hasta(() => existsSync(path.join(out, "fin-medida.txt")), 180_000, 500);
const r = resumen();
r.mensajes_durante_la_medida = mensajes - mensajesAntes;
r.segundos_de_la_medida = Math.round((Date.now() - tMedida) / 1000);
r.conectado_al_final = sp4.conectado;
writeFileSync(path.join(out, "cliente.json"), JSON.stringify(r, null, 2));
finish(r.bien ? 0 : 1);

function finish(code) {
	sp4.cerrar();
	const malas = revisiones.filter((x) => !x.bien).map((x) => x.nombre);
	console.log(malas.length ? `FALLARON: ${malas.join("; ")}` : `Todas bien (${revisiones.length})`);
	setTimeout(() => process.exit(code), 100);
}
