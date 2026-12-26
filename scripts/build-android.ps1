# Builds the debug and release APK. The signing key is created once in keys\ (keep a backup, never commit it).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:JAVA_HOME = "$root\.tools\jdk"
$env:ANDROID_HOME = "$root\.tools\android-sdk"
$env:GRADLE_USER_HOME = "$root\.tools\gradle-home"

$keys = "$root\keys"
if (-not (Test-Path "$keys\fastass.jks")) {
    New-Item -ItemType Directory -Force $keys | Out-Null
    $b = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
    $pw = -join ($b | ForEach-Object { $_.ToString('x2') })
    [IO.File]::WriteAllText("$keys\keystore.properties", "password=$pw`n")
    $env:FASTASS_PW = $pw
    & "$env:JAVA_HOME\bin\keytool.exe" -genkeypair -keystore "$keys\fastass.jks" -alias fastass -keyalg RSA -keysize 3072 `
        -validity 10950 -dname 'CN=FastASS' -storepass:env FASTASS_PW -keypass:env FASTASS_PW
    $code = $LASTEXITCODE
    Remove-Item Env:FASTASS_PW
    if ($code -ne 0) { throw 'keytool failed' }
}

& "$root\.tools\gradle-9.6.0\bin\gradle.bat" -p "$root\android" --console=plain -q assembleCheck assembleRelease
if ($LASTEXITCODE -ne 0) { throw 'android build failed' }
New-Item -ItemType Directory -Force "$root\dist" | Out-Null
Copy-Item "$root\android\app\build\outputs\apk\release\app-release.apk" "$root\dist\FastASS.apk" -Force
Get-Item "$root\dist\FastASS.apk", "$root\android\app\build\outputs\apk\check\app-check.apk" | ForEach-Object { "$($_.Name) $([math]::Round($_.Length/1KB)) KB" }
