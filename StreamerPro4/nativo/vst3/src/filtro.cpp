// Streamer Pro: efectos VST3 como filtro de sonido de libobs.
//
// De OBS 33.1.0 (plugins/obs-vst3, GPL-2.0-or-later) sale todo lo que habla con el efecto: VST3Plugin, VST3ComponentHolder y
// VST3HostApp. Alrededor cambia esto:
//  - Crear, guardar y borrar no hacen esperar al motor: se piden y se leen después.
//  - El sonido no espera nunca ni pide memoria, y pasa por el efecto en el mismo pedazo en que llega (sin los 10 ms de más).
//  - Lo que el efecto dice que tarda se resta de la hora del sonido.
//  - Si falla o saca sonido dañado, sale el sonido sin efecto; si sigue, o si tarda más de lo que dura el sonido, se apaga solo.
//  - La lista de efectos la hace otro programa (lista/lista.cpp), uno por uno.
// No trae el «sidechain» de OBS: la app ya baja el sonido al hablar con su compresor.
// SPDX-License-Identifier: GPL-2.0-or-later
#include "obs-vst3.h"

#include "HiloUi.h"
#include "VST3HostApp.h"

#include <obs-module.h>
#include <media-io/audio-io.h>

#include <windows.h>
#include <pmmintrin.h>
#include <xmmintrin.h>

#include <algorithm>
#include <cmath>
#include <future>

OBS_DECLARE_MODULE()

