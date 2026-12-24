import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

/** CAPTURA: foto del lienzo de programa (horizontal y vertical si hay) en PNG, en la carpeta de grabaciones. */
@action({ UUID: "live.corillo.streamerpro.captura" })
export class Captura extends AccionSP4<Ajustes> {
	#aviso: NodeJS.Timeout | null = null;
	#texto = "";

	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const r = await sp4.enviar("captura");
		if (!(await this.resultado(ev.action, r))) return;
		const n = Array.isArray(r.archivos) ? r.archivos.length : 1;
		this.#texto = n > 1 ? `✓ ${n} PNG` : "✓ PNG";
		if (this.#aviso) clearTimeout(this.#aviso);
		this.#aviso = setTimeout(() => { this.#aviso = null; this.pintarTodas(); }, 2000);
		this.pintarTodas();
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		if (!sp4.conectado || !sp4.estado) return a.setTitle(this.textoSinConexion());
		return a.setTitle(this.#aviso ? this.#texto : "CAPTURA");
	}
}
