# Baja FFmpeg (builds de gyan.dev, "essentials") y, si se pide, MediaMTX (release oficial) para las pruebas de integración.
# Deja STREAMER_FFMPEG_DIR y STREAMER_MEDIAMTX en $env:GITHUB_ENV.
param([switch]$MediaMtx)
$ErrorActionPreference = 'Stop'
$tmp = $env:RUNNER_TEMP

function Retry([scriptblock]$Block, [int]$Times = 4) {
    for ($i = 1; $i -le $Times; $i++) {
        try { & $Block; return $true } catch { Write-Host "Intento $i falló: $($_.Exception.Message)"; Start-Sleep -Seconds (5 * $i) }
    }
    return $false
}

# FFmpeg: primero el espejo de gyan.dev en GitHub (GyanD/codexffmpeg), después gyan.dev directo
$zip = "$tmp\ffmpeg.zip"
$ok = Retry {
    Remove-Item "$tmp\ffzip" -Recurse -Force -ErrorAction SilentlyContinue
    gh release download -R GyanD/codexffmpeg -p "*essentials_build.zip" -D "$tmp\ffzip"
    if ($LASTEXITCODE -ne 0) { throw "gh release download devolvió $LASTEXITCODE" }
    Move-Item (Get-ChildItem "$tmp\ffzip" -Filter *.zip | Select-Object -First 1).FullName $zip -Force
}
if (-not $ok) {
    $ok = Retry { Invoke-WebRequest -Uri "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip" -OutFile $zip }
}
if (-not $ok) { throw "No se pudo bajar FFmpeg" }
Expand-Archive $zip -DestinationPath "$tmp\ffmpeg" -Force
$bin = (Get-ChildItem "$tmp\ffmpeg" -Recurse -Filter ffmpeg.exe | Select-Object -First 1).DirectoryName
& "$bin\ffmpeg.exe" -hide_banner -version | Select-Object -First 1
"STREAMER_FFMPEG_DIR=$bin" | Out-File -FilePath $env:GITHUB_ENV -Append -Encoding utf8

if ($MediaMtx) {
    $ok = Retry {
        Remove-Item "$tmp\mtxzip" -Recurse -Force -ErrorAction SilentlyContinue
        gh release download -R bluenviron/mediamtx -p "*windows_amd64.zip" -D "$tmp\mtxzip"
        if ($LASTEXITCODE -ne 0) { throw "gh release download devolvió $LASTEXITCODE" }
    }
    if (-not $ok) { throw "No se pudo bajar MediaMTX" }
    $mz = Get-ChildItem "$tmp\mtxzip" -Filter *.zip | Select-Object -First 1
    Write-Host "MediaMTX: $($mz.Name)"
    Expand-Archive $mz.FullName -DestinationPath "$tmp\mediamtx" -Force
    "STREAMER_MEDIAMTX=$tmp\mediamtx\mediamtx.exe" | Out-File -FilePath $env:GITHUB_ENV -Append -Encoding utf8
}
