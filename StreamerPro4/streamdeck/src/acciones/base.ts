import streamDeck, {
	type Action,
	type DidReceiveSettingsEvent,
	type SendToPluginEvent,
	SingletonAction,
	type WillAppearEvent,
	type WillDisappearEvent,
} from "@elgato/streamdeck";
import type { JsonObject, JsonValue } from "@elgato/utils";
import type { Respuesta } from "../cliente.js";
import { aplicarAjustesGlobales, infoParaPI, sp4 } from "../sp4.js";

/**
 * Base de las acciones: guarda los ajustes de cada tecla visible y las vuelve a pintar cuando SP4 manda un estado
 * nuevo o se corta la conexión. Cada acción solo dice cómo se pinta y qué hace al tocarla.
 */
export abstract class AccionSP4<T extends JsonObject> extends SingletonAction<T> {
	protected readonly ajustes = new Map<string, T>();

	constructor() {
		super();
		const repintar = () => this.pintarTodas();
		sp4.on("estado", repintar);
		sp4.on("conectado", repintar);
		sp4.on("desconectado", repintar);
	}

	override async onWillAppear(ev: WillAppearEvent<T>): Promise<void> {
		this.ajustes.set(ev.action.id, ev.payload.settings);
		await this.pintar(ev.action, ev.payload.settings);
	}

	override onWillDisappear(ev: WillDisappearEvent<T>): void {
		this.ajustes.delete(ev.action.id);
	}

	override async onDidReceiveSettings(ev: DidReceiveSettingsEvent<T>): Promise<void> {
		this.ajustes.set(ev.action.id, ev.payload.settings);
		await this.pintar(ev.action, ev.payload.settings);
	}

	/** El Property Inspector pide el estado de la conexión y las listas (escenas, canales), o probar otra vez. */
	override async onSendToPlugin(ev: SendToPluginEvent<JsonValue, T>): Promise<void> {
		const p = ev.payload as { tipo?: string; puerto?: number | string; token?: string } | null;
		if (p?.tipo === "probar") {
			aplicarAjustesGlobales({ puerto: p.puerto, token: p.token });
			await new Promise((r) => setTimeout(r, 1500));
		}
		await streamDeck.ui.sendToPropertyInspector(infoParaPI() as JsonValue);
	}

	pintarTodas(): void {
		for (const a of this.actions) void this.pintar(a, this.ajustes.get(a.id) ?? ({} as T)).catch(() => {});
		void streamDeck.ui.sendToPropertyInspector(infoParaPI() as JsonValue).catch(() => {});
	}

	protected abstract pintar(a: Action<T>, s: T): Promise<void>;

	/** Sin conexión: la tecla lo dice en vez de quedarse con un estado viejo. */
	protected textoSinConexion(): string {
		switch (sp4.motivo) {
			case "sin_token":
				return "Falta\ntoken";
			case "token":
				return "Token\nmalo";
			case "rechazada":
				return "SP4\nrechaza";
			default:
				return "SP4\napagado";
		}
	}

	/** Resultado de un comando: ✓ si salió, ⚠ y el motivo en el registro si no. */
	protected async resultado(a: Action<T>, r: Respuesta): Promise<boolean> {
		if (r.ok) return true;
		streamDeck.logger.warn(`Streamer Pro: ${r.error}: ${r.mensaje ?? ""}`);
		if (a.isKey() || a.isDial()) await a.showAlert();
		return false;
	}
}
