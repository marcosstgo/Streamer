# Mide cuánto pesa el subconjunto de OBS que Streamer Pro tendría que distribuir
# (libobs + D3D11 + FFmpeg + módulos de captura, audio, codificadores y RTMP; sin interfaz Qt, sin navegador, sin .pdb).
param([Parameter(Mandatory)] [string] $Obs, [string] $Destino)

$bin = Join-Path $Obs 'bin\64bit'
$excluirBin = '^(Qt6.*|obs64\.exe|obs-frontend-api\.dll|obs-scripting\.dll|lua51\.dll|libobs-opengl\.dll)$'
$binFiles = Get-ChildItem $bin -File | Where-Object { $_.Extension -ne '.pdb' -and $_.Name -notmatch $excluirBin -and $_.Name -notlike 'ObsProto*' }
$modulos = 'image-source','obs-ffmpeg','obs-filters','obs-x264','obs-nvenc','obs-qsv11','obs-outputs','rtmp-services','win-capture','win-wasapi','win-dshow'
$modFiles = foreach ($m in $modulos) {
  Get-ChildItem (Join-Path $Obs "core\$m") -Recurse -File | Where-Object { $_.Extension -ne '.pdb' -and $_.FullName -notmatch '\\locale\\(?!en-US|es-ES)' }
}
$dataFiles = Get-ChildItem (Join-Path $Obs 'data\libobs') -Recurse -File

$tot = 0
foreach ($g in @(@{n='bin\64bit (libobs, D3D11, FFmpeg, x264, etc.)'; f=$binFiles}, @{n='core\<módulos> (11 módulos)'; f=$modFiles}, @{n='data\libobs (shaders)'; f=$dataFiles})) {
  $s = ($g.f | Measure-Object Length -Sum).Sum
  $tot += $s
  Write-Host ("{0,-48} {1,8:N1} MB  ({2} archivos)" -f $g.n, ($s/1MB), $g.f.Count)
}
Write-Host ("{0,-48} {1,8:N1} MB" -f 'TOTAL mínimo sin comprimir', ($tot/1MB))
Write-Host "Archivos más grandes:"
($binFiles + $modFiles) | Sort-Object Length -Descending | Select-Object -First 8 | ForEach-Object { Write-Host ("  {0,8:N1} MB  {1}" -f ($_.Length/1MB), $_.Name) }

# Copiar solo eso a otra carpeta con la misma estructura (así el prototipo corre desde lo mínimo).
if ($Destino) {
  foreach ($f in ($binFiles + $modFiles + $dataFiles)) {
    $rel = $f.FullName.Substring($Obs.TrimEnd('\').Length + 1)
    $dst = Join-Path $Destino $rel
    New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
    Copy-Item $f.FullName $dst
  }
  Write-Host "Copiado lo mínimo a $Destino"
}
