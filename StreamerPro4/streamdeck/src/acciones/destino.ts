import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { destino?: string };

/** El switch de un destino (Corillo, Twitch… o el vertical). En vivo SP4 no lo deja cambiar: la tecla da su alerta. */
@action({ UUID: "live.corillo.streamerpro.destino" })
export class Destino extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		const s = ev.payload.settings;
		if (!sp4.conectado || !s.destino) return ev.action.showAlert();
		await this.resultado(ev.action, await sp4.enviar("destino.alternar", { destino: s.destino }));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		if (!a.isKey()) return;
		if (!sp4.conectado || !sp4.estado) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		const d = s.destino ? sp4.estado.destinos?.find((x) => x.id === s.destino) : undefined;
		await a.setState(d?.prendido ? 1 : 0);
		if (!s.destino) return a.setTitle("Escoge\ndestino");
		if (!d) return a.setTitle("Destino\n(no está)");
		return a.setTitle(`${d.nombre}\n${d.prendido ? "prendido" : "apagado"}`);
	}
}
