using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

/// <summary>
/// Cuándo se busca y se ofrece una versión nueva:
/// - al abrir la app, en segundo plano, unos segundos después de que el motor arrancó (nunca frena el arranque);
/// - si está en vivo, no se interrumpe: sale un aviso pequeño en la barra de título y se ofrece al terminar;
/// - «Buscar actualizaciones» en Créditos.
/// Después de buscar no queda nada corriendo.
/// También termina una actualización: avisa al actualizador que esta versión arrancó y borra el respaldo.
/// </summary>
public sealed class UpdateCoordinator
{
    public static UpdateCoordinator? Current { get; private set; }

    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    ReleaseInfo? _pending;
    bool _dialogOpen;
    bool _offerWhenIdle;
    bool _checking;
    bool _lastCheckFailed;

    /// <summary>Hay una versión nueva esperando (para el aviso de la barra de título).</summary>
    public event Action<ReleaseInfo?, bool>? PendingChanged;

    public UpdateCoordinator(MainWindow window, StudioViewModel vm, AppOptions options)
    {
        _window = window; _vm = vm; _o = options;
        Current = this;
        _vm.PropertyChanged += OnStudioChanged;
    }

    /// <summary>Lo llama la ventana principal cuando terminó de arrancar el motor.</summary>
    public async Task OnStartedAsync()
    {
        bool engineOk = _vm.EngineState == EngineState.Ready;

        // 1. Si venimos de una actualización: avisar al actualizador que arrancamos (si no, vuelve atrás).
        if (_o.UpdateStarted != null)
        {
            Updater.MarkAfterUpdate();
            try
            {
                File.WriteAllText(_o.UpdateStarted, $"{Updater.CurrentVersion} motor={_vm.EngineState}");
                AppLog.Info($"Actualización: esta versión ({Updater.CurrentVersion}) arrancó; señal escrita");
            }
            catch (Exception ex) { AppLog.Error("Actualización: no se pudo escribir la señal de arranque", ex); }
            _vm.AddActivity(L.F("s.upd.listo", Updater.CurrentVersion), "ok");
        }
        if (_o.UpdateFailed != null)
        {
            AppLog.Warn($"Actualización: no se pudo ({_o.UpdateFailed}); sigue la versión {Updater.CurrentVersion}");
            _vm.Banner = L.F("s.upd.fallo", _o.UpdateFailed, Updater.CurrentVersion);
        }

        // 2. Limpieza del respaldo y de %TEMP%, sin frenar nada. Si el motor no arrancó, el respaldo se queda
        //    (por si hay que volver a la versión anterior a mano); se borra en el próximo arranque bueno.
        string install = Updater.InstallDir;
        if (_o.AutoTestUpdateDone)
        {
            await Task.Delay(1500);
            await Task.Run(() => Cleanup(install, engineOk));
            await WriteDoneReportAsync(install);
            return;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(_o.UpdateStarted != null ? 3 : 10));
            Cleanup(install, engineOk);
        });

        // 3. Buscar versión nueva (no en la prueba de transmisión).
        if (_o.StudioAutoTest) return;
        if (_o.AutoTestUpdate) { await AutoTestUpdateAsync(); return; }
        await Task.Delay(TimeSpan.FromSeconds(4));
        await CheckAsync(manual: false, owner: null);
    }

    static void Cleanup(string install, bool engineOk)
    {
        if (UpdateSwap.HasBackups(install))
        {
            if (engineOk)
            {
                for (int i = 0; i < 5 && UpdateSwap.HasBackups(install); i++)
                {
                    if (i > 0) Thread.Sleep(1000);
                    UpdateSwap.CleanupBackups(install, AppLog.Info);
                }
            }
            else AppLog.Warn("Actualización: el motor no arrancó; se deja el respaldo de la versión anterior");
        }
        Updater.CleanupWork();
    }

    /// <summary>Busca. En silencio si no hay red (al abrir); con mensaje si lo pidió Marcos.</summary>
    public async Task<string> CheckAsync(bool manual, Window? owner)
    {
        if (_checking) return L.T("s.upd.buscando");
        _checking = true;
        ReleaseInfo? r;
        try
        {
            r = await Task.Run(() => Updater.CheckAsync(_o.UpdateFeed, CancellationToken.None));
        }
        catch (Exception ex)
        {
            AppLog.Info($"Buscar actualizaciones: no se pudo ({ex.GetType().Name}: {ex.Message})");
            _lastCheckFailed = true;
            return L.T("s.upd.nopudo");
        }
        finally { _checking = false; }

        if (r == null)
        {
            AppLog.Info($"Buscar actualizaciones: al día ({Updater.CurrentVersion})");
            return L.F("s.upd.aldia", Updater.CurrentVersion);
        }
        AppLog.Info($"Buscar actualizaciones: hay versión nueva {r.Version} (tengo {Updater.CurrentVersion}){(r.Sha256Url == null ? "; no trae .sha256" : "")}");
        _pending = r;
        Offer(owner);
        return L.F("s.upd.hay.corto", r.Version);
    }

    /// <summary>Muestra el diálogo, o si está en vivo, el aviso pequeño hasta que termine.</summary>
    public void Offer(Window? owner = null)
    {
        if (_pending == null || _dialogOpen) return;
        if (_vm.IsLive || _vm.IsBusy)
        {
            if (!_offerWhenIdle) AppLog.Info("Actualización: en vivo; se ofrece al terminar");
            _offerWhenIdle = true;
            PendingChanged?.Invoke(_pending, true);
            return;
        }
        _offerWhenIdle = false;
        PendingChanged?.Invoke(_pending, false);
        ShowDialog(owner);
    }

    void ShowDialog(Window? owner)
    {
        if (_pending == null) return;
        _dialogOpen = true;
        var release = _pending;
        var dlg = new UpdateWindow(release, _o) { Owner = owner ?? _window };
        if (_o.AutoTestUpdate) dlg.Loaded += async (_, _) => await AutoAcceptAsync(dlg);
        try { dlg.ShowDialog(); }
        finally { _dialogOpen = false; }
        if (_o.AutoTestUpdate)
        {
            _report["version_nueva"] = release.Version;
            _report["resultado"] = dlg.Launched ? "aplicando" : "fallo";
            _report["detalle"] = dlg.FailReason;
            _report["sigue_corriendo"] = _window.IsVisible && _window.IsLoaded;
            _report["respaldos"] = UpdateSwap.HasBackups(Updater.InstallDir);
            WriteReport("actualizacion.json", _report);
            _reported = true;
        }
        if (dlg.Launched)
        {
            _pending = null;
            PendingChanged?.Invoke(null, false);
            CloseForUpdate();
        }
        else if (_o.AutoTestUpdate) Finish();
    }

    void CloseForUpdate()
    {
        // Cierra ordenado (suelta libobs); si algo se tranca, sale igual para que el actualizador siga.
        _ = Task.Delay(TimeSpan.FromSeconds(25)).ContinueWith(_ =>
        {
            AppLog.Warn("Actualización: la app no cerró en 25 s; salgo a la fuerza");
            AppLog.Close();
            Environment.Exit(0);
        });
        foreach (Window w in Application.Current.Windows)
            if (w != _window) try { w.Close(); } catch { }
        _window.Close();
    }

    void OnStudioChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StudioViewModel.LiveState) || !_offerWhenIdle) return;
        if (_vm.LiveState != LiveState.Idle) return;
        // Terminó de transmitir: ofrecer con calma, un momento después.
        _ = _window.Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (_vm.LiveState == LiveState.Idle && _offerWhenIdle) Offer();
        });
    }

    // ================================================================ pruebas sin manos

    readonly Dictionary<string, object?> _report = new();
    bool _reported;

    async Task AutoTestUpdateAsync()
    {
        _report["version_actual"] = Updater.CurrentVersion;
        _report["carpeta"] = Updater.InstallDir;
        _ = Task.Delay(TimeSpan.FromSeconds(240)).ContinueWith(_ =>
        {
            AppLog.Error("Autotest de actualización: se acabó el tiempo");
            Environment.Exit(21);
        });
        string text = await CheckAsync(manual: true, owner: null); // si hay versión nueva, abre el diálogo y lo acepta solo
        _report["buscar"] = text;
        if (_reported) return;
        _report["resultado"] = _lastCheckFailed ? "error-buscar" : "sin-version-nueva";
        WriteReport("actualizacion.json", _report);
        Finish();
    }

    /// <summary>En el autotest el diálogo se acepta solo (después de capturarlo).</summary>
    async Task AutoAcceptAsync(UpdateWindow dlg)
    {
        await Task.Delay(800);
        Directory.CreateDirectory(_o.OutDir);
        AppLog.Info($"Captura actualizacion-dialogo.png: {(Screenshot.Save(dlg, Path.Combine(_o.OutDir, "actualizacion-dialogo.png")) ? "ok" : "falló")}");
        await dlg.StartAsync();
        if (!dlg.Launched)
        {
            AppLog.Info($"Autotest de actualización: no se actualizó ({dlg.FailReason})");
            await Task.Delay(300);
            AppLog.Info($"Captura actualizacion-fallo.png: {(Screenshot.Save(dlg, Path.Combine(_o.OutDir, "actualizacion-fallo.png")) ? "ok" : "falló")}");
            dlg.Close();
        }
    }

    async Task WriteDoneReportAsync(string install)
    {
        var report = new Dictionary<string, object?>
        {
            ["version"] = Updater.CurrentVersion,
            ["exe"] = Environment.ProcessPath,
            ["carpeta"] = install,
            ["motor"] = _vm.EngineState.ToString(),
            ["vino_de_actualizacion"] = _o.UpdateStarted != null,
            ["fallo_actualizacion"] = _o.UpdateFailed,
            ["respaldos_quedan"] = UpdateSwap.HasBackups(install),
            ["manifiesto"] = File.Exists(Path.Combine(install, UpdateSwap.ManifestFile)),
        };
        await Task.Yield();
        WriteReport("actualizacion-nueva.json", report);
        Finish();
    }

    void Finish()
    {
        App.ExitCode = 0;
        _window.Close();
    }

    void WriteReport(string file, Dictionary<string, object?> report)
    {
        try
        {
            Directory.CreateDirectory(_o.OutDir);
            File.WriteAllText(Path.Combine(_o.OutDir, file), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            AppLog.Info($"Autotest de actualización: {file} = {JsonSerializer.Serialize(report)}");
        }
        catch (Exception ex) { AppLog.Error("No se pudo escribir el informe de la actualización", ex); }
    }
}
