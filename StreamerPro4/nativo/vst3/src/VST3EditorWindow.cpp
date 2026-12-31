// Streamer Pro: la ventana del efecto, con Win32 en vez de Qt.
// El comportamiento sale de plugins/obs-vst3/VST3EditorWindow.cpp de OBS 33.1.0 (GPL-2.0-or-later).
// SPDX-License-Identifier: GPL-2.0-or-later
#include "VST3EditorWindow.h"

#include <pluginterfaces/gui/iplugviewcontentscalesupport.h>

#include <util/base.h>

#include <algorithm>

using namespace Steinberg;

namespace {
constexpr wchar_t kClass[] = L"StreamerProVst3Ventana";

HMODULE thisModule()
{
	HMODULE module = nullptr;
	GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
			   reinterpret_cast<LPCWSTR>(&thisModule), &module);
	return module;
}

std::wstring toWide(const std::string &s)
{
	const int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
	std::wstring w(static_cast<size_t>(n), L'\0');
	MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), w.data(), n);
	return w;
}
} // namespace

class VST3EditorWindow::PlugFrameImpl : public IPlugFrame {
public:
	explicit PlugFrameImpl(VST3EditorWindow *window) : window_(window) {}

	tresult PLUGIN_API resizeView(IPlugView *view, ViewRect *size) override
	{
		if (!view || view != window_->view_ || !size || size->getWidth() <= 0 || size->getHeight() <= 0) {
			return kInvalidArgument;
		}
		return window_->resizeFromPlugin(*size);
	}
	tresult PLUGIN_API queryInterface(const TUID iid_, void **obj) override
	{
		if (FUnknownPrivate::iidEqual(iid_, FUnknown::iid) || FUnknownPrivate::iidEqual(iid_, IPlugFrame::iid)) {
			*obj = static_cast<IPlugFrame *>(this);
			return kResultOk;
		}
		*obj = nullptr;
		return kNoInterface;
	}
	uint32 PLUGIN_API addRef() override { return 1; }
	uint32 PLUGIN_API release() override { return 1; }

private:
	VST3EditorWindow *window_;
};

VST3EditorWindow::VST3EditorWindow(IPlugView *view, const std::string &title) : view_(view), title_(title)
{
	resizable_ = view_->canResize() == kResultTrue;
}

VST3EditorWindow::~VST3EditorWindow()
{
	if (hwnd_) {
		SetWindowLongPtrW(hwnd_, GWLP_USERDATA, 0);
		DestroyWindow(hwnd_);
	}
}

bool VST3EditorWindow::create(int width, int height)
{
	if (!view_ || attached_ || width <= 0 || height <= 0) {
		return false;
	}

	WNDCLASSEXW wc = {sizeof(wc)};
	wc.lpfnWndProc = proc;
	wc.hInstance = thisModule();
	wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
	wc.hbrBackground = static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH));
	wc.hIcon = LoadIconW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(32512)); // el de la app
	wc.lpszClassName = kClass;
	RegisterClassExW(&wc); // si ya existe, sirve la de antes

	DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN;
	if (resizable_) {
		style |= WS_THICKFRAME; // sin maximizar: daría un tamaño que el efecto no aceptó
	}
	// Sin dueña a propósito: con la ventana de la app de dueña, Windows une los dos hilos y un efecto trancado la trancaría.
	hwnd_ = CreateWindowExW(0, kClass, toWide(title_).c_str(), style, CW_USEDEFAULT, CW_USEDEFAULT, width, height,
				nullptr, nullptr, thisModule(), this);
	if (!hwnd_) {
		blog(LOG_ERROR, "[VST3] no se pudo crear la ventana del efecto (%lu)", GetLastError());
		return false;
	}
	container_ = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS, 0, 0, width,
				     height, hwnd_, nullptr, thisModule(), nullptr);
	if (!container_) {
		return false;
	}

	ViewRect size(0, 0, width, height);
	view_->checkSizeConstraint(&size);
	setClientSize(std::max<int>(1, size.getWidth()), std::max<int>(1, size.getHeight()));

	frame_ = std::make_unique<PlugFrameImpl>(this);
	view_->setFrame(frame_.get());
	if (view_->attached(container_, kPlatformTypeHWND) != kResultOk) {
		view_->setFrame(nullptr);
		frame_.reset();
		blog(LOG_ERROR, "[VST3] el efecto no aceptó la ventana");
		return false;
	}
	attached_ = true;
	tellSize();
	updateScale();
	center();
	return true;
}

