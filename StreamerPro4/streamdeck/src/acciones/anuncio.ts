import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { anuncio?: string; estilo?: string };

/**
 * ANUNCIO: saca el que toca (se turnan) o uno fijo, que se va solo; si está puesto, lo quita. Una tecla con uno fijo solo se
 * prende con el suyo y, si hay otro en pantalla, lo cambia. El estilo es el del anuncio o el que se escoja aquí.
 */
@action({ UUID: "live.corillo.streamerpro.anuncio" })
export class Anuncio extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const { anuncio, estilo } = ev.payload.settings;
		await this.resultado(ev.action, await sp4.enviar("anuncio.alternar", { ...(anuncio ? { anuncio } : {}), ...(estilo ? { estilo } : {}) }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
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
		const fijo = s.anuncio ? e.anuncios?.find((x) => x.id === s.anuncio) : undefined;
		if (s.anuncio && !fijo) {
			await a.setState(0);
			return a.setTitle("Anuncio\n(no está)");
		}
		const puesto = e.anuncio && (!fijo || e.anuncio_id === fijo.id);
		await a.setState(puesto ? 1 : 0);
		return a.setTitle(puesto ? "QUITAR" : fijo?.nombre || "ANUNCIO");
	}
}
