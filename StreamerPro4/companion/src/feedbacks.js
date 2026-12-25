// Cómo se pintan los botones según el estado que manda Streamer Pro (cada vez que algo cambia).
import { COLOR } from "./colores.js";

export function feedbacks(self) {
	const e = () => self.sp4.estado;
	const o = self.opciones();
	const simple = (name, description, color, cond) => ({
		type: "boolean",
		name,
		description,
		defaultStyle: { bgcolor: color, color: COLOR.blanco },
		options: [],
		callback: () => Boolean(e() && cond(e())),
	});
	return {
		en_vivo: simple("En vivo", "Rojo mientras transmites", COLOR.rojo, (s) => s.vivo === "en_vivo"),
		conectando: simple("Conectando o reconectando", "Naranja mientras conecta o reconecta", COLOR.naranja, (s) => s.vivo === "conectando" || s.vivo === "reconectando"),
		grabando: simple("Grabando", "Rojo mientras graba", COLOR.rojo, (s) => s.grabando === true),
		pausado: simple("Grabación en pausa", "Naranja con la grabación en pausa", COLOR.naranja, (s) => s.pausado === true),
		clips: simple("Clips prendidos", "Verde con «Clips con tecla» prendido", COLOR.verde, (s) => s.clips_prendidos === true),
		mic_silenciado: {
			type: "boolean",
			name: "Micrófono / canal silenciado",
			defaultStyle: { bgcolor: COLOR.rojo, color: COLOR.blanco },
			options: [{ type: "dropdown", id: "canal", label: "Canal (vacío = el primer micrófono)", default: "", allowCustom: true, choices: [{ id: "", label: "(el primer micrófono)" }, ...o.canales] }],
			callback: (f) => {
				const s = e();
				if (!s) return false;
				const canal = String(f.options.canal ?? "");
				if (!canal) return s.mic_silenciado === true;
				const c = s.canales?.find((x) => x.id === canal || x.nombre === canal);
				return c?.silenciado === true;
			},
		},
		escena: {
			type: "boolean",
			name: "Escena que sale",
			defaultStyle: { bgcolor: COLOR.verde, color: COLOR.blanco },
			options: [{ type: "dropdown", id: "escena", label: "Escena", default: o.escenas[0]?.id ?? "", allowCustom: true, choices: o.escenas }],
			callback: (f) => e()?.escena === String(f.options.escena ?? ""),
		},
		fuente_visible: {
			type: "boolean",
			name: "Fuente visible",
			defaultStyle: { bgcolor: COLOR.verde, color: COLOR.blanco },
			options: [{ type: "dropdown", id: "fuente", label: "Fuente", default: o.fuentes[0]?.id ?? "", allowCustom: true, choices: o.fuentes }],
			callback: (f) => {
				const s = e();
				const id = String(f.options.fuente ?? "");
				const todas = (s?.fuentes ?? []).filter((x) => x.id === id || x.nombre === id);
				// La de la escena que sale, si está ahí; si no, la primera.
				const x = todas.find((y) => y.escena === s?.escena) ?? todas[0];
				return x?.visible === true;
			},
		},
		terminar_pendiente: simple("TERMINAR esperando el segundo toque", "Naranja los 5 s en que el segundo toque termina", COLOR.naranja, () => Boolean(self.terminar.codigo) && Date.now() < self.terminar.hasta),
		sin_conexion: {
			type: "boolean",
			name: "Sin conexión con Streamer Pro",
			defaultStyle: { bgcolor: COLOR.gris, color: COLOR.blanco },
			options: [],
			callback: () => !self.sp4.conectado,
		},
	};
}
