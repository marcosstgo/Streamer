using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>Los efectos VST3 de un canal del mezclador: prender, ajustar, quitar, agregar los de la PC o instalar los recomendados.</summary>
public partial class VstWindow : Window
{
    public sealed record Row(string Name, string Detail, string Action, VstPlugin? Plugin, VstOffer? Offer);

    readonly StudioViewModel _vm;
    readonly AudioChannelVM _channel;
    readonly CancellationTokenSource _closed = new(); // al cerrar la ventana no queda nada trabajando
    bool _busy;
    public IReadOnlyList<Row> Rows { get; private set; } = Array.Empty<Row>();

    public VstWindow(StudioViewModel vm, AudioChannelVM channel)
    {
        InitializeComponent();
        _vm = vm; _channel = channel;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Canal.Text = channel.Name;
        Puestos.ItemsSource = channel.Effects;
        channel.Effects.CollectionChanged += Changed;
        Closed += (_, _) => { _closed.Cancel(); channel.Effects.CollectionChanged -= Changed; };
        Changed(null, null);
        Loaded += async (_, _) => await ScanAsync();
    }

    void Changed(object? s, EventArgs? e) => Ninguno.Visibility = _channel.Effects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public async Task ScanAsync(bool again = false)
    {
        if (_busy) return;
        Busy(L.T("s.vst.buscando"));
        try
        {
            var (plugins, bad) = await _vm.Vst.ScanAsync(again, _closed.Token);
            string add = L.T("s.agregar"), install = L.T("s.vst.instalar");
            Rows = VstLibrary.Offers.Select(o => plugins.FirstOrDefault(p => p.Id == o.PluginId) is { } p
                    ? new Row(p.Name, L.T(o.TextKey), add, p, null)
                    : new Row(o.Name, L.T(o.TextKey) + " " + L.T("s.vst.gratis"), install, null, o))
                .Concat(plugins.Where(p => VstLibrary.Offers.All(o => o.PluginId != p.Id)).Select(p => new Row(p.Name, p.Vendor.Length > 0 ? p.Vendor : p.Kinds, add, p, null)))
                .ToList();
            Disponibles.ItemsSource = Rows;
            Estado.Text = bad > 0 ? L.F("s.vst.malos", bad) : "";
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception ex) { AppLog.Error("VST3: al buscar", ex); Estado.Text = ex.Message; }
        finally { Done(); }
    }

    /// <summary>Agrega el de esa fila; si es un recomendado que no está, primero lo instala.</summary>
    public async Task AddAsync(Row row)
    {
        if (_busy) return;
        var plugin = row.Plugin;
        if (plugin == null && row.Offer is { } offer)
        {
            Busy(L.F("s.vst.instalando", offer.Name));
            try { await _vm.Vst.InstallAsync(offer, _closed.Token); }
            catch (OperationCanceledException) when (_closed.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                AppLog.Error($"VST3: al instalar «{offer.Name}»", ex);
                Estado.Text = L.F("s.vst.noinstalo", offer.Name);
                return;
            }
            finally { Done(); }
            await ScanAsync(again: true);
            if (_closed.IsCancellationRequested) return;
            plugin = Rows.FirstOrDefault(r => r.Plugin?.Id == offer.PluginId)?.Plugin;
            if (plugin == null) { Estado.Text = L.F("s.vst.noinstalo", offer.Name); return; }
        }
        if (plugin != null) _vm.AddVst(_channel, plugin);
    }

    void Busy(string text) { _busy = true; Estado.Text = text; Disponibles.IsEnabled = BotonBuscar.IsEnabled = false; }
    void Done() { _busy = false; Disponibles.IsEnabled = BotonBuscar.IsEnabled = true; }

    async void Agregar_Click(object s, RoutedEventArgs e) { if ((s as FrameworkElement)?.DataContext is Row r) await AddAsync(r); }
    async void Buscar_Click(object s, RoutedEventArgs e) => await ScanAsync(again: true);
    void Ajustar_Click(object s, RoutedEventArgs e) { if ((s as FrameworkElement)?.DataContext is VstVM vm) _vm.OpenVst(vm); }
    void Quitar_Click(object s, RoutedEventArgs e) { if ((s as FrameworkElement)?.DataContext is VstVM vm) _vm.RemoveVst(vm); }
    void Cerrar_Click(object s, RoutedEventArgs e) => Close();
}
