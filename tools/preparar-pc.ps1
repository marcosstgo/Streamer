# Streamer Pro - prepara una PC con Windows para trabajar y probar la app.
# Uso (PowerShell):
#   irm https://raw.githubusercontent.com/marcosstgo/Streamer/master/tools/preparar-pc.ps1 | iex
#
# Hace, sin borrar nada:
#   1. Crea C:\Streamer Pro\
#   2. Instala Git y el SDK de .NET 8 con winget si faltan
#   3. Clona (o actualiza) el repo en C:\Streamer Pro\Streamer
#   4. Compila la app y la deja en C:\Streamer Pro\app\Streamer Pro.exe
#   5. Crea "ABRIR CON CLAUDE.bat" (sesion de Claude Code con Remote Control llamada "Streamer Pro")
#      y "PROBAR STREAMER PRO.bat" (abre la app compilada)

$ErrorActionPreference = 'Stop'
$Base = 'C:\Streamer Pro'
$Repo = Join-Path $Base 'Streamer'
$App  = Join-Path $Base 'app'

function Paso($t) { Write-Host "`n== $t" -ForegroundColor Cyan }
function Hay($cmd) { [bool](Get-Command $cmd -ErrorAction SilentlyContinue) }
function RefrescarPath {
  $env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')
}

Paso "Carpeta $Base"
New-Item -ItemType Directory -Force -Path $Base, $App | Out-Null

Paso 'Git'
if (-not (Hay git)) {
  winget install --id Git.Git -e --silent --accept-package-agreements --accept-source-agreements
  RefrescarPath
}
git --version

Paso 'SDK de .NET 8'
$tieneSdk8 = (Hay dotnet) -and ((dotnet --list-sdks 2>$null) -match '^8\.')
if (-not $tieneSdk8) {
  winget install --id Microsoft.DotNet.SDK.8 -e --silent --accept-package-agreements --accept-source-agreements
  RefrescarPath
}
dotnet --list-sdks

Paso 'Codigo'
if (Test-Path (Join-Path $Repo '.git')) {
  git -C $Repo pull --ff-only
} else {
  git clone https://github.com/marcosstgo/Streamer.git $Repo
}
git -C $Repo log -1 --oneline

Paso 'Compilar (puede tardar 1-2 minutos la primera vez)'
# Mismo perfil que el release (Release-win-x64.pubxml), pero dejando el .exe en C:\Streamer Pro\app
dotnet publish (Join-Path $Repo 'Streamer\Streamer.csproj') -p:PublishProfile='Properties\PublishProfiles\Release-win-x64.pubxml' -p:PublishDir="$App\"
if ($LASTEXITCODE -ne 0) { throw 'La compilacion fallo. Copia el error de arriba.' }
Get-ChildItem $App -Filter *.exe | Format-Table Name, Length, LastWriteTime

Paso 'Accesos directos'
$bat1 = @"
@echo off
title Streamer Pro - Claude
cd /d "$Repo"
git pull --ff-only
claude --continue --remote-control "Streamer Pro"
if errorlevel 1 claude --remote-control "Streamer Pro"
pause
"@
Set-Content -Path (Join-Path $Base 'ABRIR CON CLAUDE.bat') -Value $bat1 -Encoding ASCII

$bat2 = @"
@echo off
cd /d "$App"
start "" "Streamer Pro.exe"
"@
Set-Content -Path (Join-Path $Base 'PROBAR STREAMER PRO.bat') -Value $bat2 -Encoding ASCII

Paso 'Listo'
Write-Host "Carpeta:   $Base"
Write-Host "App:       $App\Streamer Pro.exe"
Write-Host "Claude:    doble clic en '$Base\ABRIR CON CLAUDE.bat'"
if (-not (Hay claude)) { Write-Host 'Aviso: no encontre "claude" en esta terminal. Instala Claude Code antes de usar el .bat.' -ForegroundColor Yellow }
if (-not $env:CI) { explorer.exe $Base }
