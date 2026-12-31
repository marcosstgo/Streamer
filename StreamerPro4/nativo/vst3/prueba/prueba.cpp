// Prueba del módulo VST3 dentro de libobs, sin la app: los mismos pasos que daría Streamer Pro.
//   prueba-vst3.exe <carpeta obs> <carpeta salida> <archivo.vst3>…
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
	std::atomic<double> peak{0};
};
static void onAudio(void *p, obs_source_t *, const struct audio_data *d, bool)
{
	auto *m = static_cast<Meter *>(p);
	const auto *x = reinterpret_cast<const float *>(d->data[0]);
	double sum = 0;
	for (uint32_t i = 0; i < d->frames; ++i) {
		if (!std::isfinite(x[i])) m->bad = true;
		if (std::fabs(x[i]) > m->peak) m->peak = std::fabs(x[i]);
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

struct Item { std::string name, id, path; };
static std::wstring wide(const std::string &s)
{
	std::wstring w(MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, nullptr, 0), 0);
	MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, w.data(), int(w.size()));
	w.resize(w.size() - 1);
	return w;
}
// Lo que hará la app: un proceso por archivo, con tiempo límite. Falso = el archivo no sirve.
static bool scan(const std::wstring &exe, const std::string &path, std::vector<Item> &list)
{
	SECURITY_ATTRIBUTES sa = {sizeof sa, nullptr, TRUE};
	HANDLE rd, wr;
	CreatePipe(&rd, &wr, &sa, 0);
	SetHandleInformation(rd, HANDLE_FLAG_INHERIT, 0);
	STARTUPINFOW si = {sizeof si};
	si.dwFlags = STARTF_USESTDHANDLES;
	si.hStdOutput = wr;
	si.hStdError = GetStdHandle(STD_ERROR_HANDLE);
	PROCESS_INFORMATION pi;
	std::wstring cmd = L"\"" + exe + L"\" \"" + wide(path) + L"\"";
	if (!CreateProcessW(nullptr, cmd.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) return false;
	CloseHandle(wr);
	std::thread limit([&] { if (WaitForSingleObject(pi.hProcess, 20000) != WAIT_OBJECT_0) TerminateProcess(pi.hProcess, 1); });
	std::string out;
	char b[4096];
	for (DWORD n; ReadFile(rd, b, sizeof b, &n, nullptr) && n;) out.append(b, n);
	limit.join();
	CloseHandle(rd);
	CloseHandle(pi.hProcess);
	CloseHandle(pi.hThread);
	if (out.size() < 4 || out.compare(out.size() - 4, 4, "FIN\n")) return false;
	for (size_t at = 0, e; (e = out.find('\n', at)) != std::string::npos; at = e + 1) {
		const std::string l = out.substr(at, e - at);
		const size_t a = l.find('\t'), c = l.find('\t', a + 1), d = l.find('\t', c + 1);
		if (d != std::string::npos) list.push_back({l.substr(c + 1, d - c - 1), l.substr(a + 1, c - a - 1), path});
	}
	return true;
}
static obs_source_t *effect(const Item &e, const char *state = "")
{
	obs_data_t *d = obs_data_create();
	obs_data_set_string(d, "id", e.id.c_str());
	obs_data_set_string(d, "ruta", e.path.c_str());
	obs_data_set_string(d, "titulo", "Prueba");
	obs_data_set_string(d, "ajustes", state);
	obs_source_t *s = obs_source_create_private("sp_vst3", "Efecto", d);
	obs_data_release(d);
	return s;
}
struct Live { long long status, window, latency, blocks, bad, load, version; };
static Live readLive(obs_source_t *f)
{
	calldata_t cd = {};
	proc_handler_call(obs_source_get_proc_handler(f), "leer", &cd);
	const Live v = {calldata_int(&cd, "estado"), calldata_int(&cd, "ventana"), calldata_int(&cd, "latencia"), calldata_int(&cd, "pedazos"),
			calldata_int(&cd, "fallas"), calldata_int(&cd, "uso"), calldata_int(&cd, "version")};
	calldata_free(&cd);
	return v;
}
static void openEditor(obs_source_t *f, bool open)
{
	calldata_t cd = {};
	calldata_set_bool(&cd, "abrir", open);
	proc_handler_call(obs_source_get_proc_handler(f), "ventana", &cd);
	calldata_free(&cd);
}
static std::string savedState(obs_source_t *f)
{
	calldata_t cd = {};
	proc_handler_call(obs_source_get_proc_handler(f), "guardado", &cd);
	const char *s = calldata_string(&cd, "ajustes");
	std::string r = s ? s : "";
	calldata_free(&cd);
	return r;
}
static bool captureNow(obs_source_t *f, int ms)
{
	calldata_t cd = {};
	calldata_set_int(&cd, "ms", ms);
	proc_handler_call(obs_source_get_proc_handler(f), "capturar", &cd);
	const bool ok = calldata_bool(&cd, "listo");
	calldata_free(&cd);
	return ok;
}
static double msSince(std::chrono::steady_clock::time_point t) { return std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t).count(); }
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
int main(int argc, char **argv)
{
	if (argc < 3) return 2;
	const std::string root = argv[1], out = argv[2];
	CoInitializeEx(nullptr, COINIT_MULTITHREADED);
	SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
	logFile = fopen((out + "/obs.log").c_str(), "w");
	base_set_log_handler(onLog, nullptr);

	// Lo que libobs deja sin soltar él solo, sin nada nuestro cargado.
	struct obs_audio_info ai = {48000, SPEAKERS_STEREO};
	if (!obs_startup("es-ES", (out + "/config").c_str(), nullptr)) { say("obs_startup"); return 2; }
	obs_add_data_path((root + "/data/libobs/").c_str());
	obs_reset_audio(&ai);
	obs_shutdown();
	obs_remove_data_path((root + "/data/libobs/").c_str());
	const long own = bnum_allocs();

	if (!obs_startup("es-ES", (out + "/config").c_str(), nullptr)) { say("obs_startup"); return 2; }
	obs_add_data_path((root + "/data/libobs/").c_str());
	obs_reset_audio(&ai);

	const auto t0 = std::chrono::steady_clock::now();
	obs_module_t *mod = nullptr;
	const std::string dir = root + "/core/sp-vst3";
	CHECK(obs_open_module(&mod, (dir + "/sp-vst3.dll").c_str(), (dir + "/data").c_str()) == MODULE_SUCCESS, "abre el módulo");
	CHECK(mod && obs_init_module(mod), "arranca el módulo");
	say("       cargarlo tardó %.1f ms", msSince(t0));
	obs_post_load_modules();

	// ---- la lista: un proceso por archivo ----
	std::vector<Item> list, bad;
	int broken = 0;
	for (int i = 3; i < argc; ++i) {
		const auto t = std::chrono::steady_clock::now();
		const size_t before = list.size();
		const bool ok = scan(wide(root + "/core/sp-vst3/sp-vst3-lista.exe"), argv[i], list);
		broken += !ok;
		say("       %4.0f ms  %s  %s", msSince(t), ok ? "bien" : "NO SIRVE", argv[i]);
		for (size_t k = before; k < list.size(); ++k) say("                %s  %s", list[k].id.c_str(), list[k].name.c_str());
	}
	CHECK(broken == 1, "un efecto que revienta no daña la lista (%d malos)", broken);
	for (size_t i = 0; i < list.size();) {
		if (list[i].name.rfind("Malo ", 0) == 0) { bad.push_back(list[i]); list.erase(list.begin() + i); } else ++i;
	}
	auto find = [](const std::vector<Item> &v, const char *n) { for (const auto &e : v) if (e.name.find(n) != std::string::npos) return e; return Item(); };
	const Item again = find(list, "AGain VST3");
	CHECK(!again.id.empty() && bad.size() == 5, "encuentra los efectos (%zu y %zu malos)", list.size(), bad.size());
	if (again.id.empty() || bad.size() != 5) return 1;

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
	sleepMs(300);
	const double base = meter.rms;
	CHECK(base > 0.3, "el sonido sale (%.3f)", base);
	auto level = [&](double want, int ms) { return until(ms, [&] { return std::fabs(meter.rms - want) < base * 0.1; }); };
	auto drop = [&](obs_source_t *f) { obs_source_filter_remove(src, f); obs_source_release(f); };

	// ---- el ajuste guardado: float ganancia, float reducción, int32 apagado ----
	{
		obs_source_t *f = effect(again, "0000003f0000000000000000"); // 0.5
		obs_source_filter_add(src, f);
		CHECK(level(base / 2, 3000), "el efecto cambia el sonido y recuerda su ajuste (%.3f)", meter.rms.load());
		CHECK(captureNow(f, 2000) && savedState(f).rfind("0000003f", 0) == 0, "guarda el ajuste (%s)", savedState(f).c_str());
		drop(f);
		CHECK(level(base, 3000), "al quitarlo el sonido vuelve (%.3f)", meter.rms.load());
	}

	// ---- cada efecto: se pone, abre su ventana, se fotografía y se cierra ----
	int n = 0;
	for (const auto &e : list) {
		obs_source_t *f = effect(e);
		obs_source_filter_add(src, f);
		const char *who = e.name.c_str();
		until(20000, [&] { return readLive(f).status != 0; });
		sleepMs(1000);
		Live v = readLive(f);
		if (e.name == "Panner") { // solo acepta un canal: OBS tampoco lo carga
			CHECK(v.status == 2 && level(base, 500), "[%s] no acepta estéreo: se dice y el sonido sigue", who);
			drop(f);
			continue;
		}
		CHECK(v.status == 1 && v.blocks > 20 && !v.bad, "[%s] funciona (estado %lld, %lld pedazos, %lld fallas, usa %.1f %%, tarda %lld muestras, nivel %.3f)", who, v.status, v.blocks, v.bad, v.load / 10.0, v.latency, meter.rms.load());
		openEditor(f, true);
		until(10000, [&] { return readLive(f).window != 0; });
		if (readLive(f).window < 0) say("       [%s] no tiene ventana", who);
		HWND h = editor(true);
		if (h) {
			sleepMs(900);
			const bool drawn = saveBmp(h, out + "/ventana-" + std::to_string(++n) + ".bmp");
			RECT r;
			GetClientRect(h, &r);
			CHECK(drawn, "[%s] dibuja (%ldx%ld, ventana-%d)", who, r.right, r.bottom, n);
			PostMessageW(h, WM_CLOSE, 0, 0); // la X
			CHECK(until(2000, [&] { return !editor(true) && readLive(f).window == 0; }), "[%s] la X la cierra y se sabe", who);
		} else CHECK(readLive(f).window < 0, "[%s] dijo que abrió pero no hay ventana", who);
		drop(f);
		CHECK(until(5000, [&] { return !editor(false); }), "[%s] al quitarlo se va su ventana", who);
	}
	CHECK(!meter.bad && meter.peak < 20, "ningún efecto sacó sonido dañado (lo más fuerte, %.1f)", meter.peak.load());

	// ---- los que se portan mal ----
	{
		auto t = std::chrono::steady_clock::now();
		obs_source_t *slow = effect(find(bad, "SlowLoad"));
		obs_source_filter_add(src, slow);
		const double created = msSince(t);
		t = std::chrono::steady_clock::now();
		openEditor(slow, true);
		captureNow(slow, 200);
		drop(slow);
		CHECK(created < 100 && msSince(t) < 500, "uno que tarda 4 s en cargar no hace esperar a nadie (%.0f y %.0f ms)", created, msSince(t));
		CHECK(level(base, 500), "y el sonido sigue (%.3f)", meter.rms.load());

		obs_source_t *f = effect(find(bad, "Nan"));
		obs_source_filter_add(src, f);
		CHECK(until(10000, [&] { return readLive(f).status == 4; }), "uno que daña el sonido se apaga solo (%lld fallas)", readLive(f).bad);
		CHECK(!meter.bad && level(base, 500), "y el sonido sale limpio (%.3f)", meter.rms.load());
		drop(f);

		f = effect(find(bad, "Latency"));
		obs_source_filter_add(src, f);
		CHECK(until(5000, [&] { return readLive(f).latency == 480; }) && level(base / 2, 1000), "uno que se reinicia desde el hilo del sonido sigue bien (%lld)", readLive(f).latency);
		drop(f);

		f = effect(find(bad, "Fails"));
		obs_source_filter_add(src, f);
		CHECK(until(5000, [&] { return readLive(f).status == 2; }) && level(base, 500), "uno que no carga se dice y el sonido sigue");
		drop(f);

		f = effect(find(bad, "SlowAudio"));
		obs_source_filter_add(src, f);
		CHECK(until(10000, [&] { return readLive(f).status == 3; }), "uno demasiado lento se apaga solo (usa %.0f %%)", readLive(f).load / 10.0);
		drop(f);
	}

	// ---- aguante, con el sonido corriendo ----
	totalMs = 0;
	worstMs = 0;
	blocks = 0;
	obs_source_t *f = effect(again);
	obs_source_filter_add(src, f);
	until(5000, [&] { return readLive(f).status == 1; });
	bool opened = true, closed = true;
	for (int i = 0; i < 25; ++i) {
		openEditor(f, true);
		opened &= until(3000, [&] { return editor(true) != nullptr; });
		openEditor(f, false);
		closed &= until(3000, [&] { return !editor(true); });
	}
	CHECK(opened && closed, "abrir y cerrar la ventana 25 veces");
	drop(f);

	auto cycle = [&](int times) {
		for (int i = 0; i < times; ++i) {
			obs_source_t *g = effect(list[size_t(i) % list.size()]);
			obs_source_filter_add(src, g);
			if (i % 3) until(2000, [&] { return readLive(g).status != 0; }); // y otras veces se quita a medio cargar
			openEditor(g, true);
			sleepMs(20);
			drop(g);
		}
		CHECK(until(10000, [&] { return !editor(false); }), "no queda ninguna ventana");
		sleepMs(1000);
	};
	const int round = int(list.size()) * 3;
	cycle(round);
	const double mem1 = memoryMb();
	DWORD h1 = 0, h2 = 0;
	GetProcessHandleCount(GetCurrentProcess(), &h1);
	cycle(round);
	cycle(round);
	const double mem2 = memoryMb();
	GetProcessHandleCount(GetCurrentProcess(), &h2);
	CHECK(mem2 - mem1 < 25, "poner y quitar %d veces con la ventana abierta: memoria %.0f -> %.0f MB", round * 3, mem1, mem2);
	CHECK(int(h2) - int(h1) < 60, "recursos de Windows %lu -> %lu", h1, h2);
	const uint64_t before = meter.packets;
	CHECK(until(2000, [&] { return meter.packets > before + 20; }) && level(base, 1000), "el sonido sigue después de eso (%.3f)", meter.rms.load());
	say("       cada 10 ms de sonido: %.3f ms de promedio, %.2f ms el peor", totalMs / std::max<uint64_t>(1, blocks), worstMs.load());

	// ---- apagar todo con una ventana abierta ----
	f = effect(again);
	obs_source_filter_add(src, f);
	openEditor(f, true);
	until(5000, [&] { return editor(true) != nullptr; });
	feeding = false;
	feeder.join();
	obs_source_remove_audio_capture_callback(src, onAudio, &meter);
	obs_source_release(f);
	obs_source_release(src);
	const auto t2 = std::chrono::steady_clock::now();
	obs_shutdown();
	CHECK(msSince(t2) < 5000 && !editor(false), "se apaga con una ventana abierta (%.0f ms)", msSince(t2));
	obs_remove_data_path((root + "/data/libobs/").c_str()); // libobs no la suelta solo
	CHECK(bnum_allocs() <= own, "no quedó memoria sin soltar (%ld; libobs solo deja %ld)", bnum_allocs(), own);
	say(failures ? "RESULTADO: %d fallas" : "RESULTADO: todo bien", failures);
	fclose(logFile);
	return failures ? 1 : 0;
}
