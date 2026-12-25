// Botones listos para arrastrar (Companion → Botones → Presets → Streamer Pro 4).
import { COLOR } from "./colores.js";

const boton = (category, name, text, actionId, options, bgcolor, feedbacks = []) => ({
	type: "button",
	category,
	name,
	style: { text, size: "auto", color: COLOR.blanco, bgcolor },
	steps: [{ down: [{ actionId, options }], up: [] }],
	feedbacks,
});
const fb = (feedbackId, style, options = {}) => ({ feedbackId, options, style });

export function presets(self) {
	const o = self.opciones();
	const p = {
		vivo: boton("Transmitir", "SALIR EN VIVO", "EN VIVO\\n$(sp4:kbps) kbps", "vivo", {}, COLOR.gris, [
			fb("conectando", { bgcolor: COLOR.naranja }),
			fb("en_vivo", { bgcolor: COLOR.rojo }),
			fb("sin_conexion", { bgcolor: COLOR.negro, text: "SP4\\nsin conexión" }),
		]),
		terminar: boton("Transmitir", "TERMINAR (dos toques)", "TERMINAR", "terminar", {}, COLOR.gris, [
			fb("terminar_pendiente", { bgcolor: COLOR.naranja, text: "¿Terminar?\\nToca otra vez" }),
		]),
		grabar: boton("Grabar y clips", "GRABAR", "GRABAR", "grabar", { modo: "alternar" }, COLOR.gris, [fb("grabando", { bgcolor: COLOR.rojo })]),
		pausa: boton("Grabar y clips", "Pausa", "PAUSA", "pausa", { modo: "alternar" }, COLOR.gris, [fb("pausado", { bgcolor: COLOR.naranja })]),
		clip: boton("Grabar y clips", "Clip", "CLIP\\n$(sp4:clips_guardados)", "clip", {}, COLOR.morado),
		marcador: boton("Grabar y clips", "Marcador", "MARCAR\\n$(sp4:ultimo_marcador)", "marcador", {}, COLOR.azul),
		clips: boton("Grabar y clips", "Clips sí / no", "CLIPS", "clips", { modo: "alternar" }, COLOR.gris, [fb("clips", { bgcolor: COLOR.verde })]),
		mic: boton("Audio", "Micrófono", "MIC", "mic", { modo: "alternar", canal: "" }, COLOR.verde, [fb("mic_silenciado", { bgcolor: COLOR.rojo, text: "MIC\\nOFF" }, { canal: "" })]),
		captura: boton("Otros", "Captura", "CAPTURA", "captura", {}, COLOR.gris),
	};
	// Un botón por escena (de las que hay en Streamer Pro ahora) y por canal de audio.
	for (const s of o.escenas) {
		p[`escena_${s.id}`] = boton("Escenas", s.label, s.label, "escena", { escena: s.id }, COLOR.gris, [fb("escena", { bgcolor: COLOR.verde }, { escena: s.id })]);
	}
	for (const c of o.canales) {
		p[`silenciar_${c.id}`] = boton("Audio", `Silenciar ${c.label}`, c.label, "mic", { modo: "alternar", canal: c.id }, COLOR.verde, [
			fb("mic_silenciado", { bgcolor: COLOR.rojo }, { canal: c.id }),
		]);
		p[`subir_${c.id}`] = boton("Audio", `${c.label} +3 dB`, `${c.label}\\n+3 dB`, "volumen", { canal: c.id, paso: 3 }, COLOR.gris);
		p[`bajar_${c.id}`] = boton("Audio", `${c.label} −3 dB`, `${c.label}\\n−3 dB`, "volumen", { canal: c.id, paso: -3 }, COLOR.gris);
	}
	return p;
}
