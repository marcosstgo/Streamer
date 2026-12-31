// SPDX-License-Identifier: GPL-2.0-or-later
#include "HiloUi.h"

#include <windows.h>
#include <ole2.h>

#include <condition_variable>
#include <deque>
#include <memory>
#include <mutex>
#include <thread>

#include <util/base.h>

namespace {
constexpr UINT kWake = WM_APP + 1;

std::thread worker;
DWORD workerId = 0;
HWND wakeWindow = nullptr;
std::mutex mutex;
std::condition_variable ready;
std::deque<std::function<void()>> queue;
bool started = false;
bool closing = false;

void drain()
{
	for (;;) {
		std::function<void()> f;
		{
			std::lock_guard<std::mutex> lock(mutex);
			if (queue.empty()) {
				return;
			}
			f = std::move(queue.front());
			queue.pop_front();
		}
		f();
	}
}

// La cola se despierta con un mensaje a una ventana (no al hilo): así también corre mientras un efecto tiene abierto su
// propio menú o cuadro de diálogo, que lee los mensajes por su cuenta.
LRESULT CALLBACK wakeProc(HWND hwnd, UINT msg, WPARAM w, LPARAM l)
{
	if (msg == kWake) {
		drain();
		return 0;
	}
	return DefWindowProcW(hwnd, msg, w, l);
}

void loop()
{
	const HRESULT ole = OleInitialize(nullptr);

	WNDCLASSW wc = {};
	wc.lpfnWndProc = wakeProc;
	wc.hInstance = GetModuleHandleW(nullptr);
	wc.lpszClassName = L"StreamerProVst3Hilo";
	RegisterClassW(&wc);
	HWND hwnd = CreateWindowExW(0, wc.lpszClassName, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, wc.hInstance, nullptr);
	{
		std::lock_guard<std::mutex> lock(mutex);
		workerId = GetCurrentThreadId();
		wakeWindow = hwnd;
		started = true;
	}
	ready.notify_all();

	MSG msg;
	while (hwnd && GetMessageW(&msg, nullptr, 0, 0) > 0) {
		TranslateMessage(&msg);
		DispatchMessageW(&msg);
	}
	drain();

	if (hwnd) {
		DestroyWindow(hwnd);
	}
	UnregisterClassW(wc.lpszClassName, wc.hInstance);
	if (SUCCEEDED(ole)) {
		OleUninitialize();
	}
}
} // namespace

bool hilo_ui::start()
{
	worker = std::thread(loop);
	std::unique_lock<std::mutex> lock(mutex);
	ready.wait(lock, [] { return started; });
	if (wakeWindow) {
		return true;
	}
	lock.unlock();
	worker.join();
	blog(LOG_ERROR, "[VST3] no se pudo crear el hilo de las ventanas");
	return false;
}

void hilo_ui::stop()
{
	if (!worker.joinable()) {
		return;
	}
	post([] { PostQuitMessage(0); });
	{
		std::lock_guard<std::mutex> lock(mutex);
		closing = true;
	}
	worker.join();
	wakeWindow = nullptr;
	workerId = 0;
	started = closing = false;
}

void hilo_ui::post(std::function<void()> f)
{
	std::lock_guard<std::mutex> lock(mutex);
	if (closing || !wakeWindow) {
		blog(LOG_WARNING, "[VST3] tarea descartada: el hilo de las ventanas ya cerró");
		return;
	}
	queue.push_back(std::move(f));
	PostMessageW(wakeWindow, kWake, 0, 0);
}

void hilo_ui::run(const std::function<void()> &f)
{
	if (GetCurrentThreadId() == workerId) {
		f();
		return;
	}

	struct Wait {
		std::mutex m;
		std::condition_variable cv;
		bool done = false;
	};
	auto wait = std::make_shared<Wait>();
	// Si la tarea se descarta, la guarda también avisa: quien espera nunca se queda trancado.
	struct Notify {
		std::shared_ptr<Wait> wait;
		~Notify()
		{
			{
				std::lock_guard<std::mutex> lock(wait->m);
				wait->done = true;
			}
			wait->cv.notify_all();
		}
	};
	{
		auto notify = std::make_shared<Notify>();
		notify->wait = wait;
		post([notify, &f] { f(); });
	}
	std::unique_lock<std::mutex> lock(wait->m);
	wait->cv.wait(lock, [&] { return wait->done; });
}
