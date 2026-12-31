/**
 * La conexión con Streamer Pro, una sola para todo el plugin. El puerto y el token son ajustes globales del plugin
 * (los escribe el Property Inspector; Stream Deck los guarda).
 */
import streamDeck from "@elgato/streamdeck";
import { ClienteSP4, PUERTO_DE_FABRICA } from "./cliente.js";

export type AjustesGlobales = { puerto?: number | string; token?: string };

export const sp4 = new ClienteSP4();

export function aplicarAjustesGlobales(g: AjustesGlobales): void {
	const puerto = Number(g.puerto) || PUERTO_DE_FABRICA;
	sp4.configurar({ puerto, token: g.token ?? "" });
	streamDeck.logger.info(`Streamer Pro: conectando a 127.0.0.1:${puerto} (token ${g.token ? "sí" : "no"})`);
}

/** Lo que el Property Inspector necesita para mostrar el estado y las listas. */
export function infoParaPI(): Record<string, unknown> {
	const e = sp4.estado;
	return {
		tipo: "info",
		motivo: sp4.motivo,
		version: sp4.version,
		escenas: e?.escenas ?? [],
		canales: (e?.canales ?? []).map((c) => ({ id: c.id, nombre: c.nombre, mic: c.mic })),
		fuentes: (e?.fuentes ?? []).map((f) => ({ id: f.id, nombre: f.nombre, escena: f.escena, visual: f.visual })),
		luts: e?.luts ?? [],
		anuncios: (e?.anuncios ?? []).map((a) => ({ id: a.id, nombre: a.nombre, estilo: a.estilo })),
		destinos: (e?.destinos ?? []).map((d) => ({ id: d.id, nombre: d.nombre })),
	};
}
