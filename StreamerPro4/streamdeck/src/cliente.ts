/**
 * Cliente del control local de Streamer Pro 4 (protocolo 1, ver ../docs/stream-deck.md).
 * No depende del SDK de Stream Deck: el plugin lo usa y la prueba de punta a punta del CI también
 * (tools/prueba-control.mjs), así se prueba el mismo código que corre en el Stream Deck.
 */
import { EventEmitter } from "node:events";
import WebSocket from "ws";

export const PUERTO_DE_FABRICA = 4466;

export type Canal = { id: string; nombre: string; db: number | null; silenciado: boolean; mic: boolean };
/** Una fuente de una escena (la misma fuente puede estar en varias escenas: cada una es un renglón). */
export type Fuente = { id: string; nombre: string; escena: string; visible: boolean; visual: boolean; lut: string | null };
export type Lut = { id: string; nombre: string };
/** Un destino con su switch: la plataforma o «vertical». */
export type Destino = { id: string; nombre: string; prendido: boolean };

/** Lo que SP4 empuja cada vez que algo cambia. */
export type Estado = {
	tipo: "estado";
	listo: boolean;
	vivo: "inactivo" | "conectando" | "en_vivo" | "reconectando" | "terminando";
	en_vivo: boolean;
	grabando: boolean;
	boton_grabar: boolean;
	clips: boolean;
	clips_guardados: number;
	escena: string | null;
	escenas: string[];
	mic_silenciado: boolean | null;
	canales: Canal[];
	kbps: number;
	perdidos: number;
	perdidos_pct: number;
	/** Marcadores de la sesión (vuelve a 0 cuando empieza otra transmisión o grabación). */
	marcadores?: number;
	/** Hora del último marcador («00:12:34»), o null. */
	ultimo_marcador?: string | null;
	/** La grabación del archivo está en pausa / se puede pausar (codificador propio). */
	pausado?: boolean;
	pausa_posible?: boolean;
	/** «Clips con tecla» prendido en Ajustes (el búfer, `clips`, existe solo en vivo o grabando). */
	clips_prendidos?: boolean;
	fuentes?: Fuente[];
	luts?: Lut[];
	destinos?: Destino[];
	/** El anuncio está en pantalla. Falta en los SP4 de antes. */
	anuncio?: boolean;
	/** Cuál (null si ninguno o si es una prueba). */
	anuncio_id?: string | null;
	anuncios?: { id: string; nombre: string; estilo: string }[];
};

export type Respuesta = {
	tipo: "respuesta";
	id: number | string | null;
	ok: boolean;
	error?: string;
	mensaje?: string;
	[k: string]: unknown;
};

export type Config = { puerto: number; token: string; host?: string };

/** Por qué no hay conexión (para mostrarlo en el Property Inspector). */
export type Motivo = "sin_token" | "token" | "rechazada" | "apagado" | "conectando" | "conectado";

type Pendiente = { resolver: (r: Respuesta) => void; timer: NodeJS.Timeout };

/**
 * Conexión con reintentos. Eventos: "estado" (Estado), "conectado", "desconectado" (Motivo), "hola".
 * Con token malo o rechazada (401/403) espera más entre intentos para no insistir.
 */
export class ClienteSP4 extends EventEmitter {
	#config: Config | null = null;
	#ws: WebSocket | null = null;
	#id = 0;
	#pendientes = new Map<number, Pendiente>();
	#reintento: NodeJS.Timeout | null = null;
	#espera = 1000;
	#cerrado = false;
	estado: Estado | null = null;
	motivo: Motivo = "apagado";
	version: string | null = null;

	get conectado(): boolean {
		return this.#ws?.readyState === WebSocket.OPEN;
	}

