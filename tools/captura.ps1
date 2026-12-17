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
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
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
  if ($h -eq [IntPtr]::Zero) {
    Write-Host "La app no abrió ventana (tema $t). HasExited=$($p.HasExited) ExitCode=$(if($p.HasExited){$p.ExitCode})"
    Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=(Get-Date).AddMinutes(-5)} -ErrorAction SilentlyContinue |
      Where-Object { $_.ProviderName -match '.NET Runtime|Application Error' } | Select-Object -First 3 | ForEach-Object { $_.Message }
    Get-ChildItem (Split-Path $Exe) -Filter *.log -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 40 }
    Get-ChildItem (Join-Path $env:APPDATA 'CorilloStreamer') -Filter *.log -Recurse -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Tail 40 }
    throw "Sin ventana"
  }
  Start-Sleep 6
  # Cierra el aviso de primera vez de FFmpeg si aparece
  foreach ($titulo in 'FFmpeg no encontrado','FFmpeg not found') {
    $d = [W]::FindWindow($null, $titulo); if ($d -ne [IntPtr]::Zero) { [W]::PostMessage($d, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null }
  }
  Start-Sleep 2
  [W]::MoveWindow($h, 0, 0, 1280, 1000, $true) | Out-Null
  [W]::SetForegroundWindow($h) | Out-Null
  Start-Sleep 3
  # PrintWindow dibuja la ventana completa aunque no quepa en la pantalla (1024x768 en GitHub)
  $r = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($r.R-$r.L), ($r.B-$r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
  [W]::PrintWindow($h, $hdc, 2) | Out-Null
  $g.ReleaseHdc($hdc); $bmp.Save((Join-Path $Salida "app-$t.png")); $g.Dispose(); $bmp.Dispose()
  # pantalla completa también, por si hay ventanas emergentes
  $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $b2 = New-Object System.Drawing.Bitmap $s.Width, $s.Height; $g2 = [System.Drawing.Graphics]::FromImage($b2)
  $g2.CopyFromScreen(0,0,0,0,$b2.Size); $b2.Save((Join-Path $Salida "pantalla-$t.png")); $g2.Dispose(); $b2.Dispose()
  Stop-Process -Id $p.Id -Force
  Start-Sleep 2
}
Get-ChildItem $Salida
