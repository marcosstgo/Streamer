using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Streamer
{
    public partial class UpdateWindow : Window
    {
        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
        private CancellationTokenSource? _cts;
        private readonly string _newVersion;
        private readonly Streamer.Core.UpdateAsset _asset;

        public UpdateWindow(string newVersion, Streamer.Core.UpdateAsset asset)
        {
            InitializeComponent();
            _newVersion = newVersion;
            _asset = asset;

            var current = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
            CurrentVersionText.Text = $"v{current}";
            NewVersionText.Text = $"v{newVersion}";
        }

        private async void UpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            UpdateBtn.IsEnabled = false;
            CancelBtn.IsEnabled = false;
            _cts = new CancellationTokenSource();

            try
            {
                await DownloadAndApplyAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = Str.G("str_update_cancelled");
                DownloadProgress.Value = 0;
                UpdateBtn.IsEnabled = true;
                CancelBtn.IsEnabled = true;
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Error: {ex.Message}";
                UpdateBtn.IsEnabled = true;
                CancelBtn.IsEnabled = true;
            }
        }

        private async Task DownloadAndApplyAsync(CancellationToken ct)
        {
            // A13: without the published SHA-256 there is no update
            if (string.IsNullOrWhiteSpace(_asset.Sha256Url))
            {
                Fail(Str.G("str_update_no_sha"));
                return;
            }

            // Environment.ProcessPath is reliable for single-file apps
            var currentExe = Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Streamer Pro.exe");
            // Download next to the .exe (same volume, so the final move is a rename)
            var newExe = currentExe + ".new";

            StatusText.Text = Str.G("str_update_connecting");
            string? expectedSha;
            using (var shaReq = new HttpRequestMessage(HttpMethod.Get, _asset.Sha256Url))
            {
                shaReq.Headers.UserAgent.ParseAdd("StreamerPro/updater");
                using var shaResp = await _http.SendAsync(shaReq, ct);
                shaResp.EnsureSuccessStatusCode();
                expectedSha = Streamer.Core.UpdatePackage.ParseSha256(await shaResp.Content.ReadAsStringAsync(ct));
            }
            if (expectedSha == null)
            {
                Fail(Str.G("str_update_no_sha"));
                return;
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, _asset.ExeUrl);
            req.Headers.UserAgent.ParseAdd("StreamerPro/updater");
            using var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? _asset.ExeSize;
            using (var srcStream = await response.Content.ReadAsStreamAsync(ct))
            using (var fileStream = new FileStream(newExe, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                long downloaded = 0;
                int read;

                while ((read = await srcStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;

                    if (total > 0)
                    {
                        var pct = (double)downloaded / total * 100;
                        var mb = downloaded / 1_048_576.0;
                        var totalMb = total / 1_048_576.0;
                        DownloadProgress.Value = Math.Min(pct, 98);
                        StatusText.Text = string.Format(Str.G("str_update_downloading_fmt"), mb, totalMb);
                    }
                }
            }

            // A13: size against assets[].size and SHA-256 against the published .sha256
            var problem = Streamer.Core.UpdatePackage.Verify(newExe, _asset.ExeSize, expectedSha);
            if (problem != null)
            {
                try { File.Delete(newExe); } catch { }
                Logger.LogError($"Update verification failed: {problem}");
                Fail(string.Format(Str.G("str_update_verify_failed_fmt"), problem));
                return;
            }

            // A12: rename the running .exe to .old, move the new one into place, relaunch; .old is deleted on next start
            try
            {
                Streamer.Core.UpdatePackage.Swap(currentExe, newExe);
            }
            catch (Exception ex)
            {
                try { File.Delete(newExe); } catch { }
                Logger.LogError($"Update swap failed: {ex}");
                Fail(string.Format(Str.G("str_update_install_failed_fmt"), ex.Message));
                return;
            }

            DownloadProgress.Value = 100;
            StatusText.Visibility = Visibility.Collapsed;
            SuccessBanner.Visibility = Visibility.Visible;
            await Task.Delay(1500, CancellationToken.None);

            Process.Start(new ProcessStartInfo(currentExe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(currentExe) ?? "" });
            System.Windows.Application.Current.Shutdown();
        }

        private void Fail(string message)
        {
            StatusText.Visibility = Visibility.Visible;
            StatusText.Text = message;
            DownloadProgress.Value = 0;
            UpdateBtn.IsEnabled = false;
            CancelBtn.IsEnabled = true;
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            Close();
        }
    }
}
