// Streamer Pro: la ventana del efecto, con Win32 en vez de Qt. Misma interfaz que VST3EditorWindow de OBS 33.1.0.
// SPDX-License-Identifier: GPL-2.0-or-later
#pragma once
#include <pluginterfaces/gui/iplugview.h>

#include <windows.h>

#include <memory>
#include <string>

class VST3EditorWindow {
public:
	VST3EditorWindow(Steinberg::IPlugView *view, const std::string &title);
	~VST3EditorWindow();

	VST3EditorWindow(const VST3EditorWindow &) = delete;
	VST3EditorWindow &operator=(const VST3EditorWindow &) = delete;

	bool create(int width, int height);
	void show();
	void close();
	// La X la esconde, no la destruye: así guarda su tamaño y su sitio.
	bool getClosedState() const { return wasClosed_; }
	HWND handle() const { return hwnd_; }

private:
	class PlugFrameImpl;

	static LRESULT CALLBACK proc(HWND hwnd, UINT msg, WPARAM w, LPARAM l);
	LRESULT handle(UINT msg, WPARAM w, LPARAM l);
	Steinberg::tresult resizeFromPlugin(const Steinberg::ViewRect &rect);
	void setClientSize(int width, int height);
	SIZE frameSize() const;
	void constrain(WPARAM edge, RECT &r) const;
	bool updateScale();
	void tellSize();
	void center();

	Steinberg::IPlugView *view_;
	std::string title_;
	std::unique_ptr<PlugFrameImpl> frame_;
	HWND hwnd_ = nullptr;
	HWND container_ = nullptr;
	bool resizable_ = false;
	bool attached_ = false;
	bool wasClosed_ = false;
	bool resizingFromPlugin_ = false;
	bool changingDpi_ = false;
	float scale_ = 0;
};
