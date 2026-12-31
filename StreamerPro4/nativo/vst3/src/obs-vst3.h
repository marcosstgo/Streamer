// Streamer Pro: los datos de un efecto. Sustituye al obs-vst3.h de OBS, que VST3Plugin y VST3ComponentHolder incluyen.
// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include "VST3Plugin.h"

#include <atomic>
#include <cstdint>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

VST3HostApp *getHostApp() noexcept;

// kLento y kDanado: el filtro lo apagó solo en pleno uso; para volver a usarlo hay que ponerlo otra vez.
enum Estado : int { kCargando = 0, kListo = 1, kFallo = 2, kLento = 3, kDanado = 4 };

struct Vst3AudioData {
	Vst3AudioData();
	~Vst3AudioData();

	// Fijo desde que se crea.
	std::string id, path, title;
	std::string firstState, firstControl; // hexadecimal; se sueltan al cargar
	int sampleRate = 48000;
	int channels = 2;
	Steinberg::Vst::SpeakerArrangement layout = 0;

	// El hilo del sonido solo prueba este candado (try_lock): si está ocupado, ese pedacito sale sin efecto. El hilo de los
	// efectos lo toma para poner, quitar o reiniciar el efecto, y nunca con código del efecto que pueda abrir una ventana.
	std::mutex gate;
	std::unique_ptr<VST3Plugin> plugin; // se cambia en el hilo de los efectos y con el candado

	std::atomic<bool> dead{false};
	std::atomic<bool> bypass{false}; // lo escribe VST3Plugin::init si no hay entrada de sonido
	std::atomic<int> status{kCargando};
	std::atomic<int> window{0}; // 0 cerrada, 1 abierta, -1 el efecto no tiene
	std::atomic<uint32_t> latency{0}; // en muestras
	std::atomic<int64_t> blocks{0};
	std::atomic<int64_t> bad{0}; // pedazos en que el efecto falló o sacó sonido dañado
	std::atomic<uint32_t> load{0}; // cuánto usa del tiempo que tiene, en milésimas (promedio)
	std::atomic<int32_t> restart{0}; // lo que pidió restartComponent
	std::atomic<bool> dirty{false}; // cambió un ajuste

	// Solo en el hilo del sonido.
	int badRow = 0;
	double lateMs = 0;

	// Solo en el hilo de los efectos.
	uint64_t nextDrain = 0, nextSave = 0, nextOpenSave = 0;
	bool wasOpen = false;
	std::vector<uint8_t> lastState, lastControl;

	// El último ajuste guardado.
	std::mutex savedMutex;
	int64_t savedVersion = 0;
	std::string savedState, savedControl;
};
