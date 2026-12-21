import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";
import { fuenteDe } from "./fuente.js";

type Ajustes = { fuente?: string; lut?: string };

/**
 * LUT: pone en una fuente el LUT escogido (de los incluidos y los favoritos de la galería de SP4); si ya lo tiene, lo
 * quita. Con «Sin LUT» escogido, lo quita. Naranja cuando la fuente tiene ese LUT.
 */
@action({ UUID: "live.corillo.streamerpro.lut" })
export class LutAccion extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		const s = ev.payload.settings;
		if (!sp4.conectado || !s.fuente) return ev.action.showAlert();
		const f = fuenteDe(s);
		const quiero = s.lut ?? "";
		const lut = quiero && f?.lut === quiero ? "" : quiero;
		await this.resultado(ev.action, await sp4.enviar("lut", { fuente: s.fuente, lut }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		if (!s.fuente) {
			await a.setState(0);
			return a.setTitle("Escoge\nfuente");
		}
		const f = fuenteDe(s);
		const nombre = s.lut ? (e.luts ?? []).find((l) => l.id === s.lut)?.nombre ?? "LUT" : "Sin LUT";
		if (!f) {
			await a.setState(0);
			return a.setTitle(`${nombre}\n(no está)`);
		}
		const puesto = s.lut ? f.lut === s.lut : !f.lut;
		await a.setState(s.lut && puesto ? 1 : 0);
		return a.setTitle(`${nombre}\n${s.lut ? (puesto ? "puesto" : f.nombre) : f.nombre}`);
	}
}
