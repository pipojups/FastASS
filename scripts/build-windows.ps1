# Builds the Windows app and runs the core tests.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:DOTNET_ROOT = "$root\.tools\dotnet"
$env:NUGET_PACKAGES = "$root\.tools\nuget"
$dotnet = "$root\.tools\dotnet\dotnet.exe"

& $dotnet build "$root\windows\FastASS\FastASS.csproj" -c Release -v q
if ($LASTEXITCODE -ne 0) { throw 'app build failed' }
& $dotnet build "$root\windows\Tests\Tests.csproj" -c Release -v q
if ($LASTEXITCODE -ne 0) { throw 'tests build failed' }
& "$root\windows\Tests\bin\Release\net48\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
& $dotnet build "$root\windows\Setup\Setup.csproj" -c Release -v q
if ($LASTEXITCODE -ne 0) { throw 'setup build failed' }
New-Item -ItemType Directory -Force "$root\dist" | Out-Null
Copy-Item "$root\windows\Setup\bin\Release\net48\FastASS-Setup.exe" "$root\dist" -Force
Get-ChildItem "$root\dist" | ForEach-Object { "$($_.Name) $([math]::Round($_.Length/1KB)) KB" }
