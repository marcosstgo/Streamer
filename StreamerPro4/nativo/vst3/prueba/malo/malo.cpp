// Efectos que se portan mal a propósito, para probar que la app los aguanta. No se reparten.
#include <public.sdk/source/main/pluginfactory.h>
#include <public.sdk/source/vst/vstsinglecomponenteffect.h>
#include <pluginterfaces/vst/ivstaudioprocessor.h>
#include <pluginterfaces/vst/vstspeaker.h>

#include <windows.h>

#include <cmath>
#include <limits>

using namespace Steinberg;
using namespace Steinberg::Vst;

enum Kind { SlowLoad, Nan, Latency, SlowAudio, Fails };

template<Kind K> class Bad : public SingleComponentEffect {
public:
	static FUnknown *create(void *) { return static_cast<IAudioProcessor *>(new Bad); }

	tresult PLUGIN_API initialize(FUnknown *context) override
	{
		if (K == Fails) {
			return kResultFalse;
		}
		if (K == SlowLoad) {
			Sleep(4000);
		}
		const tresult r = SingleComponentEffect::initialize(context);
		addAudioInput(STR16("Entrada"), SpeakerArr::kStereo);
		addAudioOutput(STR16("Salida"), SpeakerArr::kStereo);
		return r;
	}
	uint32 PLUGIN_API getLatencySamples() override { return latency_; }
	tresult PLUGIN_API process(ProcessData &d) override
	{
		for (int32 c = 0; c < 2 && d.numSamples > 0; ++c) {
			for (int32 i = 0; i < d.numSamples; ++i) {
				d.outputs[0].channelBuffers32[c][i] =
					K == Nan ? std::numeric_limits<float>::quiet_NaN() : d.inputs[0].channelBuffers32[c][i] * 0.5f;
			}
		}
		if (K == SlowAudio) {
			Sleep(40);
		}
		// Prohibido por las reglas de VST3, pero pasa: avisar desde el hilo del sonido.
		if (K == Latency && ++blocks_ == 50) {
			latency_ = 480;
			componentHandler->restartComponent(kLatencyChanged);
		}
		return kResultOk;
	}

private:
	uint32 latency_ = 0;
	int blocks_ = 0;
};

#define MALO(kind, a) \
	DEF_CLASS2(INLINE_UID(0x4D414C4F, 0x53505634, 0x50525545, a), PClassInfo::kManyInstances, kVstAudioEffectClass, "Malo " #kind, 0, "Fx", "1.0.0", \
		   kVstVersionString, Bad<kind>::create)

BEGIN_FACTORY_DEF("Streamer Pro", "", "")
MALO(SlowLoad, 1)
MALO(Nan, 2)
MALO(Latency, 3)
MALO(SlowAudio, 4)
MALO(Fails, 5)
END_FACTORY

bool InitModule()
{
	return true;
}
bool DeinitModule()
{
	return true;
}
