/**
 * Plugin de Streamer Pro 4 para Stream Deck. Habla con SP4 por el control local (127.0.0.1 + token; ver
 * ../docs/stream-deck.md). Funciona igual en un Stream Deck, el Virtual Stream Deck y Stream Deck +.
 */
import streamDeck from "@elgato/streamdeck";
import { Anuncio } from "./acciones/anuncio.js";
import { Clip } from "./acciones/clip.js";
import { Destino } from "./acciones/destino.js";
import { Escena } from "./acciones/escena.js";
import { Grabar } from "./acciones/grabar.js";
import { Captura } from "./acciones/captura.js";
import { Clips } from "./acciones/clips.js";
import { Fuente } from "./acciones/fuente.js";
import { LutAccion } from "./acciones/lut.js";
import { Marcador } from "./acciones/marcador.js";
import { Pausa } from "./acciones/pausa.js";
import { Mic } from "./acciones/mic.js";
import { Vivo } from "./acciones/vivo.js";
import { Volumen } from "./acciones/volumen.js";
import { type AjustesGlobales, aplicarAjustesGlobales, sp4 } from "./sp4.js";

// El token nunca va al registro: nivel «info» (no «trace», que copia los mensajes con Stream Deck).
streamDeck.logger.setLevel("info");

streamDeck.actions.registerAction(new Vivo());
streamDeck.actions.registerAction(new Grabar());
streamDeck.actions.registerAction(new Clip());
streamDeck.actions.registerAction(new Marcador());
streamDeck.actions.registerAction(new Pausa());
streamDeck.actions.registerAction(new Clips());
streamDeck.actions.registerAction(new Destino());
streamDeck.actions.registerAction(new Anuncio());
streamDeck.actions.registerAction(new Fuente());
streamDeck.actions.registerAction(new Captura());
streamDeck.actions.registerAction(new LutAccion());
streamDeck.actions.registerAction(new Escena());
streamDeck.actions.registerAction(new Mic());
streamDeck.actions.registerAction(new Volumen());

streamDeck.settings.onDidReceiveGlobalSettings<AjustesGlobales>((ev) => aplicarAjustesGlobales(ev.settings));
sp4.on("conectado", () => streamDeck.logger.info(`Streamer Pro conectado (versión ${sp4.version ?? "?"})`));
sp4.on("desconectado", (m) => streamDeck.logger.info(`Streamer Pro desconectado (${m})`));

await streamDeck.connect();
aplicarAjustesGlobales(await streamDeck.settings.getGlobalSettings<AjustesGlobales>());
