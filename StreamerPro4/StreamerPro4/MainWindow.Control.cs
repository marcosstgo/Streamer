using StreamerPro4.Services;

namespace StreamerPro4;

/// <summary>
/// Control local (Stream Deck y otras botoneras; Services/RemoteControl, docs/stream-deck.md). Apagado de fábrica.
/// Aquí vive el SALIR EN VIVO que comparten el botón de la app y la botonera, para que los dos pasen por lo mismo.
/// </summary>
public partial class MainWindow
{
    RemoteControl? _remote;

    /// <summary>Para el autotest.</summary>
    public RemoteControl? Remote => _remote;

    void InitRemote()
    {
        _remote = new RemoteControl(this, _vm);
        _vm.SettingsApplied += () => _ = ApplyRemoteAsync();
    }

    public async Task ApplyRemoteAsync()
    {
        if (_remote == null || _closingDone) return;
        try { await _remote.ApplyAsync(); }
        catch (Exception ex) { AppLog.Error("Control local: no se pudo aplicar", ex); }
    }

    async Task DisposeRemoteAsync()
    {
        var r = _remote;
        _remote = null;
        if (r == null) return;
        try { await r.DisposeAsync(); }
        catch (Exception ex) { AppLog.Error("Control local: al cerrar", ex); }
    }

    /// <summary>
    /// SALIR EN VIVO con las revisiones del botón: primero la sugerencia de la prueba de conexión (una vez al día si nunca
    /// se probó; si se abre la prueba, no se sale) y luego StudioViewModel.StartLiveAsync con todas las suyas.
    /// null = se abrió la prueba de conexión; false = no salió (el motivo queda en el aviso); true = conectando.
    /// </summary>
    internal async Task<bool?> StartLiveCheckedAsync(bool fromRemote = false)
    {
        if (SuggestConnectionTest(bringToFront: fromRemote)) return null;
        return await _vm.StartLiveAsync();
    }
}
