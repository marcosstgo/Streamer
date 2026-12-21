import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/**
 * CLIPS SÍ / NO: prende o apaga «Clips con tecla» (el búfer de los últimos segundos). Si ya se graba, el búfer se
 * prende o apaga sin cortar la grabación. «listos» = el búfer está corriendo (en vivo o grabando).
 */
@action({ UUID: "live.corillo.streamerpro.clips" })
export class Clips extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		await this.resultado(ev.action, await sp4.enviar("clips.alternar"));
		this.pintarTodas();
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		await a.setState(e.clips_prendidos ? 1 : 0);
		if (!e.clips_prendidos) return a.setTitle("CLIPS\napagados");
		return a.setTitle(e.clips ? "CLIPS\nlistos" : "CLIPS\nprendidos");
	}
}
