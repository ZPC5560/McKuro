param(
    [string]$Flutter = 'flutter',
    [string]$Stage = 'C:\Temp\McKuroCompanionBuild'
)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$stagePath = [IO.Path]::GetFullPath($Stage)
if ($stagePath -match '[^\x00-\x7F]' -or $stagePath.TrimEnd('\') -eq [IO.Path]::GetPathRoot($stagePath).TrimEnd('\')) {
    throw 'Stage must be a dedicated ASCII directory, not a drive root.'
}
New-Item -ItemType Directory -Path $stagePath -Force | Out-Null
# Native Dart AOT on Windows cannot reliably read non-ASCII source paths.
& robocopy $source $stagePath /E /XD build .dart_tool .gradle .idea /XF '*.iml' local.properties /NFL /NDL /NJH /NJS /NP
if ($LASTEXITCODE -ge 8) { throw "Staging failed: robocopy exit $LASTEXITCODE" }
Push-Location $stagePath
try {
    & $Flutter pub get
    if ($LASTEXITCODE -ne 0) { throw 'Flutter dependencies failed' }
    & $Flutter build apk --release
    if ($LASTEXITCODE -ne 0) { throw 'APK build failed' }
    $destination = Join-Path $source 'build\app\outputs\flutter-apk'
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $stagePath 'build\app\outputs\flutter-apk\app-release.apk') -Destination $destination -Force
    Write-Output "APK: $(Join-Path $destination 'app-release.apk')"
} finally {
    Pop-Location
}
