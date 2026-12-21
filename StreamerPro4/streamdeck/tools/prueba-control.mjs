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

// Marcador sin nada que marcar (y el alias en inglés)
{
	const r = await sp4.enviar("marcador");
	revisar("marcador sin grabar ni transmitir → nada_que_marcar", !r.ok && r.error === "nada_que_marcar", r.mensaje ?? "");
	const r2 = await sp4.enviar("marker");
	revisar("«marker» (alias) responde igual", !r2.ok && r2.error === "nada_que_marcar");
}

/** Lee un .marcadores.txt: los segundos de cada renglón «HH:MM:SS  Marcador N». */
function leerMarcadores(archivo) {
	if (!archivo || !existsSync(archivo)) return null;
	return readFileSync(archivo, "utf8")
		.split(/\r?\n/)
		.filter((l) => l.trim())
		.map((l) => {
			const m = /^(\d+):(\d\d):(\d\d)  Marcador (\d+)$/.exec(l.trim());
			return m ? { s: +m[1] * 3600 + +m[2] * 60 + +m[3], n: +m[4], texto: l.trim() } : { s: NaN, n: NaN, texto: l };
		});
}
const marcadores = {};

// Grabar + marcadores + clip
{
	const t = Date.now();
	const r = await sp4.enviar("grabar.iniciar");
	const graba = await hasta(() => sp4.estado?.grabando === true, 8000);
	tiempos.grabar_ms = graba >= 0 ? Date.now() - t : null;
	revisar("grabar.iniciar → grabando", r.ok && graba >= 0, r.mensaje ?? `${tiempos.grabar_ms} ms`);
	revisar("grabar.iniciar otra vez no hace nada (ya)", (await sp4.enviar("grabar.iniciar")).ya === true);
	revisar("los clips están listos mientras graba", (await hasta(() => sp4.estado?.clips === true, 5000)) >= 0);
	// Dos marcadores, 3 s uno del otro
	await esperar(2000);
	const tm1 = Date.now();
	const m1 = await sp4.enviar("marcador");
	await esperar(3000);
	const tm2 = Date.now();
	const m2 = await sp4.enviar("marcador");
	const h1 = m1.archivos?.find((a) => a.tipo === "horizontal");
	const h2 = m2.archivos?.find((a) => a.tipo === "horizontal");
	revisar("marcador 1 grabando → ok con la hora", m1.ok && typeof m1.hora === "string" && !!h1, JSON.stringify({ marcador: m1.marcador, hora: m1.hora, seg: m1.segundos, err: m1.error }));
	revisar("marcador 2 → número siguiente", m2.ok && m2.marcador === m1.marcador + 1, `${m1.marcador} → ${m2.marcador}`);
	const dif = (h2?.segundos ?? 0) - (h1?.segundos ?? 0);
	const reloj = (tm2 - tm1) / 1000;
	revisar("entre los dos marcadores pasó lo mismo que en el reloj del cliente (±0.5 s)", Math.abs(dif - reloj) < 0.5, `SP4 ${dif.toFixed(2)} s · cliente ${reloj.toFixed(2)} s`);
	revisar("el estado cuenta los marcadores y trae la hora del último",
		(await hasta(() => sp4.estado?.marcadores === m2.marcador && sp4.estado?.ultimo_marcador === m2.hora, 3000)) >= 0,
		`${sp4.estado?.marcadores} · ${sp4.estado?.ultimo_marcador}`);
	revisar("no hay archivo de la transmisión (no está en vivo)", !(m2.archivos ?? []).some((a) => a.tipo === "transmision"));
	marcadores.grabacion = { archivo: h2?.archivo, respuestas: [m1, m2].map((m) => ({ marcador: m.marcador, hora: m.hora, segundos: m.segundos })) };
	await esperar(3000);
	const antes = sp4.estado?.clips_guardados ?? 0;
	const rc = await sp4.enviar("clip");
	const guardo = await hasta(() => (sp4.estado?.clips_guardados ?? 0) > antes, 20000);
	revisar("clip → se guardó", rc.ok && guardo >= 0, rc.mensaje ?? `${guardo} ms`);
	await esperar(2000);
	const rp = await sp4.enviar("grabar.parar");
	revisar("grabar.parar → deja de grabar", rp.ok && (await hasta(() => sp4.estado?.grabando === false, 8000)) >= 0);
	// El .txt al lado de la grabación: 2 renglones, con las horas que dijo SP4 y en orden
	const archivo = marcadores.grabacion.archivo;
	const lineas = leerMarcadores(archivo);
	marcadores.grabacion.renglones = lineas?.map((l) => l.texto) ?? null;
	revisar("el .marcadores.txt está al lado de la grabación", !!lineas && /\.marcadores\.txt$/.test(archivo ?? ""), archivo ?? "sin archivo");
	if (lineas) {
		const [a, b] = lineas;
		revisar("el .txt tiene 2 renglones «HH:MM:SS  Marcador N»", lineas.length === 2 && lineas.every((l) => Number.isFinite(l.s)), JSON.stringify(lineas.map((l) => l.texto)));
		const seg = marcadores.grabacion.respuestas.map((r) => Math.floor(r.segundos ?? NaN));
		revisar("las horas del .txt son las que respondió SP4", a?.s === seg[0] && b?.s === seg[1], `${a?.s},${b?.s} vs ${seg}`);
		revisar("horas coherentes: la 1.ª después de empezar, la 2.ª ~3 s después", a?.s >= 1 && a?.s <= 10 && b?.s - a?.s >= 2 && b?.s - a?.s <= 4, `${a?.texto} / ${b?.texto}`);
		revisar("numerados 1 y 2", a?.n === 1 && b?.n === 2);
	}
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
		// En vivo sin grabar: el marcador va al archivo de la transmisión (carpeta de grabaciones, con la fecha)
		const mv = await sp4.enviar("marcador");
		const tv = mv.archivos?.find((a) => a.tipo === "transmision");
		revisar("marcador en vivo sin grabar → archivo de la transmisión", mv.ok && mv.marcador === 1 && !!tv && /Transmisi.n \d{4}-\d\d-\d\d \d\d-\d\d-\d\d\.marcadores\.txt$/.test(tv.archivo), JSON.stringify(mv.archivos ?? mv.error));
		const lv = leerMarcadores(tv?.archivo);
		revisar("el archivo de la transmisión tiene el renglón", lv?.length === 1 && lv[0].s === Math.floor(tv.segundos), JSON.stringify(lv?.map((l) => l.texto)));
		marcadores.transmision = { archivo: tv?.archivo, renglones: lv?.map((l) => l.texto) ?? null };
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
const resumen = () => ({ bien: revisiones.every((r) => r.bien), revisiones, tiempos, estados_recibidos: estados, marcadores });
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
