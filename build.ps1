# Сборка Discord Unblock: zapret (winws) + приложение + установщик Inno Setup.
#   .\build.ps1            — собрать (скачает зависимости, если их ещё нет)
#   .\build.ps1 -Refresh   — перекачать свежий zapret и AmneziaWG
#   .\build.ps1 -NoAwg     — не вкладывать установщик AmneziaWG
param([switch]$Refresh, [switch]$NoAwg)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = $PSScriptRoot
$tp = Join-Path $root 'third_party'
$engine = Join-Path $root 'engine'
New-Item -ItemType Directory -Force $tp | Out-Null

# 1. zapret: winws.exe + WinDivert + fake-пакеты из bol-van/zapret-win-bundle
if ($Refresh -or -not (Test-Path "$engine\winws.exe")) {
    Write-Host '== zapret-win-bundle'
    $zip = Join-Path $tp 'zapret-win-bundle.zip'
    Invoke-WebRequest 'https://github.com/bol-van/zapret-win-bundle/archive/refs/heads/master.zip' -OutFile $zip
    $ex = Join-Path $tp 'zapret-win-bundle'
    if (Test-Path $ex) { Remove-Item -Recurse -Force $ex }
    Expand-Archive $zip $ex
    $src = Get-ChildItem $ex -Recurse -Filter winws.exe | Where-Object { $_.DirectoryName -match 'zapret-winws$' } | Select-Object -First 1
    if (-not $src) { throw 'winws.exe не найден в архиве zapret-win-bundle' }
    $srcDir = $src.DirectoryName
    if (Test-Path $engine) { Remove-Item -Recurse -Force $engine }
    New-Item -ItemType Directory -Force "$engine\files" | Out-Null
    foreach ($f in 'winws.exe', 'cygwin1.dll', 'WinDivert.dll', 'WinDivert64.sys') {
        Copy-Item (Join-Path $srcDir $f) $engine
    }
    # fake-пакеты: полный набор лежит в blockcheck\zapret\files\fake
    $fakeDir = Get-ChildItem $ex -Recurse -Directory -Filter fake | Select-Object -First 1
    if (-not $fakeDir) { throw 'папка files\fake не найдена в архиве' }
    Copy-Item "$($fakeDir.FullName)\*.bin" "$engine\files"
    Copy-Item "$srcDir\files\*.bin" "$engine\files" -Force
    Write-Host "   engine: $((Get-ChildItem $engine -Recurse -File).Count) файлов"
}

# 2. AmneziaWG (необязательно, для режима VPN)
$msi = Join-Path $tp 'amneziawg.msi'
if (-not $NoAwg -and ($Refresh -or -not (Test-Path $msi))) {
    Write-Host '== AmneziaWG'
    $rel = Invoke-RestMethod 'https://api.github.com/repos/amnezia-vpn/amneziawg-windows-client/releases/latest' -Headers @{ 'User-Agent' = 'build-script' }
    $asset = $rel.assets | Where-Object { $_.name -match '\.msi$' -and $_.name -match 'amd64|x64' } | Select-Object -First 1
    if ($asset) {
        Invoke-WebRequest $asset.browser_download_url -OutFile $msi
        Write-Host "   $($asset.name) ($($rel.tag_name))"
    } else { Write-Warning 'MSI AmneziaWG не найден в последнем релизе — установщик соберётся без него' }
}
if ($NoAwg -and (Test-Path $msi)) { Remove-Item $msi }

# 3. Приложение (self-contained, один exe — .NET у друга ставить не нужно)
Write-Host '== dotnet publish'
dotnet publish "$root\src\DiscordUnblock\DiscordUnblock.csproj" -c Release -o "$root\publish" --nologo
if ($LASTEXITCODE) { throw 'dotnet publish failed' }

# 4. Установщик
$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 не найден. Установите: winget install JRSoftware.InnoSetup' }
Write-Host '== Inno Setup'
& $iscc /Q "$root\installer\setup.iss"
if ($LASTEXITCODE) { throw 'ISCC failed' }
Get-ChildItem "$root\out\*.exe" | ForEach-Object { Write-Host "Готово: $($_.FullName)" }
