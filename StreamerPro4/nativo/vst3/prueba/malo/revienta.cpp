// Se cierra de golpe al preguntarle qué trae: la lista de efectos tiene que salir igual sin él. No se reparte.
extern "C" __declspec(dllexport) bool InitDll()
{
	return true;
}
extern "C" __declspec(dllexport) void *GetPluginFactory()
{
	*static_cast<volatile int *>(nullptr) = 1;
	return nullptr;
}
