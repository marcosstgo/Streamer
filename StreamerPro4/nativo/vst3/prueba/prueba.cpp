// Prueba del módulo VST3 dentro de libobs, sin la app: los mismos pasos que daría Streamer Pro.
//   prueba-vst3.exe <carpeta obs> <carpeta salida>
// El hilo principal es MTA y sin mensajes de Windows, como el del motor de la app.
#include <obs-module.h>
#include <media-io/audio-io.h>
#include <util/platform.h>

#include <windows.h>
#include <objbase.h>
#include <psapi.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdarg>
#include <cstdio>
#include <string>
#include <thread>
#include <vector>

static int failures = 0;
static FILE *logFile = nullptr;
static std::atomic<int> threadComplaints{0};

static void say(const char *f, ...)
{
	va_list a;
	va_start(a, f);
	vprintf(f, a);
	va_end(a);
	printf("\n");
	fflush(stdout);
}
#define CHECK(ok, ...) do { const bool k_ = (ok); printf(k_ ? "ok     " : "FALLA  "); say(__VA_ARGS__); if (!k_) ++failures; } while (0)

static void onLog(int level, const char *f, va_list a, void *)
{
	char s[4096];
	vsnprintf(s, sizeof s, f, a);
	if (logFile) {
		fprintf(logFile, "%d %s\n", level, s);
		fflush(logFile);
	}
}

// ---- una fuente que solo produce un tono ----
static const char *toneName(void *) { return "tono"; }
static void *toneCreate(obs_data_t *, obs_source_t *s) { return s; }
static void toneDestroy(void *) {}

struct Meter {
	std::atomic<double> rms{0};
	std::atomic<uint64_t> packets{0}, frames{0};
	std::atomic<bool> bad{false};
};
static void onAudio(void *p, obs_source_t *, const struct audio_data *d, bool)
{
	auto *m = static_cast<Meter *>(p);
	const auto *x = reinterpret_cast<const float *>(d->data[0]);
	double sum = 0;
	for (uint32_t i = 0; i < d->frames; ++i) {
		if (!std::isfinite(x[i])) m->bad = true;
		sum += double(x[i]) * x[i];
	}
	m->rms = std::sqrt(sum / std::max(1u, d->frames));
	m->frames += d->frames;
	++m->packets;
}

static std::atomic<bool> feeding{true};
static std::atomic<double> worstMs{0}, totalMs{0};
static std::atomic<uint64_t> blocks{0};
static void feed(obs_source_t *src)
{
	std::vector<float> l(480), r(480);
	double ph = 0;
	uint64_t ts = os_gettime_ns();
	while (feeding) {
		for (int i = 0; i < 480; ++i) {
			l[i] = r[i] = float(0.5 * std::sin(ph));
			ph += 2 * 3.14159265358979 * 440 / 48000;
		}
		struct obs_source_audio a = {};
		a.data[0] = reinterpret_cast<uint8_t *>(l.data());
		a.data[1] = reinterpret_cast<uint8_t *>(r.data());
		a.frames = 480;
		a.speakers = SPEAKERS_STEREO;
		a.format = AUDIO_FORMAT_FLOAT_PLANAR;
		a.samples_per_sec = 48000;
		a.timestamp = ts;
		const auto t = std::chrono::steady_clock::now();
		obs_source_output_audio(src, &a);
		const double ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count();
		totalMs = totalMs + ms;
		if (ms > worstMs) worstMs = ms;
		++blocks;
		ts += 10000000;
		const int64_t ahead = int64_t(ts) - int64_t(os_gettime_ns());
		if (ahead > 0) std::this_thread::sleep_for(std::chrono::nanoseconds(ahead));
	}
}

static void sleepMs(int ms) { std::this_thread::sleep_for(std::chrono::milliseconds(ms)); }
template<class F> static bool until(int ms, F f)
{
	for (int t = 0; t < ms; t += 20) {
		if (f()) return true;
		sleepMs(20);
	}
	return f();
}

