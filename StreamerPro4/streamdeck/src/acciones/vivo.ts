import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { textoBitrate } from "../cliente.js";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/**
 * SALIR EN VIVO / TERMINAR. Salir pasa por las mismas revisiones que el botón de SP4 (lo hace SP4). TERMINAR pide
 * confirmación como la app: la primera pulsación muestra «¿Terminar?» y SP4 da un código que vale 5 s; la segunda
 * pulsación lo manda. Sin ese código SP4 no termina, aunque otro programa lo pida.
 */
@action({ UUID: "live.corillo.streamerpro.vivo" })
export class Vivo extends AccionSP4<Ajustes> {
	#confirmacion: { codigo: string; hasta: number; timer: NodeJS.Timeout } | null = null;
	#pidiendo = false;

	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		const e = sp4.estado;
		if (!sp4.conectado || !e) return ev.action.showAlert();
		if (this.#pidiendo) return;
		if (e.vivo === "inactivo") {
			this.#pidiendo = true;
			await ev.action.setTitle("Conectando…");
			try {
				await this.resultado(ev.action, await sp4.enviar("vivo.iniciar"));
			} finally {
				this.#pidiendo = false;
				this.pintarTodas();
			}
			return;
		}
		if (e.vivo === "terminando") return;
		const c = this.#confirmacion;
		if (c && Date.now() < c.hasta) {
			this.#limpiarConfirmacion();
			const r = await sp4.enviar("vivo.terminar", { confirmacion: c.codigo });
			if (await this.resultado(ev.action, r)) await ev.action.showOk();
			this.pintarTodas();
			return;
		}
		const r = await sp4.enviar("vivo.terminar");
		if (r.ok) return this.pintarTodas(); // ya no estaba en vivo
		if (r.error === "confirmar" && typeof r.confirmacion === "string") {
			const ms = (typeof r.segundos === "number" ? r.segundos : 5) * 1000 - 300;
			this.#limpiarConfirmacion();
			this.#confirmacion = { codigo: r.confirmacion, hasta: Date.now() + ms, timer: setTimeout(() => this.#vencer(), ms) };
			this.pintarTodas();
			return;
		}
		await this.resultado(ev.action, r);
	}

	#vencer(): void {
		this.#confirmacion = null;
		this.pintarTodas();
	}

	#limpiarConfirmacion(): void {
		if (this.#confirmacion) clearTimeout(this.#confirmacion.timer);
		this.#confirmacion = null;
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		const vivo = e.vivo !== "inactivo";
		await a.setState(vivo ? 1 : 0);
		if (this.#confirmacion) return a.setTitle("¿Terminar?\nToca otra vez");
		switch (e.vivo) {
			case "inactivo":
				return a.setTitle(this.#pidiendo ? "Conectando…" : "SALIR\nEN VIVO");
			case "conectando":
				return a.setTitle("Conectando…");
			case "reconectando":
				return a.setTitle("Reconectando…");
			case "terminando":
				return a.setTitle("Terminando…");
			default: {
				const perdidos = e.perdidos > 0 ? `\n${e.perdidos} perd.` : "";
				return a.setTitle(`EN VIVO\n${textoBitrate(e.kbps)}${perdidos}`);
			}
		}
	}
}
