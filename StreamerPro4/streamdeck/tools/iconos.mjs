// Genera los íconos del plugin (colores de Corillo: fondo #06143f, acento #ff6a3d).
// Teclas y lista de acciones en SVG (lo que recomienda Elgato); el ícono del plugin en PNG 256 y 512 (lo exige el manifiesto).
// Uso: npm run iconos   (los archivos generados se guardan en git; este script es la fuente)
import { Resvg } from "@resvg/resvg-js";
import { mkdirSync, writeFileSync } from "node:fs";
import path from "node:path";
import url from "node:url";

const raiz = path.resolve(path.dirname(url.fileURLToPath(import.meta.url)), "..", "live.corillo.streamerpro.sdPlugin", "imgs");
const FONDO = "#06143f";
const ACENTO = "#ff6a3d";
const ROJO = "#e0262d";
const CLARO = "#e8ecf8";
const TENUE = "#6f7aa6";

function escribir(rel, contenido) {
	const f = path.join(raiz, rel);
	mkdirSync(path.dirname(f), { recursive: true });
	writeFileSync(f, contenido);
}

// Dibujos en una caja de 48×48 (centro 24,24), solo trazos: se pintan del color que toque.
const dibujos = {
	vivo: (c) => `
		<circle cx="24" cy="24" r="5" fill="${c}"/>
		<path d="M15.5 15.5a12 12 0 0 0 0 17M32.5 15.5a12 12 0 0 1 0 17" stroke="${c}" stroke-width="3.2" fill="none" stroke-linecap="round"/>
		<path d="M10 10a19.8 19.8 0 0 0 0 28M38 10a19.8 19.8 0 0 1 0 28" stroke="${c}" stroke-width="3.2" fill="none" stroke-linecap="round"/>`,
	grabar: (c, lleno) => `
		<circle cx="24" cy="24" r="15" stroke="${c}" stroke-width="3.2" fill="none"/>
		<circle cx="24" cy="24" r="${lleno ? 9.5 : 8}" fill="${c}"/>`,
	clip: (c) => `
		<rect x="8" y="12" width="32" height="24" rx="4" stroke="${c}" stroke-width="3.2" fill="none"/>
		<path d="M8 19h32M15 12l-3 7M24 12l-3 7M33 12l-3 7" stroke="${c}" stroke-width="2.6" fill="none" stroke-linecap="round"/>
		<path d="M21 24.5v7l6-3.5z" fill="${c}"/>`,
	marcador: (c, lleno) => `
		<path d="M14 6.5h20a1.5 1.5 0 0 1 1.5 1.5v33l-11.5-8.5-11.5 8.5v-33a1.5 1.5 0 0 1 1.5-1.5z" stroke="${c}" stroke-width="3.2" fill="${lleno ? c : "none"}" stroke-linejoin="round"/>
		${lleno ? "" : `<path d="M24 13.5l2.1 4.3 4.7.7-3.4 3.3.8 4.7-4.2-2.2-4.2 2.2.8-4.7-3.4-3.3 4.7-.7z" fill="${c}"/>`}`,
	pausa: (c) => `
		<rect x="13" y="10" width="8" height="28" rx="2.5" fill="${c}"/>
		<rect x="27" y="10" width="8" height="28" rx="2.5" fill="${c}"/>`,
	ojo: (c, tachado) => `
		<path d="M5 24s7-12 19-12 19 12 19 12-7 12-19 12S5 24 5 24z" stroke="${c}" stroke-width="3.2" fill="none" stroke-linejoin="round"/>
		<circle cx="24" cy="24" r="5.5" fill="${c}"/>
		${tachado ? `<path d="M9 9l30 30" stroke="${c}" stroke-width="3.6" stroke-linecap="round"/>` : ""}`,
	destino: (c) => `
		<circle cx="24" cy="36" r="4" fill="${c}"/>
		<path d="M15.5 27.5a12 12 0 0 1 17 0M8.5 19.5a22 22 0 0 1 31 0" stroke="${c}" stroke-width="3.4" fill="none" stroke-linecap="round"/>`,
	anuncio: (c) => `
		<path d="M8 20.5v7a3 3 0 0 0 3 3h5l17 8.5v-30l-17 8.5h-5a3 3 0 0 0-3 3z" stroke="${c}" stroke-width="3.2" fill="none" stroke-linejoin="round"/>
		<path d="M16.5 31v6.5a3 3 0 0 0 3 3h1a3 3 0 0 0 3-3V34M39 19.5a7 7 0 0 1 0 9" stroke="${c}" stroke-width="3.2" fill="none" stroke-linecap="round" stroke-linejoin="round"/>`,
	captura: (c) => `
		<path d="M7 16.5a3 3 0 0 1 3-3h6l3-4.5h10l3 4.5h6a3 3 0 0 1 3 3V36a3 3 0 0 1-3 3H10a3 3 0 0 1-3-3z" stroke="${c}" stroke-width="3.2" fill="none" stroke-linejoin="round"/>
		<circle cx="24" cy="26" r="7" stroke="${c}" stroke-width="3.2" fill="none"/>`,
	lut: (c) => `
		<circle cx="24" cy="24" r="16" stroke="${c}" stroke-width="3.2" fill="none"/>
		<path d="M24 8a16 16 0 0 1 0 32z" fill="${c}"/>
		<circle cx="31.5" cy="19" r="2.6" fill="${c}"/>
		<circle cx="31.5" cy="29" r="2.6" fill="${c}"/>`,
	escena: (c) => `
		<rect x="7" y="11" width="34" height="22" rx="3.5" stroke="${c}" stroke-width="3.2" fill="none"/>
		<path d="M18 39h12M24 33v6" stroke="${c}" stroke-width="3.2" stroke-linecap="round"/>
		<path d="M13 28l7-7 5 5 4-4 6 6" stroke="${c}" stroke-width="2.6" fill="none" stroke-linecap="round" stroke-linejoin="round"/>`,
	mic: (c, tachado) => `
		<rect x="18" y="7" width="12" height="21" rx="6" stroke="${c}" stroke-width="3.2" fill="none"/>
		<path d="M12 23a12 12 0 0 0 24 0M24 35v6M18 41h12" stroke="${c}" stroke-width="3.2" fill="none" stroke-linecap="round"/>
		${tachado ? `<path d="M9 9l30 30" stroke="${c}" stroke-width="3.6" stroke-linecap="round"/>` : ""}`,
	volumen: (c) => `
		<path d="M8 19h7l9-8v26l-9-8H8z" stroke="${c}" stroke-width="3.2" fill="none" stroke-linejoin="round"/>
		<path d="M30 17.5a9 9 0 0 1 0 13M34.5 13a15.5 15.5 0 0 1 0 22" stroke="${c}" stroke-width="3.2" fill="none" stroke-linecap="round"/>`,
};

