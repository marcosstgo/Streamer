import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { estilo?: string };

/** ANUNCIO: lo saca en pantalla (se va solo) o, si está puesto, lo quita. El estilo es el de SP4 o el que se escoja aquí. */
@action({ UUID: "live.corillo.streamerpro.anuncio" })
export class Anuncio extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const estilo = ev.payload.settings.estilo;
		await this.resultado(ev.action, await sp4.enviar("anuncio.alternar", estilo ? { estilo } : {}));
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		// Un SP4 de antes no trae «anuncio» en el estado.
		if (e.anuncio === undefined) {
			await a.setState(0);
			return a.setTitle("Actualiza\nSP4");
		}
		await a.setState(e.anuncio ? 1 : 0);
		return a.setTitle(e.anuncio ? "QUITAR" : "ANUNCIO");
	}
}
