import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { escena?: string };

/** Cambia a una escena (se escoge en el Property Inspector). Naranja cuando es la que está saliendo. */
@action({ UUID: "live.corillo.streamerpro.escena" })
export class Escena extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		const nombre = ev.payload.settings.escena;
		if (!sp4.conectado || !nombre) return ev.action.showAlert();
		await this.resultado(ev.action, await sp4.enviar("escena", { escena: nombre }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(s.escena ?? this.textoSinConexion());
		}
		await a.setState(s.escena && e.escena === s.escena ? 1 : 0);
		if (!s.escena) return a.setTitle("Escoge\nescena");
		return a.setTitle(e.escenas.includes(s.escena) ? s.escena : `${s.escena}\n(no está)`);
	}
}
