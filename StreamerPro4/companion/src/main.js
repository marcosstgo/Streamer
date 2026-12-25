// Módulo de Bitfocus Companion para Streamer Pro 4 (ver ../companion/HELP.md y ../../docs/hacer-controles.md).
// Usa el MISMO cliente que el plugin de Stream Deck (src/cliente.js, copiado de ../streamdeck): conexión, reintentos
// y respuestas ya probados en el CI contra la app de verdad.
import { InstanceBase, InstanceStatus, runEntrypoint } from "@companion-module/base";
import { ClienteSP4, PUERTO_DE_FABRICA } from "./cliente.js";
import { acciones } from "./acciones.js";
import { feedbacks } from "./feedbacks.js";
import { presets } from "./presets.js";
import { opciones } from "./opciones.js";
import { variables, valores } from "./variables.js";


class StreamerPro4 extends InstanceBase {
	/** @type {ClienteSP4} */
	sp4 = new ClienteSP4();
	/** Código de un solo uso de TERMINAR (lo da SP4 con el primer toque; vale 5 s). */
	terminar = { codigo: null, hasta: 0, timer: null };
	#listas = "";

	async init(config) {
		this.config = config;
		this.sp4.on("estado", (e) => this.#alCambiar(e));
		this.sp4.on("hola", () => this.setVariableValues({ version: this.sp4.version ?? "" }));
		this.sp4.on("conectado", () => this.updateStatus(InstanceStatus.Ok));
		this.sp4.on("desconectado", (motivo) => this.#estadoConexion(motivo));
		this.#definirTodo();
		this.#conectar();
	}

	async configUpdated(config) {
		this.config = config;
		this.#conectar();
	}

	async destroy() {
		clearTimeout(this.terminar.timer);
		this.sp4.cerrar();
	}

	getConfigFields() {
		return [
			{
				type: "static-text",
				id: "info",
				width: 12,
				label: "Streamer Pro 4",
				value:
					"Companion tiene que correr en la MISMA PC que Streamer Pro (el control local solo escucha en esa PC). " +
					"En Streamer Pro: Ajustes → Stream Deck y botoneras → prende «Control local» y copia el token.",
			},
			{ type: "textinput", id: "token", label: "Token (de Ajustes en Streamer Pro)", width: 8, default: "" },
			{ type: "number", id: "puerto", label: "Puerto", width: 4, default: PUERTO_DE_FABRICA, min: 1024, max: 65535 },
			{
				type: "checkbox",
				id: "permitir_vivo",
				label: "Permitir SALIR EN VIVO y TERMINAR desde Companion",
				width: 12,
				default: false,
				tooltip:
					"Apagado de fábrica: cualquiera que llegue a tus botones de Companion (por ejemplo desde la red) no te puede " +
					"poner en vivo ni sacarte del aire. Préndelo solo si tus botones de Companion están protegidos.",
			},
		];
	}

	#conectar() {
		const token = (this.config?.token ?? "").trim();
		if (!token) {
			this.updateStatus(InstanceStatus.BadConfig, "Falta el token (Ajustes → Stream Deck y botoneras en Streamer Pro)");
			this.sp4.cerrar();
			return;
		}
		this.updateStatus(InstanceStatus.Connecting);
		this.sp4.configurar({ puerto: Number(this.config.puerto) || PUERTO_DE_FABRICA, token });
	}

	#estadoConexion(motivo) {
		if (motivo === "token") this.updateStatus(InstanceStatus.AuthenticationFailure, "El token no es el de Streamer Pro");
		else if (motivo === "rechazada") this.updateStatus(InstanceStatus.ConnectionFailure, "Streamer Pro rechazó la conexión");
		else this.updateStatus(InstanceStatus.ConnectionFailure, "Streamer Pro no está abierto o el control local está apagado");
		this.setVariableValues({ conexion: "sin conexión" });
		this.checkFeedbacks();
	}

	/** Cada estado nuevo: variables y botones; si cambiaron las escenas, canales, fuentes o LUT, las listas de las acciones. */
	#alCambiar(e) {
		this.setVariableValues(valores(e, this.sp4.conectado));
		const listas = JSON.stringify([e.escenas, e.canales?.map((c) => [c.id, c.nombre]), e.fuentes?.map((f) => [f.id, f.nombre, f.escena]), e.luts]);
		if (listas !== this.#listas) {
			this.#listas = listas;
			this.#definirTodo();
		}
		this.checkFeedbacks();
	}

	#definirTodo() {
		this.setActionDefinitions(acciones(this));
		this.setFeedbackDefinitions(feedbacks(this));
		this.setVariableDefinitions(variables());
		this.setPresetDefinitions(presets(this));
	}

	/** SALIR EN VIVO y TERMINAR solo si la persona lo prendió en la conexión (apagado de fábrica). */
	permiteVivo() {
		if (this.config?.permitir_vivo === true) return true;
		this.log("warn", "SALIR EN VIVO y TERMINAR están apagados en esta conexión: prende «Permitir SALIR EN VIVO y TERMINAR desde Companion».");
		return false;
	}

	/** Manda un comando; si SP4 dice que no, se anota en el registro de Companion (con el mensaje de SP4). */
	async enviar(comando, args = {}) {
		const r = await this.sp4.enviar(comando, args);
		if (!r.ok) this.log("warn", `${comando}: ${r.mensaje ?? r.error}`);
		return r;
	}

	/** Listas para los menús de las acciones (lo que dice el último estado). */
	opciones() {
		return opciones(this.sp4.estado);
	}
}

runEntrypoint(StreamerPro4, []);
