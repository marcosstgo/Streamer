// Las acciones: las mismas 12 del plugin de Stream Deck, con los comandos del protocolo (docs/stream-deck.md).

const alternar = (_cual, nombres = { alternar: "Alternar", si: "Prender", no: "Apagar" }) => ({
	type: "dropdown",
	id: "modo",
	label: "Qué hacer",
	default: "alternar",
	choices: [
		{ id: "alternar", label: nombres.alternar },
		{ id: "si", label: nombres.si },
		{ id: "no", label: nombres.no },
	],
});

export function acciones(self) {
	const o = self.opciones();
	const conCustom = (id, label, choices) => ({
		type: "dropdown",
		id,
		label,
		choices,
		default: choices[0]?.id ?? "",
		allowCustom: true,
		tooltip: "Si Streamer Pro está cerrado no sale la lista: escribe el nombre tal cual.",
	});
	return {
		vivo: {
			name: "SALIR EN VIVO",
			description: "Las mismas revisiones del botón de la app. Apagado de fábrica: se prende en la conexión («Permitir SALIR EN VIVO y TERMINAR»).",
			options: [],
			callback: () => (self.permiteVivo() ? self.enviar("vivo.iniciar") : undefined),
		},
		terminar: {
			name: "TERMINAR la transmisión (toca dos veces)",
			description: "El primer toque no termina: pide confirmación por 5 s; el segundo, dentro de esos 5 s, termina. Apagado de fábrica: se prende en la conexión.",
			options: [],
			callback: async () => {
				if (!self.permiteVivo()) return;
				const t = self.terminar;
				if (t.codigo && Date.now() < t.hasta) {
					const codigo = t.codigo;
					t.codigo = null;
					clearTimeout(t.timer);
					self.checkFeedbacks("terminar_pendiente");
					await self.enviar("vivo.terminar", { confirmacion: codigo });
					return;
				}
				const r = await self.sp4.enviar("vivo.terminar");
				if (!r.ok && r.error === "confirmar" && r.confirmacion) {
					t.codigo = r.confirmacion;
					t.hasta = Date.now() + (Number(r.segundos) || 5) * 1000;
					clearTimeout(t.timer);
					t.timer = setTimeout(() => {
						t.codigo = null;
						self.checkFeedbacks("terminar_pendiente");
					}, t.hasta - Date.now());
					self.checkFeedbacks("terminar_pendiente");
				} else if (!r.ok) self.log("warn", `terminar: ${r.mensaje ?? r.error}`);
			},
		},
		grabar: {
			name: "GRABAR",
			options: [alternar("grabar", { alternar: "Alternar", si: "Empezar", no: "Parar" })],
			callback: (a) => self.enviar({ alternar: "grabar.alternar", si: "grabar.iniciar", no: "grabar.parar" }[a.options.modo] ?? "grabar.alternar"),
		},
		pausa: {
			name: "Pausar / seguir la grabación",
			options: [alternar("pausa", { alternar: "Alternar", si: "Pausar", no: "Seguir" })],
			callback: (a) => self.enviar({ alternar: "grabar.pausa", si: "grabar.pausar", no: "grabar.reanudar" }[a.options.modo] ?? "grabar.pausa"),
		},
		clip: { name: "Guardar clip", options: [], callback: () => self.enviar("clip") },
		marcador: { name: "Marcador (marca el momento)", options: [], callback: () => self.enviar("marcador") },
		clips: {
			name: "Clips con tecla (prender / apagar)",
			options: [alternar("clips")],
			callback: (a) => self.enviar({ alternar: "clips.alternar", si: "clips.prender", no: "clips.apagar" }[a.options.modo] ?? "clips.alternar"),
		},
		escena: {
			name: "Cambiar de escena",
			options: [conCustom("escena", "Escena", o.escenas)],
			callback: (a) => self.enviar("escena", { escena: String(a.options.escena ?? "") }),
		},
		mic: {
			name: "Micrófono / canal: silenciar",
			options: [
				alternar("mic", { alternar: "Alternar", si: "Silenciar", no: "Activar" }),
				{ ...conCustom("canal", "Canal (vacío = el primer micrófono)", [{ id: "", label: "(el primer micrófono)" }, ...o.canales]) },
			],
			callback: (a) => {
				const cmd = { alternar: "mic.alternar", si: "mic.silenciar", no: "mic.activar" }[a.options.modo] ?? "mic.alternar";
				const canal = String(a.options.canal ?? "");
				return self.enviar(cmd, canal ? { canal } : {});
			},
		},
		volumen: {
			name: "Volumen de un canal (subir / bajar)",
			options: [
				conCustom("canal", "Canal", o.canales),
				{ type: "number", id: "paso", label: "dB (negativo baja)", default: -3, min: -20, max: 20, step: 1 },
			],
			callback: (a) => {
				const paso = Number(a.options.paso);
				if (!paso) return self.log("warn", "volumen: el paso no puede ser 0");
				return self.enviar("volumen", { canal: String(a.options.canal ?? ""), paso_db: paso });
			},
		},
		fuente: {
			name: "Mostrar / ocultar una fuente",
			options: [
				alternar("fuente", { alternar: "Alternar", si: "Mostrar", no: "Ocultar" }),
				conCustom("fuente", "Fuente", o.fuentes),
				{ ...conCustom("escena", "Escena (vacío = la que sale)", [{ id: "", label: "(la que sale)" }, ...o.escenas]) },
			],
			callback: (a) => {
				const cmd = { alternar: "fuente.alternar", si: "fuente.mostrar", no: "fuente.ocultar" }[a.options.modo] ?? "fuente.alternar";
				const args = { fuente: String(a.options.fuente ?? "") };
				if (a.options.escena) args.escena = String(a.options.escena);
				return self.enviar(cmd, args);
			},
		},
		lut: {
			name: "LUT de una fuente",
			options: [conCustom("fuente", "Fuente", o.visuales), { type: "dropdown", id: "lut", label: "LUT", default: "", choices: o.luts }],
			callback: (a) => self.enviar("lut", { fuente: String(a.options.fuente ?? ""), lut: String(a.options.lut ?? "") }),
		},
		captura: { name: "Captura del lienzo (PNG)", options: [], callback: () => self.enviar("captura") },
	};
}
