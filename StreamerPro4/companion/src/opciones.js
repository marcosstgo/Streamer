// Listas para los menús de las acciones y los colores, según el último estado de Streamer Pro.

export function opciones(e) {
	const escenas = (e?.escenas ?? []).map((n) => ({ id: n, label: n }));
	const canales = (e?.canales ?? []).map((c) => ({ id: c.id, label: c.nombre + (c.mic ? " (mic)" : "") }));
	// Una fuente en dos escenas sale dos veces en el estado: en el menú, una sola.
	const fuentes = [];
	const visuales = [];
	const vistas = new Set();
	for (const f of e?.fuentes ?? []) {
		if (vistas.has(f.id)) continue;
		vistas.add(f.id);
		fuentes.push({ id: f.id, label: f.nombre });
		if (f.visual) visuales.push({ id: f.id, label: f.nombre });
	}
	const luts = [{ id: "", label: "(sin LUT)" }, ...(e?.luts ?? []).map((l) => ({ id: l.id, label: l.nombre }))];
	return { escenas, canales, fuentes, visuales, luts };
}
