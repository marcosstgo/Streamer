import { type Action, action, type KeyDownEvent } from "@elgato/streamdeck";
import { sp4 } from "../sp4.js";
import { AccionSP4 } from "./base.js";

type Ajustes = Record<string, never>;

const DESTELLO_MS = 2000;
const IMAGEN_MARCADO = "imgs/acciones/marcador/tecla-marcado";

/**
 * MARCADOR: guarda la hora del momento en la grabación y en la transmisión (lo mismo que Ctrl+Alt+M en SP4).
 * Al marcar, la tecla destella 2 s con «✓ 00:12:34» (también si se marcó con la tecla del teclado), y siempre dice
 * cuántos marcadores van en la sesión. Sin transmitir ni grabar se ve apagada y al tocarla dice «Nada que marcar».
 */
@action({ UUID: "live.corillo.streamerpro.marcador" })
export class Marcador extends AccionSP4<Ajustes> {
	#destello: { texto: string; imagen: boolean; timer: NodeJS.Timeout } | null = null;
	/** Los marcadores que ya se enseñaron (para destellar cuando sube, venga de donde venga). */
	#visto: number | null = null;

	constructor() {
		super();
		sp4.on("estado", () => {
			const e = sp4.estado;
			if (!e) return;
			const n = e.marcadores ?? 0;
			if (this.#visto !== null && n > this.#visto && e.ultimo_marcador) this.#destellar(`✓ ${e.ultimo_marcador}`, true);
			this.#visto = n;
		});
		sp4.on("desconectado", () => {
			this.#visto = null;
		});
	}

	override async onKeyDown(ev: KeyDownEvent<Ajustes>): Promise<void> {
		if (!sp4.conectado) return ev.action.showAlert();
		const r = await sp4.enviar("marcador");
		if (r.ok) {
			if (typeof r.marcador === "number") this.#visto = Math.max(this.#visto ?? 0, r.marcador);
			this.#destellar(`✓ ${typeof r.hora === "string" ? r.hora : ""}`, true);
			return;
		}
		await this.resultado(ev.action, r);
		if (r.error === "nada_que_marcar") this.#destellar("Nada que\nmarcar", false);
	}

	#destellar(texto: string, imagen: boolean): void {
		if (this.#destello) clearTimeout(this.#destello.timer);
		if (this.#destello?.imagen && !imagen) this.#imagenesDelManifiesto();
		this.#destello = {
			texto,
			imagen,
			timer: setTimeout(() => {
				this.#destello = null;
				if (imagen) this.#imagenesDelManifiesto();
				this.pintarTodas();
			}, DESTELLO_MS),
		};
		this.pintarTodas();
	}

	/** Vuelven las imágenes del manifiesto en los dos estados (por si cambió de estado durante el destello). */
	#imagenesDelManifiesto(): void {
		for (const a of this.actions)
			if (a.isKey()) for (const state of [0, 1] as const) void a.setImage(undefined, { state }).catch(() => {});
	}

	protected override async pintar(a: Action<Ajustes>): Promise<void> {
		if (!a.isKey()) return;
		const e = sp4.estado;
		if (!sp4.conectado || !e) {
			await a.setState(0);
			return a.setTitle(this.textoSinConexion());
		}
		const puede = e.en_vivo || e.grabando;
		await a.setState(puede ? 1 : 0);
		const d = this.#destello;
		if (d) {
			if (d.imagen) await a.setImage(IMAGEN_MARCADO);
			return a.setTitle(d.texto);
		}
		return a.setTitle(textoMarcador(e.marcadores ?? 0));
	}
}

/** «MARCAR» o «MARCAR\n3 marcas». */
export function textoMarcador(n: number): string {
	return n > 0 ? `MARCAR\n${n} ${n === 1 ? "marca" : "marcas"}` : "MARCAR";
}
