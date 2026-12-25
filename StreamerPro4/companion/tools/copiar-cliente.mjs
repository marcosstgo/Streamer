// Copia el cliente del control local que usa el plugin de Stream Deck (../streamdeck/src/cliente.ts, compilado a
// ../streamdeck/build/cliente.js) para que Companion use EXACTAMENTE el mismo código probado en el CI.
// Compilarlo primero:  cd ../streamdeck && npm ci && npx tsc -p tsconfig.cliente.json
import { copyFileSync, existsSync } from "node:fs";
const desde = new URL("../../streamdeck/build/cliente.js", import.meta.url);
if (!existsSync(desde)) {
	console.error("Falta ../streamdeck/build/cliente.js: cd ../streamdeck && npm ci && npx tsc -p tsconfig.cliente.json");
	process.exit(1);
}
copyFileSync(desde, new URL("../src/cliente.js", import.meta.url));
console.log("src/cliente.js copiado del plugin de Stream Deck");
