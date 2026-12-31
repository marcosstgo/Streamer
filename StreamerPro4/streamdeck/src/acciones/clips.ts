import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/**
 * REPLAY: lo mismo que el botón de SP4. Tiene listos los últimos segundos aunque no se transmita ni se grabe; si ya se
 * graba, se prende o se apaga sin cortar la grabación. El UUID es el de «Clips sí / no»: las teclas puestas siguen igual.
 */
@action({ UUID: "live.corillo.streamerpro.clips" })
export class Clips extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		let r = await sp4.enviar("replay.alternar");
		// Un SP4 de antes no conoce «replay»: queda como «Clips sí / no».
		if (!r.ok && r.error === "comando_desconocido") r = await sp4.enviar("clips.alternar");
		await this.resultado(ev.action, r);
		this.pintarTodas();
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		// Un SP4 de antes (sin «destinos» en el estado) solo tiene el ajuste: se pinta como «Clips sí / no».
		if (!e.destinos) {
			await a.setState(e.clips_prendidos ? 1 : 0);
			return a.setTitle(!e.clips_prendidos ? "CLIPS\napagados" : e.clips ? "CLIPS\nlistos" : "CLIPS\nprendidos");
		}
		await a.setState(e.clips ? 1 : 0);
		return a.setTitle(e.clips ? "REPLAY\nlisto" : "REPLAY\napagado");
	}
}
