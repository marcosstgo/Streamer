// Pruebas del módulo sin Companion: colores (feedbacks), variables, botones listos y acciones con un SP4 de mentira.
// Correr:  npm run probar   (la prueba con Companion de verdad está en ../docs/hacer-controles.md, «Cómo se probó»)
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, existsSync } from "node:fs";
import { feedbacks } from "../src/feedbacks.js";
import { acciones } from "../src/acciones.js";
import { presets } from "../src/presets.js";
import { variables, valores } from "../src/variables.js";
import { opciones } from "../src/opciones.js";

const ESTADO = {
	tipo: "estado", listo: true, vivo: "en_vivo", en_vivo: true, grabando: true, pausado: false, clips_prendidos: true,
	escena: "Juego", escenas: ["Principal", "Juego"], mic_silenciado: true, kbps: 6000, perdidos: 2, perdidos_pct: 0.1,
	marcadores: 3, ultimo_marcador: "00:12:34", clips_guardados: 1,
	canales: [{ id: "m1", nombre: "Micrófono", db: -3, silenciado: true, mic: true }, { id: "j1", nombre: "Juego", db: -6, silenciado: false, mic: false }],
	fuentes: [
		{ id: "c1", nombre: "Cámara", escena: "Principal", visible: false, visual: true, lut: null },
		{ id: "c1", nombre: "Cámara", escena: "Juego", visible: true, visual: true, lut: null },
		{ id: "t1", nombre: "Texto", escena: "Juego", visible: true, visual: false, lut: null },
	],
	luts: [{ id: "incluido:calido", nombre: "Cálido" }],
};

function falso(estado = ESTADO) {
	const enviados = [];
	const self = {
		sp4: {
			estado,
			conectado: true,
			async enviar(comando, args = {}) {
				enviados.push({ comando, ...args });
				if (comando === "vivo.terminar" && !args.confirmacion) return { ok: false, error: "confirmar", confirmacion: "abc", segundos: 5 };
				return { ok: true };
			},
		},
		terminar: { codigo: null, hasta: 0, timer: null },
		config: { permitir_vivo: true },
		permiteVivo() { return this.config.permitir_vivo === true; },
		log() {},
		checkFeedbacks() {},
		async enviar(c, a) { return this.sp4.enviar(c, a); },
		opciones() {
			return opciones(this.sp4.estado);
		},
	};
	return { self, enviados };
}

test("los colores siguen el estado", () => {
	const { self } = falso();
	const f = feedbacks(self);
	assert.equal(f.en_vivo.callback({ options: {} }), true);
	assert.equal(f.grabando.callback({ options: {} }), true);
	assert.equal(f.pausado.callback({ options: {} }), false);
	assert.equal(f.mic_silenciado.callback({ options: { canal: "" } }), true);
	assert.equal(f.mic_silenciado.callback({ options: { canal: "j1" } }), false);
	assert.equal(f.mic_silenciado.callback({ options: { canal: "Micrófono" } }), true, "también por nombre");
	assert.equal(f.escena.callback({ options: { escena: "Juego" } }), true);
	assert.equal(f.escena.callback({ options: { escena: "Principal" } }), false);
	// La Cámara está oculta en Principal y visible en Juego: cuenta la de la escena que sale.
	assert.equal(f.fuente_visible.callback({ options: { fuente: "c1" } }), true);
	assert.equal(f.sin_conexion.callback({ options: {} }), false);
});

test("sin conexión: nada prendido y el botón de sin conexión sí", () => {
	const { self } = falso(null);
	self.sp4.conectado = false;
	const f = feedbacks(self);
	for (const k of ["en_vivo", "grabando", "pausado", "clips", "conectando"]) assert.equal(f[k].callback({ options: {} }), false, k);
	assert.equal(f.sin_conexion.callback({ options: {} }), true);
});

test("variables", () => {
	const ids = variables().map((v) => v.variableId);
	const v = valores(ESTADO, true);
	for (const k of Object.keys(v)) assert.ok(ids.includes(k), `variable sin definir: ${k}`);
	assert.equal(v.vivo, "EN VIVO");
	assert.equal(v.kbps, 6000);
	assert.equal(v.ultimo_marcador, "00:12:34");
	assert.equal(valores({ vivo: "inactivo" }, false).conexion, "sin conexión");
});