/** Tecla de 144×144 (Stream Deck la escala): fondo, dibujo arriba y espacio abajo para el título. */
function tecla(dibujo, { fondo = FONDO, color = ACENTO, borde = null } = {}) {
	return `<svg xmlns="http://www.w3.org/2000/svg" width="144" height="144" viewBox="0 0 144 144">
	<rect width="144" height="144" fill="${fondo}"/>
	${borde ? `<rect x="5" y="5" width="134" height="134" rx="14" fill="none" stroke="${borde}" stroke-width="6"/>` : ""}
	<g transform="translate(36 14) scale(1.5)">${dibujo(color)}</g>
</svg>
`;
}

/** Ícono de la lista de acciones: blanco, sin fondo (pauta de Elgato). */
function iconoLista(dibujo) {
	return `<svg xmlns="http://www.w3.org/2000/svg" width="40" height="40" viewBox="0 0 48 48">${dibujo("#FFFFFF")}</svg>\n`;
}

// Vivo: apagado azul con la antena naranja; en vivo todo rojo («EN VIVO» rojo, como la app).
escribir("acciones/vivo/tecla.svg", tecla(dibujos.vivo));
escribir("acciones/vivo/tecla-envivo.svg", tecla(dibujos.vivo, { fondo: ROJO, color: "#ffffff" }));
escribir("acciones/vivo/icono.svg", iconoLista(dibujos.vivo));
// Grabar
escribir("acciones/grabar/tecla.svg", tecla((c) => dibujos.grabar(c, false)));
escribir("acciones/grabar/tecla-grabando.svg", tecla((c) => dibujos.grabar(c, true), { fondo: FONDO, color: ROJO, borde: ROJO }));
escribir("acciones/grabar/icono.svg", iconoLista((c) => dibujos.grabar(c, false)));
// Clip
escribir("acciones/clip/tecla.svg", tecla(dibujos.clip));
escribir("acciones/clip/icono.svg", iconoLista(dibujos.clip));
// Marcador: sin nada que marcar, apagado (claro y tenue); en vivo o grabando, naranja con borde; al marcar, destello
// naranja con el marcador lleno (2 s, con «✓ 00:12:34»).
escribir("acciones/marcador/tecla.svg", tecla((c) => dibujos.marcador(c, false), { color: TENUE }));
escribir("acciones/marcador/tecla-lista.svg", tecla((c) => dibujos.marcador(c, false), { borde: ACENTO }));
escribir("acciones/marcador/tecla-marcado.svg", tecla((c) => dibujos.marcador(c, true), { fondo: ACENTO, color: FONDO }));
escribir("acciones/marcador/icono.svg", iconoLista((c) => dibujos.marcador(c, false)));
// Pausar: naranja; en pausa, fondo naranja.
escribir("acciones/pausa/tecla.svg", tecla(dibujos.pausa));
escribir("acciones/pausa/tecla-pausado.svg", tecla(dibujos.pausa, { fondo: ACENTO, color: FONDO }));
escribir("acciones/pausa/icono.svg", iconoLista(dibujos.pausa));
// Clips sí / no: apagados en gris tenue; prendidos en naranja con borde.
escribir("acciones/clips/tecla.svg", tecla(dibujos.clip, { color: TENUE }));
escribir("acciones/clips/tecla-prendidos.svg", tecla(dibujos.clip, { borde: ACENTO }));
escribir("acciones/clips/icono.svg", iconoLista(dibujos.clip));
// Destino: apagado en gris tenue; prendido en naranja con borde.
escribir("acciones/destino/tecla.svg", tecla(dibujos.destino, { color: TENUE }));
escribir("acciones/destino/tecla-prendido.svg", tecla(dibujos.destino, { borde: ACENTO }));
escribir("acciones/destino/icono.svg", iconoLista(dibujos.destino));
// Anuncio: en pantalla = borde naranja.
escribir("acciones/anuncio/tecla.svg", tecla(dibujos.anuncio));
escribir("acciones/anuncio/tecla-puesto.svg", tecla(dibujos.anuncio, { borde: ACENTO }));
escribir("acciones/anuncio/icono.svg", iconoLista(dibujos.anuncio));
// Captura
escribir("acciones/captura/tecla.svg", tecla(dibujos.captura));
escribir("acciones/captura/icono.svg", iconoLista(dibujos.captura));
// Fuente: oculta = ojo tachado tenue; visible = ojo naranja con borde.
escribir("acciones/fuente/tecla.svg", tecla((c) => dibujos.ojo(c, true), { color: TENUE }));
escribir("acciones/fuente/tecla-visible.svg", tecla((c) => dibujos.ojo(c, false), { borde: ACENTO }));
escribir("acciones/fuente/icono.svg", iconoLista((c) => dibujos.ojo(c, false)));
// LUT: puesto = fondo naranja.
escribir("acciones/lut/tecla.svg", tecla(dibujos.lut, { color: CLARO }));
escribir("acciones/lut/tecla-puesto.svg", tecla(dibujos.lut, { fondo: ACENTO, color: FONDO }));
escribir("acciones/lut/icono.svg", iconoLista(dibujos.lut));
// Escena: la activa con el fondo naranja
escribir("acciones/escena/tecla.svg", tecla(dibujos.escena, { color: CLARO }));
escribir("acciones/escena/tecla-activa.svg", tecla(dibujos.escena, { fondo: ACENTO, color: FONDO }));
escribir("acciones/escena/icono.svg", iconoLista(dibujos.escena));
// Mic: activo naranja; silenciado tachado en rojo
escribir("acciones/mic/tecla.svg", tecla((c) => dibujos.mic(c, false)));
escribir("acciones/mic/tecla-silenciado.svg", tecla((c) => dibujos.mic(c, true), { color: ROJO, borde: ROJO }));
escribir("acciones/mic/icono.svg", iconoLista((c) => dibujos.mic(c, false)));
// Volumen
escribir("acciones/volumen/tecla.svg", tecla(dibujos.volumen));
escribir("acciones/volumen/icono.svg", iconoLista(dibujos.volumen));
escribir("acciones/volumen/perilla.svg", `<svg xmlns="http://www.w3.org/2000/svg" width="48" height="48" viewBox="0 0 48 48">${dibujos.volumen(ACENTO)}</svg>\n`);

