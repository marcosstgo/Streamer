import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/** Guarda un clip (lo mismo que «Guardar clip» o Ctrl+Alt+C). */
@action({ UUID: "live.corillo.streamerpro.clip" })
export class Clip extends AccionSP4<Ajustes> {
	#aviso: NodeJS.Timeout | null = null;

	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const r = await sp4.enviar("clip");
		if (r.ok) return ev.action.showOk();
		await this.resultado(ev.action, r);
		if (r.error === "clips_apagados") {
			await ev.action.setTitle("Replay\napagado");
			if (this.#aviso) clearTimeout(this.#aviso);
			this.#aviso = setTimeout(() => {
				this.#aviso = null;
				this.pintarTodas();
			}, 2500);
		}
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey() || this.#aviso) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) return a.setTitle(this.textoSinConexion());
		return a.setTitle(e.clips ? "CLIP" : "CLIP\n(replay no)");
	}
}
