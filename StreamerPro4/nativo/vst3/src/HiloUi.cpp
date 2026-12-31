// SPDX-License-Identifier: GPL-2.0-or-later
#include "HiloUi.h"

#include <windows.h>
#include <ole2.h>

#include <atomic>
#include <chrono>
#include <deque>
#include <future>
#include <memory>
#include <mutex>
#include <thread>

#include <util/base.h>

namespace {
struct State {
	std::thread worker;
	HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
	std::mutex mutex;
	std::deque<std::function<void()>> queue;
	std::atomic<int> live{0};
	unsigned long (*tick)() = nullptr;
	bool quit = false; // solo en el hilo
};
// No se borra nunca: el hilo puede seguir vivo mientras la app termina de cerrar.
State &s = *new State;

void drain()
{
	for (;;) {
		std::function<void()> f;
		{
			std::lock_guard<std::mutex> lock(s.mutex);
			if (s.queue.empty()) {
				return;
			}
			f = std::move(s.queue.front());
			s.queue.pop_front();
		}
		f();
	}
}

void loop()
{
	const HRESULT ole = OleInitialize(nullptr);
	for (;;) {
		drain();
		if (s.quit) {
			break;
		}
		MsgWaitForMultipleObjectsEx(1, &s.event, s.tick(), QS_ALLINPUT, MWMO_INPUTAVAILABLE);
		// Pocos por vuelta: un efecto que no para de mandar mensajes no deja sin turno a la cola.
		MSG msg;
		for (int i = 0; i < 32 && PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE); ++i) {
			if (msg.message != WM_QUIT) {
				TranslateMessage(&msg);
				DispatchMessageW(&msg);
			}
		}
	}
	if (SUCCEEDED(ole)) {
		OleUninitialize();
	}
}
} // namespace

bool hilo_ui::start(unsigned long (*tick)())
{
	if (!s.event) {
		return false;
	}
	s.tick = tick;
	try {
		s.worker = std::thread(loop);
	} catch (const std::exception &) {
		return false;
	}
	return true;
}

bool hilo_ui::stop()
{
	if (!s.worker.joinable()) {
		return true;
	}
	auto answer = std::make_shared<std::promise<bool>>();
	auto closed = answer->get_future();
	post([answer] {
		s.quit = s.live == 0;
		answer->set_value(s.quit);
	});
	if (closed.wait_for(std::chrono::seconds(5)) == std::future_status::ready && closed.get()) {
		s.worker.join();
		return true;
	}
	s.worker.detach();
	blog(LOG_WARNING, "[VST3] quedan %d efectos vivos al cerrar", s.live.load());
	return false;
}

void hilo_ui::post(std::function<void()> f)
{
	{
		std::lock_guard<std::mutex> lock(s.mutex);
		s.queue.push_back(std::move(f));
	}
	SetEvent(s.event);
}

void hilo_ui::wake()
{
	SetEvent(s.event);
}

void hilo_ui::retain()
{
	++s.live;
}

void hilo_ui::release()
{
	--s.live;
}