	/** Cambia el puerto o el token (vuelve a conectar si cambió algo). */
	configurar(config: Partial<Config>): void {
		const puerto = Number(config.puerto) || PUERTO_DE_FABRICA;
		const token = (config.token ?? "").trim();
		const nueva: Config = { puerto, token, host: config.host ?? "127.0.0.1" };
		const antes = this.#config;
		if (antes && antes.puerto === nueva.puerto && antes.token === nueva.token && antes.host === nueva.host && (this.#ws || this.#reintento)) return;
		this.#config = nueva;
		this.#espera = 1000;
		this.#cerrar();
		this.#cerrado = false;
		if (!token) {
			this.#cambiarMotivo("sin_token");
			return;
		}
		this.#conectar();
	}

	/** Deja de conectar (al cerrar el plugin o en las pruebas). */
	cerrar(): void {
		this.#cerrado = true;
		this.#cerrar();
	}

	/**
	 * Manda un comando y espera la respuesta. Sin conexión devuelve un error «sin_conexion» (no lanza).
	 * Salir en vivo puede esperar a que la persona conteste la prueba de conexión en SP4: por eso su tiempo es largo.
	 */
	enviar(comando: string, args: Record<string, unknown> = {}, ms = comando === "vivo.iniciar" ? 120_000 : 8_000): Promise<Respuesta> {
		const ws = this.#ws;
		if (!ws || ws.readyState !== WebSocket.OPEN) {
			return Promise.resolve({ tipo: "respuesta", id: null, ok: false, error: "sin_conexion", mensaje: "Streamer Pro no está conectado." });
		}
		const id = ++this.#id;
		return new Promise((resolver) => {
			const timer = setTimeout(() => {
				this.#pendientes.delete(id);
				resolver({ tipo: "respuesta", id, ok: false, error: "tiempo", mensaje: "Streamer Pro no contestó a tiempo." });
			}, ms);
			this.#pendientes.set(id, { resolver, timer });
			ws.send(JSON.stringify({ ...args, id, comando }));
		});
	}

	#conectar(): void {
		const c = this.#config;
		if (!c || this.#cerrado) return;
		this.#cambiarMotivo("conectando");
		// Sin cabecera Origin (Node no la pone): SP4 rechaza cualquier conexión que la traiga.
		const ws = new WebSocket(`ws://${c.host}:${c.puerto}/`, {
			headers: { Authorization: `Bearer ${c.token}` },
			handshakeTimeout: 4000,
			maxPayload: 256 * 1024,
		});
		this.#ws = ws;
		let rechazo: Motivo | null = null;
		ws.on("unexpected-response", (_req, res) => {
			rechazo = res.statusCode === 401 ? "token" : "rechazada";
			res.resume();
			ws.terminate();
		});
		ws.on("open", () => {
			this.#espera = 1000;
			this.#cambiarMotivo("conectado");
			this.emit("conectado");
		});
		ws.on("message", (data) => this.#recibir(data.toString()));
		ws.on("error", () => {
			/* el «close» que sigue decide qué hacer */
		});
		ws.on("close", () => {
			if (this.#ws !== ws) return;
			this.#ws = null;
			this.estado = null;
			for (const [id, p] of this.#pendientes) {
				clearTimeout(p.timer);
				p.resolver({ tipo: "respuesta", id, ok: false, error: "sin_conexion", mensaje: "Se cortó la conexión con Streamer Pro." });
			}
			this.#pendientes.clear();
			this.#cambiarMotivo(rechazo ?? "apagado");
			this.emit("desconectado", this.motivo);
			if (this.#cerrado) return;
			// Token malo o rechazada: cada 15 s. SP4 cerrado o apagado: 1 s, 2 s, 4 s… hasta 10 s.
			const espera = rechazo ? 15_000 : this.#espera;
			this.#espera = Math.min(this.#espera * 2, 10_000);
			this.#reintento = setTimeout(() => {
				this.#reintento = null;
				this.#conectar();
			}, espera);
		});
	}

	#recibir(texto: string): void {
		let m: { tipo?: string; id?: unknown; version?: string };
		try {
			m = JSON.parse(texto);
		} catch {
			return;
		}
		if (m.tipo === "estado") {
			this.estado = m as unknown as Estado;
			this.emit("estado", this.estado);
		} else if (m.tipo === "respuesta" && typeof m.id === "number") {
			const p = this.#pendientes.get(m.id);
			if (!p) return;
			this.#pendientes.delete(m.id);
			clearTimeout(p.timer);
			p.resolver(m as unknown as Respuesta);
		} else if (m.tipo === "hola") {
			this.version = m.version ?? null;
			this.emit("hola", m);
		}
	}

	#cerrar(): void {
		if (this.#reintento) clearTimeout(this.#reintento);
		this.#reintento = null;
		const ws = this.#ws;
		this.#ws = null;
		for (const [id, p] of this.#pendientes) {
			clearTimeout(p.timer);
			p.resolver({ tipo: "respuesta", id, ok: false, error: "sin_conexion", mensaje: "Se cerró la conexión con Streamer Pro." });
		}
		this.#pendientes.clear();
		if (ws) {
			ws.removeAllListeners("close");
			ws.on("error", () => {});
			ws.terminate();
		}
		this.estado = null;
	}

	#cambiarMotivo(m: Motivo): void {
		this.motivo = m;
	}
}

/** Texto corto para una tecla de 72 px: «5.9 Mbps» o «820 kbps». */
export function textoBitrate(kbps: number): string {
	return kbps >= 1000 ? `${(kbps / 1000).toFixed(1)} Mbps` : `${Math.round(kbps)} kbps`;
}

/** Volumen para mostrar: «−6.0 dB» o «−∞». */
export function textoDb(db: number | null | undefined): string {
	if (db === null || db === undefined) return "−∞";
	return `${db.toFixed(1)} dB`.replace("-", "−");
}
