# Compila el módulo VST3 para Streamer Pro. Necesita Visual Studio (C++), CMake y git: corre en GitHub, no en la PC de Marcos.
#   -Obs     carpeta con bin\64bit\obs.dll de la versión que usa la app
#   -Salida  donde quedan sp-vst3.dll, sp-vst3-lista.exe y, en prueba\, lo que solo sirve para probar
param([Parameter(Mandatory)][string]$Obs, [Parameter(Mandatory)][string]$Salida, [string]$Trabajo = "$PSScriptRoot\_trabajo")
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Fijos por commit: lo que se compila hoy es lo mismo que se compilará mañana.
$ObsModulo = '0bf4d39a7dbcb5929cb941fa29d3129d19c37e9e' # OBS 33.1.0: plugins/obs-vst3
$ObsLibobs = 'd4ec27c7db571599ba8057c918a327d4350b4da4' # OBS 33.0.3: encabezados de libobs
$Sdk       = '9fad9770f2ae8542ab1a548a68c1ad1ac690abe0' # VST3 SDK 3.8.0 (MIT), el mismo que usa OBS

function Get-Commit($url, $commit, $dir, [string[]]$paths) {
    if (Test-Path "$dir\.git") { return }
    git init -q $dir
    git -C $dir config core.autocrlf false
    git -C $dir config core.eol lf # OBS marca sus archivos como texto: sin esto salen con saltos de Windows y el parche no entra
    git -C $dir remote add origin $url
    if ($paths) { git -C $dir sparse-checkout set --no-cone @paths }
    git -C $dir fetch -q --depth 1 --filter=blob:none origin $commit
    git -C $dir checkout -q FETCH_HEAD
}

New-Item -ItemType Directory -Force $Trabajo, $Salida | Out-Null
$url = 'https://github.com/obsproject/obs-studio.git'
Get-Commit $url $ObsModulo "$Trabajo\modulo" '/plugins/obs-vst3/'
Get-Commit $url $ObsLibobs "$Trabajo\libobs" '/libobs/'
Get-Commit 'https://github.com/steinbergmedia/vst3sdk.git' $Sdk "$Trabajo\sdk"
git -C "$Trabajo\sdk" submodule update -q --init --depth 1

git -C "$Trabajo\modulo" checkout -q -- .
git -C "$Trabajo\modulo" apply --whitespace=nowarn "$PSScriptRoot\sin-qt.patch"
# Los nuestros los reemplazan; se quitan para que nadie encuentre los de OBS.
Remove-Item "$Trabajo\modulo\plugins\obs-vst3\VST3EditorWindow.*", "$Trabajo\modulo\plugins\obs-vst3\obs-vst3.*"

"#pragma once`n#define OBS_DATA_PATH `"`"`n#define OBS_PLUGIN_PATH `"`"`n#define OBS_PLUGIN_DESTINATION `"`"`n#define OBS_RELEASE_CANDIDATE 0`n#define OBS_BETA 0" |
    Set-Content "$Trabajo\libobs\libobs\obsconfig.h"

# obs.lib sale de la misma obs.dll que se reparte: si falta una función, se sabe al compilar.
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
$bin = (Get-ChildItem "$vs\VC\Tools\MSVC\*\bin\Hostx64\x64\dumpbin.exe" | Select-Object -Last 1).DirectoryName
$names = & "$bin\dumpbin.exe" /nologo /exports "$Obs\bin\64bit\obs.dll" | ForEach-Object { if ($_ -match '^\s+\d+\s+[0-9A-F]+\s+[0-9A-F]{8}\s+(\S+)') { $Matches[1] } }
if ($names.Count -lt 500) { throw "obs.dll: solo $($names.Count) funciones" }
@('LIBRARY obs.dll', 'EXPORTS') + $names | Set-Content "$Trabajo\obs.def" -Encoding ascii
& "$bin\lib.exe" /nologo /machine:x64 "/def:$Trabajo\obs.def" "/out:$Trabajo\obs.lib" | Out-Null

cmake -S $PSScriptRoot -B "$Trabajo\b" -A x64 "-DOBS_VST3_DIR=$($Trabajo.Replace('\','/'))/modulo/plugins/obs-vst3" "-DLIBOBS_DIR=$($Trabajo.Replace('\','/'))/libobs/libobs" "-DOBS_LIB=$($Trabajo.Replace('\','/'))/obs.lib" "-DVST3_SDK_DIR=$($Trabajo.Replace('\','/'))/sdk"
cmake --build "$Trabajo\b" --config Release --parallel
New-Item -ItemType Directory -Force "$Salida\prueba" | Out-Null
Copy-Item "$Trabajo\b\Release\sp-vst3.dll", "$Trabajo\b\Release\sp-vst3-lista.exe" $Salida
Copy-Item "$Trabajo\b\Release\prueba-vst3.exe", "$Trabajo\b\Release\malo.vst3", "$Trabajo\b\Release\revienta.vst3" "$Salida\prueba"
Get-ChildItem $Salida -Recurse -File | ForEach-Object { '{0,8:N0} KB  {1}' -f ($_.Length / 1KB), $_.FullName }