struct Item { std::string name, id; };
static std::vector<Item> effects(obs_source_t *filter)
{
	std::vector<Item> v;
	obs_properties_t *p = obs_source_properties(filter);
	obs_property_t *list = obs_properties_get(p, "vst3_plugin");
	for (size_t i = 0; i < obs_property_list_item_count(list); ++i) {
		const char *id = obs_property_list_item_string(list, i);
		if (id && *id) v.push_back({obs_property_list_item_name(list, i), id});
	}
	obs_properties_destroy(p);
	return v;
}
static void pressEditor(obs_source_t *filter)
{
	obs_properties_t *p = obs_source_properties(filter);
	obs_property_button_clicked(obs_properties_get(p, "vst3_open_gui"), filter);
	obs_properties_destroy(p);
}
static bool editorButton(obs_source_t *filter)
{
	obs_properties_t *p = obs_source_properties(filter);
	const bool v = obs_property_visible(obs_properties_get(p, "vst3_open_gui"));
	obs_properties_destroy(p);
	return v;
}
static HWND editor(bool visible)
{
	struct A { bool visible; HWND found; } a{visible, nullptr};
	EnumWindows([](HWND h, LPARAM l) -> BOOL {
		auto *a = reinterpret_cast<A *>(l);
		DWORD pid;
		wchar_t c[64];
		GetWindowThreadProcessId(h, &pid);
		if (pid == GetCurrentProcessId() && GetClassNameW(h, c, 64) && !wcscmp(c, L"StreamerProVst3Ventana") && (!a->visible || IsWindowVisible(h))) {
			a->found = h;
			return FALSE;
		}
		return TRUE;
	}, reinterpret_cast<LPARAM>(&a));
	return a.found;
}
static bool saveBmp(HWND h, const std::string &path)
{
	RECT r;
	GetClientRect(h, &r);
	const int w = r.right, ht = r.bottom;
	if (w <= 0 || ht <= 0) return false;
	HDC wdc = GetDC(h), dc = CreateCompatibleDC(wdc);
	HBITMAP b = CreateCompatibleBitmap(wdc, w, ht);
	HGDIOBJ old = SelectObject(dc, b);
	PrintWindow(h, dc, PW_CLIENTONLY | 2 /*PW_RENDERFULLCONTENT*/);
	BITMAPINFOHEADER bi = {sizeof bi, w, -ht, 1, 32, BI_RGB};
	std::vector<uint32_t> px(size_t(w) * ht);
	GetDIBits(dc, b, 0, ht, px.data(), reinterpret_cast<BITMAPINFO *>(&bi), DIB_RGB_COLORS);
	SelectObject(dc, old);
	DeleteObject(b);
	DeleteDC(dc);
	ReleaseDC(h, wdc);
	BITMAPFILEHEADER fh = {0x4D42, DWORD(sizeof fh + sizeof bi + px.size() * 4), 0, 0, DWORD(sizeof fh + sizeof bi)};
	if (FILE *f = fopen(path.c_str(), "wb")) {
		fwrite(&fh, sizeof fh, 1, f);
		fwrite(&bi, sizeof bi, 1, f);
		fwrite(px.data(), 4, px.size(), f);
		fclose(f);
	}
	return std::any_of(px.begin(), px.end(), [&](uint32_t c) { return (c & 0xFFFFFF) != (px[0] & 0xFFFFFF); });
}
static double memoryMb()
{
	PROCESS_MEMORY_COUNTERS_EX m = {sizeof m};
	GetProcessMemoryInfo(GetCurrentProcess(), reinterpret_cast<PROCESS_MEMORY_COUNTERS *>(&m), sizeof m);
	return m.PrivateUsage / 1048576.0;
}
static void setString(obs_source_t *s, const char *k, const std::string &v)
{
	obs_data_t *d = obs_data_create();
	obs_data_set_string(d, k, v.c_str());
	obs_source_update(s, d);
	obs_data_release(d);
}

