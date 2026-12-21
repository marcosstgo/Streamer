// Pone la versión del plugin en el manifest antes de validar y empaquetar.
// Stream Deck solo instala encima un .streamDeckPlugin con versión MAYOR que la instalada (con la misma, doble clic
// no hace nada: pasó el 20-dic con 0.1.0.0). Elgato pide 4 números enteros.
//   - Etiqueta v4.x.y[-beta.N] → x.y.z.N de SP4 (beta N → N; versión final → 9999, por encima de sus betas).
//   - Ramas (CI) → 0.2.<GITHUB_RUN_NUMBER>.0: siempre creciente y mayor que 0.2.0.0 (el reempaque a mano que tiene Marcos).
//   - Local (sin CI) → la del manifest, sin tocarla.
// Uso: node tools/version.mjs            (escribe y la imprime)
//      node tools/version.mjs --revisar ARCHIVO.streamDeckPlugin   (lee la del paquete y revisa formato y mínimo)
import { readFileSync, writeFileSync } from "node:fs";
import { execFileSync } from "node:child_process";

const MANIFEST = "live.corillo.streamerpro.sdPlugin/manifest.json";
const MINIMA = "0.2.0.0";
const FORMATO = /^\d+\.\d+\.\d+\.\d+$/;

export function versionPara(ref, runNumber) {
	const tag = /^refs\/tags\/v(\d+)\.(\d+)\.(\d+)(?:-beta\.(\d+))?$/.exec(ref ?? "");
	if (tag) return `${tag[1]}.${tag[2]}.${tag[3]}.${tag[4] ?? 9999}`;
	if (runNumber) return `0.2.${Number(runNumber)}.0`;
	return null;
}

export function comparar(a, b) {
	const x = a.split(".").map(Number), y = b.split(".").map(Number);
	for (let i = 0; i < 4; i++) if (x[i] !== y[i]) return x[i] - y[i];
	return 0;
}

function revisar(v, donde) {
	if (!FORMATO.test(v)) throw new Error(`${donde}: «${v}» no son 4 números enteros`);
	if (comparar(v, MINIMA) <= 0) throw new Error(`${donde}: «${v}» no es mayor que ${MINIMA}`);
}

if (process.argv[2] === "--revisar") {
	const json = execFileSync("unzip", ["-p", process.argv[3], `${MANIFEST}`]).toString();
	const v = JSON.parse(json).Version;
	revisar(v, process.argv[3]);
	console.log(v);
} else if (import.meta.url === `file://${process.argv[1]}`) {
	const m = JSON.parse(readFileSync(MANIFEST, "utf8"));
	const v = versionPara(process.env.GITHUB_REF, process.env.GITHUB_RUN_NUMBER) ?? m.Version;
	revisar(v, "manifest");
	if (m.Version !== v) {
		const texto = readFileSync(MANIFEST, "utf8").replace(/("Version":\s*)"[^"]*"/, `$1"${v}"`); // solo la primera: la del plugin
		writeFileSync(MANIFEST, texto);
	}
	console.log(v);
}
