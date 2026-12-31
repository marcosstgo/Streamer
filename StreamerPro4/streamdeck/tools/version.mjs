// Pone la versión del plugin en el manifest antes de validar y empaquetar.
// Stream Deck solo instala encima un .streamDeckPlugin con versión MAYOR que la instalada (con la misma, doble clic
// no hace nada: pasó el 20-dic con 0.1.0.0). Elgato pide 4 números enteros. Monótona igual que la app:
//   - etiqueta vM.m.p-beta.B → M.m.(p·2000+B).0       (v4.0.0-beta.6 → 4.0.6.0, beta.7 → 4.0.7.0)
//   - etiqueta final vM.m.p  → M.m.(p·2000+1999).0    (v4.0.0 → 4.0.1999.0: por encima de todas sus betas)
//   - rama, con la última etiqueta v4* de `git describe` → la de esa etiqueta con la corrida en el 4.º número
//     (después de beta.6: 4.0.6.<corrida>, entre beta.6 y beta.7)
//   - rama sin etiquetas v4 → 0.2.<corrida>.0;  local (sin CI) → la del manifest.
// Uso: node tools/version.mjs            (escribe y la imprime)
//      node tools/version.mjs --revisar ARCHIVO.streamDeckPlugin   (lee la del paquete y revisa formato y mínimo)
import { readFileSync, writeFileSync } from "node:fs";
import { execFileSync } from "node:child_process";

const MANIFEST = "live.corillo.streamerpro.sdPlugin/manifest.json";
const MINIMA = "0.2.0.0";
const FORMATO = /^\d+\.\d+\.\d+\.\d+$/;
const FINAL = 1999; // betas 1..1998

/** «v4.0.0-beta.6» → [4, 0, 6]; «v4.0.0» → [4, 0, 1999]; otra cosa → null. */
export function deEtiqueta(tag) {
	const m = /^v(\d+)\.(\d+)\.(\d+)(?:-beta\.(\d+))?$/.exec(tag ?? "");
	if (!m) return null;
	const beta = m[4] === undefined ? FINAL : Number(m[4]);
	if (beta < 1 || beta > FINAL) return null;
	return [Number(m[1]), Number(m[2]), Number(m[3]) * 2000 + beta];
}

/** ref = GITHUB_REF; run = GITHUB_RUN_NUMBER; ultima = `git describe --tags --match 'v4*' --abbrev=0` (o null). */
export function versionPara(ref, runNumber, ultima) {
	const tag = /^refs\/tags\/(v.*)$/.exec(ref ?? "");
	if (tag) {
		const t = deEtiqueta(tag[1]);
		if (!t) throw new Error(`etiqueta «${tag[1]}» sin versión de plugin`);
		return `${t.join(".")}.0`;
	}
	if (!runNumber) return null;
	const base = deEtiqueta(ultima);
	return base ? `${base.join(".")}.${Number(runNumber)}` : `0.2.${Number(runNumber)}.0`;
}

function ultimaEtiqueta() {
	try {
		return execFileSync("git", ["describe", "--tags", "--match", "v4*", "--abbrev=0", "HEAD"], { stdio: ["ignore", "pipe", "ignore"] }).toString().trim();
	} catch {
		return null;
	}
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
	const ultima = process.env.GITHUB_RUN_NUMBER ? ultimaEtiqueta() : null;
	const v = versionPara(process.env.GITHUB_REF, process.env.GITHUB_RUN_NUMBER, ultima) ?? m.Version;
	console.error(`última etiqueta v4*: ${ultima ?? "ninguna"}`);
	revisar(v, "manifest");
	if (m.Version !== v) {
		const texto = readFileSync(MANIFEST, "utf8").replace(/("Version":\s*)"[^"]*"/, `$1"${v}"`); // solo la primera: la del plugin
		writeFileSync(MANIFEST, texto);
	}
	console.log(v);
}
