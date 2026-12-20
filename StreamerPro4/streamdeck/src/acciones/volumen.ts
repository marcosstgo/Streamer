import { type Action, action, type DialDownEvent, type DialRotateEvent, type KeyDownEvent, type TouchTapEvent } from "@elgato/streamdeck";
import { textoDb } from "../cliente.js";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";
import { canalDe } from "./mic.js";

type Ajustes = { canal?: string; paso?: number | string };

/** dB por pulsación (tecla: con signo, + sube y − baja) o por clic de la perilla (Stream Deck +). */
function paso(s: Ajustes): number {
	const p = Number(s.paso);
	return Number.isFinite(p) && p !== 0 ? Math.max(-20, Math.min(20, p)) : 2;
}

/** Volumen de un canal del mezclador: tecla ± y, en Stream Deck +, perilla (girar = volumen, apretar = silenciar). */
@action({ UUID: "live.corillo.streamerpro.volumen" })
export class Volumen extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		await this.#mover(ev.action, ev.payload.settings, paso(ev.payload.settings));
	}

	override async onDialRotate(ev: DialRotateEvent<Ajustes>): Promise<void> {
		const p = Math.abs(paso(ev.payload.settings));
		await this.#mover(ev.action, ev.payload.settings, Math.max(-20, Math.min(20, ev.payload.ticks * p)));
	}

	override async onDialDown(ev: DialDownEvent<Ajustes>): Promise<void> {
		await this.#silenciar(ev.action, ev.payload.settings);
	}

	override async onTouchTap(ev: TouchTapEvent<Ajustes>): Promise<void> {
		await this.#silenciar(ev.action, ev.payload.settings);
	}

	async #mover(a: Action<Ajustes>, s: Ajustes, db: number): Promise<void> {
		const c = canalDe(s);
		if (!sp4.conectado || !c) {
			if (a.isKey() || a.isDial()) await a.showAlert();
			return;
		}
		await this.resultado(a, await sp4.enviar("volumen", { canal: c.id, paso_db: db }));
	}

	async #silenciar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		const c = canalDe(s);
		if (!sp4.conectado || !c) {
			if (a.isDial()) await a.showAlert();
			return;
		}
		await this.resultado(a, await sp4.enviar("mic.alternar", { canal: c.id }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		const c = sp4.conectado ? canalDe(s) : undefined;
		const nombre = c ? (c.mic ? "Mic" : c.nombre) : "";
		const db = c ? (c.silenciado ? "Silenciado" : textoDb(c.db)) : "";
		if (a.isKey()) {
			if (!sp4.conectado || !sp4.estado) return a.setTitle(this.textoSinConexion());
			if (!c) return a.setTitle("Escoge\ncanal");
			const p = paso(s);
			return a.setTitle(`${nombre} ${p > 0 ? "+" : "−"}\n${db}`);
		}
		if (a.isDial()) {
			// Barra: posición del deslizador de SP4 (volumen = posición³), 0–100.
			const pos = c && c.db !== null && !c.silenciado ? Math.round(Math.pow(10, c.db / 60) * 100) : 0;
			return a.setFeedback({
				title: !sp4.conectado ? "Streamer Pro" : nombre || "Escoge canal",
				value: !sp4.conectado ? this.textoSinConexion().replace("\n", " ") : db,
				indicator: { value: pos },
			});
		}
	}
}