test("botones listos: usan acciones y colores que existen, uno por escena y por canal", () => {
	const { self } = falso();
	const a = acciones(self), f = feedbacks(self), p = presets(self);
	for (const [k, b] of Object.entries(p)) {
		for (const s of b.steps) for (const x of s.down) assert.ok(a[x.actionId], `${k}: acción ${x.actionId}`);
		for (const x of b.feedbacks) assert.ok(f[x.feedbackId], `${k}: color ${x.feedbackId}`);
	}
	assert.ok(p.escena_Principal && p.escena_Juego);
	assert.ok(p.silenciar_m1 && p.subir_j1 && p.bajar_j1);
	assert.deepEqual(self.opciones().fuentes.map((x) => x.id), ["c1", "t1"], "la Cámara una sola vez");
	assert.deepEqual(self.opciones().visuales.map((x) => x.id), ["c1"], "el LUT solo en fuentes con imagen");
	// Las variables de los textos existen.
	const ids = new Set(variables().map((v) => v.variableId));
	for (const b of Object.values(p)) for (const m of b.style.text.matchAll(/\$\(sp4:(\w+)\)/g)) assert.ok(ids.has(m[1]), m[1]);
});

test("acciones mandan el comando del protocolo", async () => {
	const { self, enviados } = falso();
	const a = acciones(self);
	await a.grabar.callback({ options: { modo: "si" } });
	await a.pausa.callback({ options: { modo: "alternar" } });
	await a.mic.callback({ options: { modo: "no", canal: "" } });
	await a.mic.callback({ options: { modo: "si", canal: "j1" } });
	await a.volumen.callback({ options: { canal: "j1", paso: -3 } });
	await a.volumen.callback({ options: { canal: "j1", paso: 0 } }); // 0 no se manda
	await a.fuente.callback({ options: { modo: "no", fuente: "c1", escena: "" } });
	await a.lut.callback({ options: { fuente: "c1", lut: "incluido:calido" } });
	await a.clips.callback({ options: { modo: "no" } });
	assert.deepEqual(enviados, [
		{ comando: "grabar.iniciar" },
		{ comando: "grabar.pausa" },
		{ comando: "mic.activar" },
		{ comando: "mic.silenciar", canal: "j1" },
		{ comando: "volumen", canal: "j1", paso_db: -3 },
		{ comando: "fuente.ocultar", fuente: "c1" },
		{ comando: "lut", fuente: "c1", lut: "incluido:calido" },
		{ comando: "clips.apagar" },
	]);
});

test("TERMINAR: el primer toque no termina; el segundo, con el código, sí; pasados los 5 s vuelve a pedir", async () => {
	const { self, enviados } = falso();
	const a = acciones(self);
	await a.terminar.callback({ options: {} });
	assert.equal(self.terminar.codigo, "abc");
	assert.equal(feedbacks(self).terminar_pendiente.callback({ options: {} }), true);
	await a.terminar.callback({ options: {} });
	assert.deepEqual(enviados.at(-1), { comando: "vivo.terminar", confirmacion: "abc" });
	assert.equal(self.terminar.codigo, null);
	await a.terminar.callback({ options: {} });
	self.terminar.hasta = Date.now() - 1; // venció
	await a.terminar.callback({ options: {} });
	assert.deepEqual(enviados.at(-1), { comando: "vivo.terminar" }, "vencido: pide otra vez, no termina");
	clearTimeout(self.terminar.timer);
});

test("SALIR EN VIVO y TERMINAR no mandan nada si no se permitieron en la conexión", async () => {
	const { self, enviados } = falso();
	self.config.permitir_vivo = false;
	const a = acciones(self);
	await a.vivo.callback({ options: {} });
	await a.terminar.callback({ options: {} });
	await a.terminar.callback({ options: {} });
	assert.deepEqual(enviados, []);
	self.config.permitir_vivo = true;
	await a.vivo.callback({ options: {} });
	assert.deepEqual(enviados, [{ comando: "vivo.iniciar" }]);
});

test("el cliente es el mismo del plugin de Stream Deck", () => {
	const plugin = new URL("../../streamdeck/build/cliente.js", import.meta.url);
	if (!existsSync(plugin)) return; // sin compilar el plugin no hay con qué comparar
	assert.equal(readFileSync(new URL("../src/cliente.js", import.meta.url), "utf8"), readFileSync(plugin, "utf8"), "corre npm run cliente");
});
