# Abre la app compilada y guarda capturas de la ventana (para revisar la apariencia sin una PC física).
# Uso en CI: pwsh tools/captura.ps1 -Exe "ruta\Streamer Pro.exe" -Salida capturas
param([string]$Exe, [string]$Salida = 'capturas', [string[]]$Temas = @('Corillo','Pro','Arc'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);
  public struct RECT { public int L,T,R,B; }
}
"@
New-Item -ItemType Directory -Force $Salida | Out-Null
foreach ($t in $Temas) {
  # El tema se guarda en %APPDATA%\CorilloStreamer\prefs.json; se escribe antes de abrir la app.
  $pf = Join-Path $env:APPDATA 'CorilloStreamer\prefs.json'
  New-Item -ItemType Directory -Force (Split-Path $pf) | Out-Null
  $j = if (Test-Path $pf) { Get-Content $pf -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
  $j | Add-Member -Force -NotePropertyName Theme -NotePropertyValue $t
  $j | ConvertTo-Json | Set-Content $pf -Encoding UTF8
  $p = Start-Process -FilePath $Exe -PassThru
  $h = [IntPtr]::Zero
  for ($i=0; $i -lt 60 -and $h -eq [IntPtr]::Zero; $i++) { Start-Sleep 1; $p.Refresh(); $h = $p.MainWindowHandle }
  Start-Sleep 6
  # Cierra diálogos de primera vez (FFmpeg) si aparecen
  Get-Process | Where-Object { $_.Id -ne $p.Id -and $_.MainWindowTitle -match 'FFmpeg' } | ForEach-Object { $_.CloseMainWindow() | Out-Null }
  [W]::MoveWindow($h, 0, 0, 1280, 1000, $true) | Out-Null
  [W]::SetForegroundWindow($h) | Out-Null
  Start-Sleep 2
  $r = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($r.R-$r.L), ($r.B-$r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
  $bmp.Save((Join-Path $Salida "app-$t.png")); $g.Dispose(); $bmp.Dispose()
  # pantalla completa también, por si hay ventanas emergentes
  $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $b2 = New-Object System.Drawing.Bitmap $s.Width, $s.Height; $g2 = [System.Drawing.Graphics]::FromImage($b2)
  $g2.CopyFromScreen(0,0,0,0,$b2.Size); $b2.Save((Join-Path $Salida "pantalla-$t.png")); $g2.Dispose(); $b2.Dispose()
  Stop-Process -Id $p.Id -Force
  Start-Sleep 2
}
Get-ChildItem $Salida
