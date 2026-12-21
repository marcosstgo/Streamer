import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/** GRABAR en esta PC: lo mismo que el botón GRABAR de SP4. */
@action({ UUID: "live.corillo.streamerpro.grabar" })
export class Grabar extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		await this.resultado(ev.action, await sp4.enviar("grabar.alternar"));
		this.pintarTodas();
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		await a.setState(e.boton_grabar || e.grabando ? 1 : 0);
		return a.setTitle(e.boton_grabar ? "PARAR" : e.grabando ? "REC" : "GRABAR");
	}
}