namespace {
constexpr int kMaxBlock = 1024;
constexpr int kMaxBadRow = 100;    // pedazos dañados seguidos (~1 s)
constexpr double kMaxLateMs = 400; // atraso acumulado que ya cortaría el directo
using Data = Vst3AudioData;
using DataPtr = std::shared_ptr<Data>;

VST3HostApp *hostApp = nullptr;
double clockHz = 1;
std::vector<DataPtr> all; // solo en el hilo de los efectos

std::string toHex(const std::vector<uint8_t> &v)
{
	constexpr char d[] = "0123456789abcdef";
	std::string s(v.size() * 2, '0');
	for (size_t i = 0; i < v.size(); ++i) {
		s[2 * i] = d[v[i] >> 4];
		s[2 * i + 1] = d[v[i] & 15];
	}
	return s;
}

std::vector<uint8_t> fromHex(const std::string &s)
{
	auto digit = [](char c) {
		return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
	};
	std::vector<uint8_t> v(s.size() / 2);
	for (size_t i = 0; i < v.size(); ++i) {
		const int a = digit(s[2 * i]), b = digit(s[2 * i + 1]);
		if (a < 0 || b < 0) {
			return {};
		}
		v[i] = static_cast<uint8_t>(a << 4 | b);
	}
	return s.size() % 2 ? std::vector<uint8_t>() : v;
}

Steinberg::Vst::SpeakerArrangement arrangement(speaker_layout layout)
{
	namespace A = Steinberg::Vst::SpeakerArr;
	switch (layout) {
	case SPEAKERS_MONO: return A::kMono;
	case SPEAKERS_STEREO: return A::kStereo;
	case SPEAKERS_2POINT1: return A::kStereo | Steinberg::Vst::kSpeakerLfe;
	case SPEAKERS_4POINT0: return A::k40Music;
	case SPEAKERS_4POINT1: return A::k41Music;
	case SPEAKERS_5POINT1: return A::k51;
	case SPEAKERS_7POINT1: return A::k71Music;
	default: return A::kEmpty;
	}
}

// ---------------- en el hilo de los efectos ----------------

void capture(Data &d)
{
	std::vector<uint8_t> state, control;
	// Si el efecto no puede guardar, se queda lo último que sí se guardó.
	if (!d.plugin->saveStates(state, control) || (state == d.lastState && control == d.lastControl)) {
		return;
	}
	std::string a = toHex(state), b = toHex(control);
	d.lastState = std::move(state);
	d.lastControl = std::move(control);
	std::lock_guard<std::mutex> lock(d.savedMutex);
	d.savedState = std::move(a);
	d.savedControl = std::move(b);
	++d.savedVersion;
}

void load(const DataPtr &d)
{
	if (d->dead) {
		return;
	}
	auto p = std::make_unique<VST3Plugin>();
	p->filterData = d.get();
	if (!p->init(d->id, d->path, d->sampleRate, kMaxBlock, d->layout)) {
		blog(LOG_WARNING, "[VST3] no se pudo cargar «%s»", d->path.c_str());
		p.reset();
		d->status = kFallo;
		return;
	}
	if (d->dead) { // lo quitaron mientras cargaba
		return;
	}
	if (!d->firstState.empty()) {
		d->lastState = fromHex(d->firstState);
		d->lastControl = fromHex(d->firstControl);
		if (!p->loadStates(d->lastState, d->lastControl)) {
			blog(LOG_WARNING, "[VST3] «%s» no aceptó sus ajustes guardados", p->name.c_str());
		}
		d->firstState = d->firstControl = {};
	}
	d->latency = p->audioEffect->getLatencySamples();
	p->setProcessing(true);
	blog(LOG_INFO, "[VST3] «%s» listo (tarda %u muestras)", p->name.c_str(), d->latency.load());
	{
		std::lock_guard<std::mutex> lock(d->gate);
		d->plugin = std::move(p);
	}
	all.push_back(d);
	d->status = kListo;
}

void unload(const DataPtr &d)
{
	all.erase(std::remove(all.begin(), all.end(), d), all.end());
	std::unique_ptr<VST3Plugin> p;
	{
		std::lock_guard<std::mutex> lock(d->gate);
		p = std::move(d->plugin);
	}
}

void showWindow(const DataPtr &d, bool open)
{
	if (d->dead || !d->plugin) {
		return;
	}
	VST3Plugin &p = *d->plugin;
	if (!open) {
		p.hideEditor();
		return;
	}
	// La ventana se crea la primera vez que se pide: quien no la abre no la paga.
	if (!p.view && !p.createView()) {
		p.view = nullptr;
		d->window = -1;
		return;
	}
	p.showEditor();
	d->window = p.isEditorVisible() ? 1 : -1;
}

void restarted(Data &d, int32_t flags)
{
	using namespace Steinberg::Vst;
	VST3Plugin &p = *d.plugin;
	if (flags & kLatencyChanged) {
		std::lock_guard<std::mutex> lock(d.gate);
		p.setProcessing(false);
		p.vstPlug->setActive(false);
		p.vstPlug->setActive(true);
		p.setProcessing(true);
		d.latency = p.audioEffect->getLatencySamples();
	}
	if (flags & kParamValuesChanged) {
		const int32_t n = p.editController->getParameterCount();
		for (int32_t i = 0; i < n; ++i) {
			ParameterInfo info{};
			if (p.editController->getParameterInfo(i, info) == Steinberg::kResultOk) {
				p.guiToDsp.addChange(info.id, p.editController->getParamNormalized(info.id), 0);
			}
		}
	}
}

unsigned long tick()
{
	const uint64_t now = GetTickCount64();
	uint64_t next = UINT64_MAX;
	for (const auto &d : all) {
		if (const int32_t flags = d->restart.exchange(0)) {
			restarted(*d, flags);
		}
		VST3Plugin &p = *d->plugin;
		const bool open = p.isEditorVisible();
		if (open) {
			d->window = 1;
		} else if (d->window == 1) {
			d->window = 0;
		}
		// Lo que el efecto le avisa a su ventana (los medidores). Cerrada basta con vaciarlo, para que abra al día.
		if (now >= d->nextDrain || (open && !d->wasOpen)) {
			p.drainDspToGui();
			d->nextDrain = now + (open ? 33 : 1000);
		}
		next = std::min(next, d->nextDrain);
		// Los ajustes: un segundo después de un cambio, al cerrar la ventana y, con ella abierta, de vez en cuando (hay
		// efectos que cambian sin avisar).
		const bool dirty = d->dirty;
		if ((dirty && now >= d->nextSave) || (open && now >= d->nextOpenSave) || (d->wasOpen && !open)) {
			d->dirty = false;
			capture(*d);
			const uint64_t cost = GetTickCount64() - now;
			d->nextSave = now + std::max<uint64_t>(1000, 20 * cost);
			d->nextOpenSave = now + std::max<uint64_t>(5000, 40 * cost);
		} else if (dirty) {
			next = std::min(next, d->nextSave);
		}
		d->wasOpen = open;
	}
	return next == UINT64_MAX ? INFINITE : static_cast<unsigned long>(std::max(now + 1, next) - now);
}

// ---------------- lo que llama libobs ----------------

const char *name(void *)
{
	return "VST3";
}

Data &of(void *data)
{
	return **static_cast<DataPtr *>(data);
}

// Cómo está, sin esperar.
void read(void *data, calldata_t *cd)
{
	Data &d = of(data);
	calldata_set_int(cd, "estado", d.status);
	calldata_set_int(cd, "ventana", d.window);
	calldata_set_int(cd, "latencia", d.latency);
	calldata_set_int(cd, "pedazos", d.blocks);
	calldata_set_int(cd, "fallas", d.bad);
	calldata_set_int(cd, "uso", d.load);
	std::lock_guard<std::mutex> lock(d.savedMutex);
	calldata_set_int(cd, "version", d.savedVersion);
}

void saved(void *data, calldata_t *cd)
{
	Data &d = of(data);
	std::lock_guard<std::mutex> lock(d.savedMutex);
	calldata_set_int(cd, "version", d.savedVersion);
	calldata_set_string(cd, "ajustes", d.savedState.c_str());
	calldata_set_string(cd, "control", d.savedControl.c_str());
}

void window(void *data, calldata_t *cd)
{
	const bool open = calldata_bool(cd, "abrir");
	hilo_ui::post([d = *static_cast<DataPtr *>(data), open] { showWindow(d, open); });
}

// Guarda ya y espera lo que se diga (al cerrar la app). Si el efecto está trancado, se queda lo último guardado.
void captureNow(void *data, calldata_t *cd)
{
	auto done = std::make_shared<std::promise<void>>();
	auto ready = done->get_future();
	hilo_ui::post([d = *static_cast<DataPtr *>(data), done] {
		if (d->plugin) {
			capture(*d);
		}
		done->set_value();
	});
	calldata_set_bool(cd, "listo", ready.wait_for(std::chrono::milliseconds(calldata_int(cd, "ms"))) == std::future_status::ready);
}

void *create(obs_data_t *settings, obs_source_t *source)
{
	auto d = std::make_shared<Data>();
	d->id = obs_data_get_string(settings, "id");
	d->path = obs_data_get_string(settings, "ruta");
	d->title = obs_data_get_string(settings, "titulo");
	d->firstState = obs_data_get_string(settings, "ajustes");
	d->firstControl = obs_data_get_string(settings, "control");
	d->savedState = d->firstState;
	d->savedControl = d->firstControl;
	const struct audio_output_info *info = audio_output_get_info(obs_get_audio());
	d->sampleRate = static_cast<int>(info->samples_per_sec);
	d->channels = static_cast<int>(get_audio_channels(info->speakers));
	d->layout = arrangement(info->speakers);

	auto *data = new DataPtr(d);
	proc_handler_t *ph = obs_source_get_proc_handler(source);
	proc_handler_add(ph, "void leer(out int estado, out int ventana, out int latencia, out int pedazos, out int fallas, out int uso, out int version)", read, data);
	proc_handler_add(ph, "void guardado(out int version, out string ajustes, out string control)", saved, data);
	proc_handler_add(ph, "void ventana(in bool abrir)", window, data);
	proc_handler_add(ph, "void capturar(in int ms, out bool listo)", captureNow, data);
	hilo_ui::post([d] { load(d); });
	return data;
}

void destroy(void *data)
{
	auto *p = static_cast<DataPtr *>(data);
	(*p)->dead = true;
	hilo_ui::post([d = std::move(*p)] { unload(d); });
	delete p;
}

// Los números diminutos (la cola de una reverberación) hacen a la CPU ir decenas de veces más lenta: se cuentan como cero.
struct FastFloats {
	const unsigned int before = _mm_getcsr();
	FastFloats() { _mm_setcsr(before | _MM_FLUSH_ZERO_ON | _MM_DENORMALS_ZERO_ON); }
	~FastFloats() { _mm_setcsr(before); }
};

struct obs_audio_data *filterAudio(void *data, struct obs_audio_data *audio)
{
	Data &d = of(data);
	if (d.status.load(std::memory_order_relaxed) != kListo) {
		return audio;
	}
	// También si un pedacito pasa sin efecto: así la hora del sonido nunca brinca hacia atrás.
	audio->timestamp -= uint64_t(d.latency.load(std::memory_order_relaxed)) * 1000000000ULL / d.sampleRate;
	std::unique_lock<std::mutex> lock(d.gate, std::try_to_lock);
	if (!lock || !d.plugin) {
		return audio;
	}
	VST3Plugin &p = *d.plugin;
	auto &in = p.processData.inputs[p.mainInputBusIndex];
	auto &out = p.processData.outputs[p.mainOutputBusIndex];
	if (in.numChannels < 1 || out.numChannels < 1) {
		return audio;
	}
	const FastFloats fast;
	float *channel[MAX_AV_PLANES] = {};
	for (int c = 0; c < d.channels; ++c) {
		channel[c] = reinterpret_cast<float *>(audio->data[c]);
		if (!channel[c]) {
			return audio;
		}
	}