// Categoría (lista de acciones): blanca, sin fondo.
escribir("plugin/categoria.svg", iconoLista(dibujos.vivo));

// Ícono del plugin (Preferencias de Stream Deck): PNG 256 y 512.
const plugin = `<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">
	<rect width="512" height="512" rx="104" fill="${FONDO}"/>
	<g transform="translate(112 112) scale(6)">${dibujos.vivo(ACENTO)}</g>
</svg>`;
for (const [nombre, ancho] of [["plugin/icono.png", 256], ["plugin/icono@2x.png", 512]]) {
	const png = new Resvg(plugin, { fitTo: { mode: "width", value: ancho } }).render().asPng();
	escribir(nombre, png);
}
// Vista previa de todas las teclas juntas (solo para revisar; no va en el plugin).
const previa = ["vivo/tecla", "vivo/tecla-envivo", "grabar/tecla", "grabar/tecla-grabando", "clip/tecla", "marcador/tecla", "marcador/tecla-lista", "marcador/tecla-marcado", "pausa/tecla", "pausa/tecla-pausado", "clips/tecla", "clips/tecla-prendidos", "destino/tecla", "destino/tecla-prendido", "anuncio/tecla", "anuncio/tecla-puesto", "captura/tecla", "fuente/tecla", "fuente/tecla-visible", "lut/tecla", "lut/tecla-puesto", "escena/tecla", "escena/tecla-activa", "mic/tecla", "mic/tecla-silenciado", "volumen/tecla"];
const { readFileSync } = await import("node:fs");
const piezas = previa.map((p, i) => {
	const svg = readFileSync(path.join(raiz, "acciones", p + ".svg"), "utf8").replace(/<\?xml[^>]*>/, "");
	const b64 = Buffer.from(svg).toString("base64");
	return `<image x="${(i % 5) * 152 + 8}" y="${Math.floor(i / 5) * 152 + 8}" width="144" height="144" href="data:image/svg+xml;base64,${b64}"/>`;
});
const filas = Math.ceil(previa.length / 5);
const hoja = `<svg xmlns="http://www.w3.org/2000/svg" width="768" height="${filas * 152 + 8}"><rect width="768" height="${filas * 152 + 8}" fill="#1b1b1f"/>${piezas.join("")}</svg>`;
mkdirSync(path.resolve(raiz, "..", "..", "iconos"), { recursive: true });
writeFileSync(path.resolve(raiz, "..", "..", "iconos", "teclas.png"), new Resvg(hoja).render().asPng());
console.log("Íconos listos en", raiz);
