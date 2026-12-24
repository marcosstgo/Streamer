import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import type { Canal } from "../cliente.js";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = { canal?: string };

/** Busca el canal de una tecla: el escogido (por id) o, si no hay, el micrófono. */
export function canalDe(s: { canal?: string }): Canal | undefined {
	const canales = sp4.estado?.canales ?? [];
	return (s.canal ? canales.find((c) => c.id === s.canal || c.nombre === s.canal) : undefined) ?? (s.canal ? undefined : canales.find((c) => c.mic));
}

/**
 * Silencia o activa un canal del mezclador (de fábrica el micrófono; en el Property Inspector se escoge cualquier otro):
 * lo mismo que el botón del mezclador. El UUID («…mic») y el ajuste «canal» no cambian: las teclas ya puestas siguen igual.
 */
@action({ UUID: "live.corillo.streamerpro.mic" })
export class Mic extends AccionSP4<Ajustes> {
	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const c = canalDe(ev.payload.settings);
		await this.resultado(ev.action, await sp4.enviar("mic.alternar", c ? { canal: c.id } : {}));
	}

	protected override async pintar(a: Action<Ajustes>, s: Ajustes): Promise<void> {
		if (!a.isKey()) return;
		if (!sp4.conectado || !sp4.estado) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		const c = canalDe(s);
		if (!c) {
			await a.setState(0);
			return a.setTitle("Sin\nmicrófono");
		}
		await a.setState(c.silenciado ? 1 : 0);
		if (c.mic) return a.setTitle(c.silenciado ? "SILENCIADO" : "MIC");
		return a.setTitle(c.silenciado ? `${c.nombre}\nsilenciado` : c.nombre);
	}
}