	for (uint32_t at = 0; at < audio->frames;) {
		const int n = static_cast<int>(std::min<uint32_t>(kMaxBlock, audio->frames - at));
		in.silenceFlags = out.silenceFlags = 0;
		for (int c = 0; c < in.numChannels; ++c) {
			if (c < d.channels) {
				memcpy(in.channelBuffers32[c], channel[c] + at, n * sizeof(float));
			} else {
				memset(in.channelBuffers32[c], 0, n * sizeof(float));
			}
		}
		// Las otras entradas (el «sidechain») van en silencio: el kit no las limpia y traían lo que hubiera en la memoria.
		for (int b = 0; b < p.processData.numInputs; ++b) {
			auto &other = p.processData.inputs[b];
			if (b == p.mainInputBusIndex || !other.channelBuffers32) {
				continue;
			}
			for (int c = 0; c < other.numChannels; ++c) {
				if (other.channelBuffers32[c]) {
					memset(other.channelBuffers32[c], 0, n * sizeof(float));
				}
			}
			other.silenceFlags = other.numChannels < 64 ? (1ULL << other.numChannels) - 1 : ~0ULL;
		}
		LARGE_INTEGER before, after;
		QueryPerformanceCounter(&before);
		bool ok = p.process(n);
		QueryPerformanceCounter(&after);
		if (ok) {
			// Un solo valor infinito o «no es un número» dañaría todo lo que viene después.
			float check = 0;
			for (int c = 0; c < std::min<int>(d.channels, out.numChannels); ++c) {
				const float *x = out.channelBuffers32[c];
				for (int i = 0; i < n; ++i) {
					check += x[i] * 0.0f;
				}
			}
			ok = check == 0;
		}
		if (ok) {
			for (int c = 0; c < d.channels; ++c) {
				memcpy(channel[c] + at, out.channelBuffers32[std::min<int>(c, out.numChannels - 1)], n * sizeof(float));
			}
			d.badRow = 0;
		} else {
			d.bad.fetch_add(1, std::memory_order_relaxed);
			if (++d.badRow >= kMaxBadRow) {
				d.status = kDanado;
			}
		}
		// Un tropiezo suelto se perdona: lo atrasado se va pagando con el tiempo que sobra después.
		const double took = 1000.0 * static_cast<double>(after.QuadPart - before.QuadPart) / clockHz;
		const double has = 1000.0 * n / d.sampleRate;
		d.lateMs = std::max(0.0, d.lateMs + took - has);
		if (d.lateMs > kMaxLateMs) {
			d.status = kLento;
		}
		const uint32_t load = d.load.load(std::memory_order_relaxed);
		d.load.store(static_cast<uint32_t>(load + (1000.0 * took / has - load) / 32), std::memory_order_relaxed);
		d.blocks.fetch_add(1, std::memory_order_relaxed);
		at += n;
	}
	return audio;
}
} // namespace

Vst3AudioData::Vst3AudioData()
{
	hilo_ui::retain();
}

Vst3AudioData::~Vst3AudioData()
{
	hilo_ui::release();
}

VST3HostApp *getHostApp() noexcept
{
	return hostApp;
}

bool obs_module_load(void)
{
	// No se borra: un efecto que se quede vivo al cerrar todavía lo tiene.
	LARGE_INTEGER hz;
	QueryPerformanceFrequency(&hz);
	clockHz = static_cast<double>(hz.QuadPart);
	hostApp = new VST3HostApp(VST3Backend::Windows);
	if (!hilo_ui::start(tick)) {
		return false;
	}
	struct obs_source_info info = {};
	info.id = "sp_vst3";
	info.type = OBS_SOURCE_TYPE_FILTER;
	info.output_flags = OBS_SOURCE_AUDIO;
	info.get_name = name;
	info.create = create;
	info.destroy = destroy;
	info.filter_audio = filterAudio;
	obs_register_source(&info);
	return true;
}

void obs_module_unload(void)
{
	hilo_ui::stop();
}