// En medio de la pantalla en que está la app; si no cabe, desde la esquina, para que siempre se vea la barra de arriba.
void VST3EditorWindow::center()
{
	MONITORINFO m = {sizeof(m)};
	RECT r;
	HWND front = GetForegroundWindow();
	if (!GetMonitorInfoW(MonitorFromWindow(front ? front : hwnd_, MONITOR_DEFAULTTOPRIMARY), &m) || !GetWindowRect(hwnd_, &r)) {
		return;
	}
	const LONG x = m.rcWork.left + std::max(0L, (m.rcWork.right - m.rcWork.left - (r.right - r.left)) / 2);
	const LONG y = m.rcWork.top + std::max(0L, (m.rcWork.bottom - m.rcWork.top - (r.bottom - r.top)) / 2);
	SetWindowPos(hwnd_, nullptr, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
}

void VST3EditorWindow::show()
{
	if (!attached_) {
		return;
	}
	wasClosed_ = false;
	ShowWindow(hwnd_, IsIconic(hwnd_) ? SW_RESTORE : SW_SHOW);
	SetForegroundWindow(hwnd_);
	if (updateScale()) {
		tellSize();
	}
}

void VST3EditorWindow::close()
{
	ShowWindow(hwnd_, SW_HIDE);
}

SIZE VST3EditorWindow::frameSize() const
{
	RECT r = {0, 0, 0, 0};
	AdjustWindowRectExForDpi(&r, static_cast<DWORD>(GetWindowLongPtrW(hwnd_, GWL_STYLE)), FALSE,
				 static_cast<DWORD>(GetWindowLongPtrW(hwnd_, GWL_EXSTYLE)), GetDpiForWindow(hwnd_));
	return {r.right - r.left, r.bottom - r.top};
}

void VST3EditorWindow::setClientSize(int width, int height)
{
	const SIZE f = frameSize();
	SetWindowPos(hwnd_, nullptr, 0, 0, width + f.cx, height + f.cy, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
}

void VST3EditorWindow::tellSize()
{
	RECT r;
	GetClientRect(hwnd_, &r);
	ViewRect size(0, 0, r.right, r.bottom);
	view_->onSize(&size);
}

tresult VST3EditorWindow::resizeFromPlugin(const ViewRect &rect)
{
	if (resizingFromPlugin_) {
		return kResultFalse;
	}
	RECT now;
	if (GetClientRect(hwnd_, &now) && now.right == rect.getWidth() && now.bottom == rect.getHeight()) {
		return kResultTrue;
	}
	resizingFromPlugin_ = true;
	setClientSize(rect.getWidth(), rect.getHeight());
	tellSize();
	resizingFromPlugin_ = false;
	return kResultTrue;
}

bool VST3EditorWindow::updateScale()
{
	const float scale = static_cast<float>(GetDpiForWindow(hwnd_)) / 96.0f;
	if (scale == scale_) {
		return false;
	}
	scale_ = scale;
	FUnknownPtr<IPlugViewContentScaleSupport> support(view_);
	if (support) {
		support->setContentScaleFactor(scale);
	}
	return true;
}

// Mientras se arrastra un borde: el tamaño que el efecto acepte.
void VST3EditorWindow::constrain(WPARAM edge, RECT &r) const
{
	const SIZE f = frameSize();
	ViewRect size(0, 0, r.right - r.left - f.cx, r.bottom - r.top - f.cy);
	view_->checkSizeConstraint(&size);
	const int width = size.getWidth() + f.cx, height = size.getHeight() + f.cy;
	if (edge == WMSZ_LEFT || edge == WMSZ_TOPLEFT || edge == WMSZ_BOTTOMLEFT) {
		r.left = r.right - width;
	} else {
		r.right = r.left + width;
	}
	if (edge == WMSZ_TOP || edge == WMSZ_TOPLEFT || edge == WMSZ_TOPRIGHT) {
		r.top = r.bottom - height;
	} else {
		r.bottom = r.top + height;
	}
}

LRESULT CALLBACK VST3EditorWindow::proc(HWND hwnd, UINT msg, WPARAM w, LPARAM l)
{
	if (msg == WM_NCCREATE) {
		auto *self = static_cast<VST3EditorWindow *>(reinterpret_cast<CREATESTRUCTW *>(l)->lpCreateParams);
		self->hwnd_ = hwnd;
		SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
	}
	auto *self = reinterpret_cast<VST3EditorWindow *>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
	return self ? self->handle(msg, w, l) : DefWindowProcW(hwnd, msg, w, l);
}

LRESULT VST3EditorWindow::handle(UINT msg, WPARAM w, LPARAM l)
{
	switch (msg) {
	case WM_CLOSE:
		wasClosed_ = true;
		ShowWindow(hwnd_, SW_HIDE);
		return 0;

	case WM_SIZE:
		if (w != SIZE_MINIMIZED && container_) {
			MoveWindow(container_, 0, 0, LOWORD(l), HIWORD(l), TRUE);
			if (attached_ && !resizingFromPlugin_ && !changingDpi_) {
				tellSize();
			}
		}
		return 0;

	case WM_SIZING:
		if (attached_ && resizable_) {
			constrain(w, *reinterpret_cast<RECT *>(l));
			return TRUE;
		}
		break;

	case WM_DPICHANGED: {
		// Primero el tamaño que propone Windows y la escala; al efecto se le dice una vez, ya con las dos (pide otro si quiere).
		const RECT *r = reinterpret_cast<const RECT *>(l);
		changingDpi_ = true;
		SetWindowPos(hwnd_, nullptr, r->left, r->top, r->right - r->left, r->bottom - r->top,
			     SWP_NOZORDER | SWP_NOACTIVATE);
		changingDpi_ = false;
		if (attached_ && updateScale()) {
			tellSize();
		}
		return 0;
	}

	case WM_NCDESTROY: {
		HWND gone = hwnd_;
		SetWindowLongPtrW(gone, GWLP_USERDATA, 0);
		hwnd_ = container_ = nullptr;
		return DefWindowProcW(gone, msg, w, l);
	}

	case WM_SETFOCUS:
		if (HWND child = GetWindow(container_, GW_CHILD)) {
			SetFocus(child);
		}
		return 0;
	}
	return DefWindowProcW(hwnd_, msg, w, l);
}
