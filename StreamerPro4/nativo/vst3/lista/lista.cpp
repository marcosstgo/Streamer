// Dice qué efectos trae un archivo .vst3. La app lo corre una vez por archivo: si uno se tranca o se cierra de golpe, los
// demás salen igual en la lista.
//   sp-vst3-lista.exe <archivo.vst3>
// Una línea por efecto (separado por tabuladores) y «FIN»; sin FIN, la app da el archivo por malo.
// SPDX-License-Identifier: GPL-2.0-or-later
#include <pluginterfaces/vst/ivstaudioprocessor.h>
#include <public.sdk/source/vst/hosting/module.h>

#include <windows.h>
#include <ole2.h>

#include <cstdio>
#include <cstdlib>
#include <string>

static std::string clean(std::string s)
{
	for (char &c : s) {
		if (static_cast<unsigned char>(c) < 32) {
			c = ' ';
		}
	}
	return s;
}

int wmain(int argc, wchar_t **argv)
{
	SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
	// Como el buscador de OBS: las DLL solo salen de Windows y de la carpeta de este programa.
	SetSearchPathMode(BASE_SEARCH_PATH_ENABLE_SAFE_SEARCHMODE | BASE_SEARCH_PATH_PERMANENT);
	SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
	SetDllDirectoryW(L"");
	_set_abort_behavior(0, _WRITE_ABORT_MSG | _CALL_REPORTFAULT);
	if (argc != 2) {
		return 2;
	}
	(void)OleInitialize(nullptr);
	const int n = WideCharToMultiByte(CP_UTF8, 0, argv[1], -1, nullptr, 0, nullptr, nullptr);
	std::string path(n, '\0');
	WideCharToMultiByte(CP_UTF8, 0, argv[1], -1, path.data(), n, nullptr, nullptr);
	path.resize(n - 1);

	std::string error, out;
	const auto module = VST3::Hosting::Module::create(path, error);
	if (!module) {
		fprintf(stderr, "%s\n", error.c_str());
		return 3;
	}
	for (const auto &c : module->getFactory().classInfos()) {
		if (c.category() != kVstAudioEffectClass) {
			continue;
		}
		const std::string kinds = c.subCategoriesString();
		if (kinds.find("Instrument") != std::string::npos) {
			continue; // no procesa sonido, lo toca
		}
		out += "EFECTO\t" + c.ID().toString() + "\t" + clean(c.name()) + "\t" + clean(c.vendor()) + "\t" + clean(kinds) + "\n";
	}
	out += "FIN\n";
	DWORD written;
	WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), out.data(), static_cast<DWORD>(out.size()), &written, nullptr);
	TerminateProcess(GetCurrentProcess(), 0); // sin dejar que el efecto se tranque al salir
}