int main(int argc, char **argv)
{
	if (argc < 3) return 2;
	const std::string root = argv[1], out = argv[2];
	CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	logFile = fopen((out + "/obs.log").c_str(), "w");
	base_set_log_handler(onLog, nullptr);

	if (!obs_startup("es-ES", (out + "/config").c_str(), nullptr)) { say("obs_startup"); return 2; }
	obs_add_data_path((root + "/data/libobs/").c_str());
	struct obs_audio_info ai = {48000, SPEAKERS_STEREO};
	obs_reset_audio(&ai);

	const auto t0 = std::chrono::steady_clock::now();
	obs_module_t *mod = nullptr;
	const std::string dir = root + "/core/obs-vst3";
	CHECK(obs_open_module(&mod, (dir + "/obs-vst3.dll").c_str(), (dir + "/data").c_str()) == MODULE_SUCCESS, "abre el módulo");
	CHECK(mod && obs_init_module(mod), "arranca el módulo");
	say("       cargarlo tardó %.1f ms", std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count());
	obs_post_load_modules();

	struct obs_source_info tone = {};
	tone.id = "tono";
	tone.type = OBS_SOURCE_TYPE_INPUT;
	tone.output_flags = OBS_SOURCE_AUDIO;
	tone.get_name = toneName;
	tone.create = toneCreate;
	tone.destroy = toneDestroy;
	obs_register_source(&tone);

	obs_source_t *src = obs_source_create("tono", "Tono", nullptr, nullptr);
	Meter meter;
	obs_source_add_audio_capture_callback(src, onAudio, &meter);
	std::thread feeder(feed, src);

	obs_source_t *f = obs_source_create_private("vst3_filter", "Efecto", nullptr);
	CHECK(f != nullptr, "crea el filtro");
	obs_source_filter_add(src, f);
	std::vector<Item> list;
	const auto t1 = std::chrono::steady_clock::now();
	until(60000, [&] { return !(list = effects(f)).empty(); });
	say("       buscar los efectos tardó %.0f ms", std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t1).count());
	for (const auto &e : list) say("       %s  %s", e.id.c_str(), e.name.c_str());
	auto find = [&](const char *n) { for (const auto &e : list) if (e.name.find(n) != std::string::npos) return e.id; return std::string(); };
	const std::string again = find("AGain VST3");
	CHECK(!again.empty(), "encuentra los efectos instalados (%zu)", list.size());
	sleepMs(300);
	const double base = meter.rms;
	CHECK(base > 0.3, "sin efecto escogido el sonido pasa igual (%.3f)", base);

	// ---- volumen a la mitad por el estado guardado: float ganancia, float reducción, int32 apagado ----
	{
		obs_data_t *d = obs_data_create();
		obs_data_set_string(d, "vst3_plugin", again.c_str());
		obs_data_set_string(d, "vst3_state", "0000003f0000000000000000"); // 0.5
		obs_source_t *g = obs_source_create_private("vst3_filter", "Mitad", d);
		obs_data_release(d);
		obs_source_filter_add(src, g);
		CHECK(until(3000, [&] { return std::fabs(meter.rms - base / 2) < base * 0.1; }), "el efecto cambia el sonido y recuerda su ajuste (%.3f)", meter.rms.load());
		obs_data_t *saved = obs_save_source(g);
		obs_data_t *set = obs_data_get_obj(saved, "settings");
		CHECK(std::string(obs_data_get_string(set, "vst3_state")).rfind("0000003f", 0) == 0, "guarda el ajuste (%s)", obs_data_get_string(set, "vst3_state"));
		obs_data_release(set);
		obs_data_release(saved);
		obs_source_filter_remove(src, g);
		obs_source_release(g);
		CHECK(until(3000, [&] { return std::fabs(meter.rms - base) < base * 0.1; }), "al quitarlo el sonido vuelve (%.3f)", meter.rms.load());
	}

	// ---- cada efecto: se pone, abre su ventana, se fotografía y se cierra ----
	int n = 0;
	for (const auto &e : list) {
		setString(f, "vst3_plugin", e.id);
		sleepMs(150);
		const uint64_t before = meter.packets;
		CHECK(until(2000, [&] { return meter.packets > before + 5; }), "[%s] sigue saliendo sonido (%.3f)", e.name.c_str(), meter.rms.load());
		if (!editorButton(f)) { say("       [%s] no tiene ventana", e.name.c_str()); continue; }
		pressEditor(f);
		HWND h = nullptr;
		CHECK(until(8000, [&] { return (h = editor(true)) != nullptr; }), "[%s] abre su ventana", e.name.c_str());
		if (!h) continue;
		sleepMs(500);
		const bool drawn = saveBmp(h, out + "/ventana-" + std::to_string(++n) + ".bmp");
		RECT r;
		GetClientRect(h, &r);
		CHECK(drawn, "[%s] dibuja (%ldx%ld, ventana-%d)", e.name.c_str(), r.right, r.bottom, n);
		PostMessageW(h, WM_CLOSE, 0, 0); // la X
		CHECK(until(2000, [&] { return !editor(true); }), "[%s] la X la cierra", e.name.c_str());
	}
	CHECK(!meter.bad, "ningún efecto sacó sonido dañado");

	// ---- aguante, con el sonido corriendo ----
	setString(f, "vst3_plugin", again);
	bool opened = true, closed = true;
	for (int i = 0; i < 25; ++i) {
		pressEditor(f);
		opened &= until(3000, [&] { return editor(true) != nullptr; });
		pressEditor(f);
		closed &= until(3000, [&] { return editor(true) == nullptr; });
	}
	CHECK(opened && closed, "abrir y cerrar la ventana 25 veces");

	auto cycle = [&](int times) {
		for (int i = 0; i < times; ++i) {
			obs_data_t *d = obs_data_create();
			obs_data_set_string(d, "vst3_plugin", list[size_t(i) % list.size()].id.c_str());
			obs_source_t *g = obs_source_create_private("vst3_filter", "Ciclo", d);
			obs_data_release(d);
			obs_source_filter_add(src, g);
			if (editorButton(g)) pressEditor(g);
			sleepMs(20);
			obs_source_filter_remove(src, g);
			obs_source_release(g);
		}
		until(5000, [&] { return editor(false) == editor(true) || !editor(true); });
		sleepMs(1000);
	};
	cycle(40);
	const double mem1 = memoryMb();
	DWORD h1 = 0, h2 = 0;
	GetProcessHandleCount(GetCurrentProcess(), &h1);
	cycle(80);
	const double mem2 = memoryMb();
	GetProcessHandleCount(GetCurrentProcess(), &h2);
	CHECK(mem2 - mem1 < 25, "poner y quitar efectos 120 veces con la ventana abierta: memoria %.0f -> %.0f MB", mem1, mem2);
	CHECK(int(h2) - int(h1) < 60, "recursos de Windows %lu -> %lu", h1, h2);
	const uint64_t before = meter.packets;
	CHECK(until(2000, [&] { return meter.packets > before + 20; }), "el sonido sigue después de eso");
	say("       cada 10 ms de sonido: %.3f ms de promedio, %.2f ms el peor", totalMs / std::max<uint64_t>(1, blocks), worstMs.load());

	// ---- apagar todo con una ventana abierta ----
	pressEditor(f);
	until(3000, [&] { return editor(true) != nullptr; });
	feeding = false;
	feeder.join();
	obs_source_remove_audio_capture_callback(src, onAudio, &meter);
	obs_source_release(f);
	obs_source_release(src);
	const auto t2 = std::chrono::steady_clock::now();
	obs_shutdown();
	CHECK(std::chrono::duration<double>(std::chrono::steady_clock::now() - t2).count() < 5, "se apaga con una ventana abierta (%.0f ms)", std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t2).count());
	CHECK(bnum_allocs() == 0, "libobs no dejó memoria sin soltar (%ld)", bnum_allocs());
	say(failures ? "RESULTADO: %d fallas" : "RESULTADO: todo bien", failures);
	fclose(logFile);
	return failures ? 1 : 0;
}
