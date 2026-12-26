# Скачивает инструменты сборки в .tools (без прав администратора).
# Запуск означает согласие с лицензией Android SDK.
param([switch]$Emulators) # с ключом -Emulators ставит ещё эмуляторы Android 13 и 17
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$root  = Split-Path $PSScriptRoot -Parent
$tools = Join-Path $root '.tools'
$dl    = Join-Path $tools 'downloads'
New-Item -ItemType Directory -Force $dl | Out-Null

function Get-Download($url, $name) {
    $out = Join-Path $dl $name
    if (-not (Test-Path $out)) {
        Write-Output "download $url"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$out.part"
        Move-Item "$out.part" $out
    }
}

function Assert-Sha256($file, $shaFile) {
    $expected = ((Get-Content $shaFile -Raw).Trim() -split '\s+')[0]
    $actual = (Get-FileHash $file -Algorithm SHA256).Hash
    if ($actual -ne $expected) { throw "SHA-256 mismatch: $file" }
    Write-Output "sha256 ok: $(Split-Path $file -Leaf)"
}

# .NET SDK
if (-not (Test-Path "$tools\dotnet\dotnet.exe")) {
    Get-Download 'https://dot.net/v1/dotnet-install.ps1' 'dotnet-install.ps1'
    $sig = Get-AuthenticodeSignature "$dl\dotnet-install.ps1"
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
        throw "dotnet-install.ps1: bad signature ($($sig.Status))"
    }
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$dl\dotnet-install.ps1" -Channel 10.0 -InstallDir "$tools\dotnet" -NoPath
    if ($LASTEXITCODE -ne 0) { throw 'dotnet install failed' }
}

# JDK 17
if (-not (Test-Path "$tools\jdk\bin\javac.exe")) {
    $jdkUrl = 'https://aka.ms/download-jdk/microsoft-jdk-17-windows-x64.zip'
    Get-Download $jdkUrl 'jdk17.zip'
    Get-Download "$jdkUrl.sha256sum.txt" 'jdk17.sha256.txt'
    Assert-Sha256 "$dl\jdk17.zip" "$dl\jdk17.sha256.txt"
    Expand-Archive "$dl\jdk17.zip" "$tools\jdk-tmp" -Force
    Move-Item (Get-ChildItem "$tools\jdk-tmp" -Directory | Select-Object -First 1).FullName "$tools\jdk"
    Remove-Item "$tools\jdk-tmp" -Recurse -Force
}
$env:JAVA_HOME = "$tools\jdk"

# Gradle
if (-not (Test-Path "$tools\gradle-9.6.0\bin\gradle.bat")) {
    $gUrl = 'https://services.gradle.org/distributions/gradle-9.6.0-bin.zip'
    Get-Download $gUrl 'gradle-9.6.0.zip'
    Get-Download "$gUrl.sha256" 'gradle-9.6.0.sha256.txt'
    Assert-Sha256 "$dl\gradle-9.6.0.zip" "$dl\gradle-9.6.0.sha256.txt"
    Expand-Archive "$dl\gradle-9.6.0.zip" $tools -Force
}

# Android SDK
$sdk = "$tools\android-sdk"
if (-not (Test-Path "$sdk\cmdline-tools\latest\bin\sdkmanager.bat")) {
    Get-Download 'https://dl.google.com/android/repository/commandlinetools-win-13114758_latest.zip' 'cmdline-tools.zip'
    Expand-Archive "$dl\cmdline-tools.zip" "$tools\clt-tmp" -Force
    New-Item -ItemType Directory -Force "$sdk\cmdline-tools" | Out-Null
    Move-Item "$tools\clt-tmp\cmdline-tools" "$sdk\cmdline-tools\latest"
    Remove-Item "$tools\clt-tmp" -Recurse -Force
}
$sm = "$sdk\cmdline-tools\latest\bin\sdkmanager.bat"
# Ответы подаются из файла: конвейер PowerShell до sdkmanager.bat не доходит.
$yes = "$dl\yes.txt"
[IO.File]::WriteAllText($yes, ("y`r`n" * 50))
cmd /c "`"$sm`" --sdk_root=`"$sdk`" --licenses < `"$yes`"" | Select-Object -Last 1
$packages = @('platform-tools', 'platforms;android-37.0', 'build-tools;37.0.0')
$files = @('platform-tools\adb.exe', 'platforms\android-37.0\android.jar', 'build-tools\37.0.0\aapt2.exe')
if ($Emulators) {
    $packages += 'emulator', 'system-images;android-37.0;default;x86_64', 'system-images;android-33;default;x86_64'
    $files += 'emulator\emulator.exe', 'system-images\android-37.0\default\x86_64\system.img', 'system-images\android-33\default\x86_64\system.img'
}
& $sm "--sdk_root=$sdk" $packages | Select-Object -Last 1

# sdkmanager возвращает 0 и при непринятой лицензии, поэтому проверяем файлы.
foreach ($f in $files) { if (-not (Test-Path "$sdk\$f")) { throw "not installed: $f" } }
Write-Output 'ALL TOOLS READY'
