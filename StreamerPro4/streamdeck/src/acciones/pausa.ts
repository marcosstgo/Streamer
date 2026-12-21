import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/**
 * PAUSAR / REANUDAR la grabación del archivo. libobs solo deja pausar cuando la grabación tiene su propio codificador:
 * si usa el de la transmisión (empezó a grabar al salir en vivo), pausarla pausaría el stream, y SP4 dice que no.
 */
@action({ UUID: "live.corillo.streamerpro.pausa" })
export class Pausa extends AccionSP4<Ajustes> {
	#aviso: { texto: string; timer: NodeJS.Timeout } | null = null;

	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const r = await sp4.enviar("grabar.pausa");
		if (await this.resultado(ev.action, r)) return this.pintarTodas();
		if (r.error === "no_pausa") this.#avisar("No se\npuede pausar");
		else if (r.error === "sin_grabacion") this.#avisar("Sin\ngrabar");
	}

	#avisar(texto: string): void {
		if (this.#aviso) clearTimeout(this.#aviso.timer);
		this.#aviso = { texto, timer: setTimeout(() => { this.#aviso = null; this.pintarTodas(); }, 2500) };
		this.pintarTodas();
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		await a.setState(e.pausado ? 1 : 0);
		if (this.#aviso) return a.setTitle(this.#aviso.texto);
		if (!e.grabando) return a.setTitle("PAUSA\n(sin grabar)");
		if (e.pausado) return a.setTitle("EN PAUSA\nreanudar");
		return a.setTitle(e.pausa_posible ? "PAUSAR" : "PAUSA\n(no se puede)");
	}
}
