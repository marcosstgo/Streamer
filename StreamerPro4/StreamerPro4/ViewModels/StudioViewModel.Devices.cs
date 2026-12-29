using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Que se entienda qué aparato de audio se usa, y el aviso de que la voz puede salir dos veces.</summary>
public partial class StudioViewModel
{
    /// <summary>OBS abrió un aparato de audio (al empezar, o porque cambió el predeterminado de Windows); null = lo perdió.</summary>
    void NoteOpenedDevice(string? device, string source)
    {
        foreach (var ch in _channels.Values)
            if (ch.IsGlobal && SourceFactory.InternalName(ch.Config) == source) ch.OpenedDevice = device;
    }

    AudioChannelVM? _voiceMix, _voiceMic;
    AudioChannelVM[] _voiceWatched = Array.Empty<AudioChannelVM>(); // los del mezclador, mientras el aviso esté pendiente

    /// <summary>
    /// «Tu voz puede salir dos veces»: hay una mezcla completa (Sonar, Wave Link) y un micrófono aparte. Sale solo al
    /// agregar uno de los dos; no se puede saber si la mezcla de verdad trae la voz, así que no se cambia nada solo.
    /// </summary>
    public bool VoiceTwiceVisible => _voiceMix is { Muted: false } && _voiceMic is { Muted: false };
    public string VoiceTwiceText => _voiceMic == null ? "" : L.F("s.voz.doble", _voiceMix!.Name, _voiceMic.Name);
    public string VoiceTwiceButton => _voiceMic == null ? "" : L.F("s.voz.doble.boton", _voiceMic.Name);

    void CheckVoiceTwice(SourceConfig added)
    {
        if (AudioDefaults.VoiceTwice(Collection.Audio, added) is not { } v) return;
        if (_channels.TryGetValue(v.Mix.Id, out var mix) && _channels.TryGetValue(v.Mic.Id, out var mic)) SetVoiceNotice(mix, mic);
    }

    void SetVoiceNotice(AudioChannelVM? mix, AudioChannelVM? mic)
    {
        foreach (var old in _voiceWatched) old.PropertyChanged -= VoiceChannelChanged;
        _voiceWatched = mic == null ? Array.Empty<AudioChannelVM>() : _channels.Values.ToArray();
        foreach (var now in _voiceWatched) now.PropertyChanged += VoiceChannelChanged;
        (_voiceMix, _voiceMic) = (mix, mic);
        Raise(nameof(VoiceTwiceVisible)); Raise(nameof(VoiceTwiceText)); Raise(nameof(VoiceTwiceButton));
    }

    /// <summary>
    /// Silenciado (aviso, mezclador o Stream Deck): el aviso se esconde, o pasa a otro micrófono que siga abierto. Si se
    /// vuelve a abrir, regresa; solo la X (o quitar la fuente) lo olvida, para no molestar a quien ya lo vio.
    /// </summary>
    void VoiceChannelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AudioChannelVM.Muted)) return;
        if (!VoiceTwiceVisible) // ¿queda otra pareja abierta?
            foreach (var mix in Collection.Audio.Where(AudioDefaults.IsFullMix).ToList())
            {
                CheckVoiceTwice(mix);
                if (VoiceTwiceVisible) break;
            }
        Raise(nameof(VoiceTwiceVisible));
    }

    public void CloseVoiceNotice() => SetVoiceNotice(null, null);

    /// <summary>«Silenciar «Micrófono»» del aviso.</summary>
    public void MuteMicFromNotice()
    {
        if (_voiceMic is { } mic) mic.Muted = true; // VoiceChannelChanged esconde el aviso o pasa al otro micrófono
    }
}
