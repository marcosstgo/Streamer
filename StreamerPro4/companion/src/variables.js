// Variables para poner en el texto de los botones, p. ej. «$(sp4:kbps) kbps» o «$(sp4:ultimo_marcador)».

export function variables() {
	return [
		{ variableId: "conexion", name: "Conexión con Streamer Pro (conectado / sin conexión)" },
		{ variableId: "version", name: "Versión de Streamer Pro" },
		{ variableId: "vivo", name: "Transmisión (sin transmitir, conectando, EN VIVO, reconectando, terminando)" },
		{ variableId: "escena", name: "Escena que sale" },
		{ variableId: "grabando", name: "Grabando (sí / no)" },
		{ variableId: "kbps", name: "kbps de la transmisión" },
		{ variableId: "perdidos", name: "Cuadros perdidos" },
		{ variableId: "perdidos_pct", name: "Cuadros perdidos (%)" },
		{ variableId: "marcadores", name: "Marcadores en la sesión" },
		{ variableId: "ultimo_marcador", name: "Hora del último marcador" },
		{ variableId: "clips_guardados", name: "Clips guardados" },
	];
}

const VIVO = { inactivo: "sin transmitir", conectando: "conectando", en_vivo: "EN VIVO", reconectando: "reconectando", terminando: "terminando" };

export function valores(e, conectado) {
	return {
		conexion: conectado ? "conectado" : "sin conexión",
		vivo: VIVO[e.vivo] ?? e.vivo ?? "",
		escena: e.escena ?? "",
		grabando: e.grabando ? "sí" : "no",
		kbps: e.kbps ?? 0,
		perdidos: e.perdidos ?? 0,
		perdidos_pct: e.perdidos_pct ?? 0,
		marcadores: e.marcadores ?? 0,
		ultimo_marcador: e.ultimo_marcador ?? "",
		clips_guardados: e.clips_guardados ?? 0,
	};
}
