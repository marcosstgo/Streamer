import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import type { Fuente as FuenteSP4 } from "../cliente.js";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { escena?: string; fuente?: string };

/** La fuente de una tecla (por id; si no, por nombre) en su escena. */
export function fuenteDe(s: { escena?: string; fuente?: string }): FuenteSP4 | undefined {
	if (!s.fuente) return undefined;
	const todas = (sp4.estado?.fuentes ?? []).filter((f) => !s.escena || f.escena === s.escena);
	return todas.find((f) => f.id === s.fuente) ?? todas.find((f) => f.nombre === s.fuente);
}

/** MOSTRAR / OCULTAR una fuente (el ojo de la lista de fuentes). Se escoge la escena y la fuente en el Property Inspector. */
@action({ UUID: "live.corillo.streamerpro.fuente" })
export class Fuente extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		const s = ev.payload.settings;
		if (!sp4.conectado || !s.fuente) return ev.action.showAlert();
		await this.resultado(ev.action, await sp4.enviar("fuente.alternar", { fuente: s.fuente, ...(s.escena ? { escena: s.escena } : {}) }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		if (!a.isKey()) return;
		if (!sp4.conectado || !sp4.estado) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		if (!s.fuente) {
			await a.setState(0);
			return a.setTitle("Escoge\nfuente");
		}
		const f = fuenteDe(s);
		if (!f) {
			await a.setState(0);
			return a.setTitle("Fuente\n(no está)");
		}
		await a.setState(f.visible ? 1 : 0);
		return a.setTitle(`${f.nombre}\n${f.visible ? "visible" : "oculta"}`);
	}
}
