# Builds everything, runs the tests, and stages the plugin files in artifacts\plugin\XpAlarmTools.
# With -Msi it also builds the installer, artifacts\msi\AlarmToolsForXProtect-<version>.msi.
#
# Usage:  .\build.ps1                         build, test, stage
#         .\build.ps1 -Msi                    ... and build the MSI
#         .\build.ps1 -Msi -Version 1.2.0     ... with this version (releases take it from the Git tag)
param(
    [switch]$Msi,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot

# The .NET SDK may be installed for this user only; prefer that copy when it exists.
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' } else { $env:DOTNET_ROOT = Split-Path $dotnet }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$versionArgs = @()
if ($Version) {
    $Version = $Version.Trim().TrimStart('v', 'V')
    if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3 (got '$Version')." }
    $versionArgs = @("-p:Version=$Version")
}

& $dotnet build (Join-Path $repo 'XpAlarmTools.slnx') -c Release --nologo -v minimal @versionArgs
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

& $dotnet test (Join-Path $repo 'tests\XpAlarmTools.Core.Tests') -c Release --no-build --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }

# Stage only what the plugin folder needs. XProtect supplies its own assemblies.
$out = Join-Path $repo 'src\XpAlarmTools.Plugin\bin\Release'
$stage = Join-Path $repo 'artifacts\plugin\XpAlarmTools'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force $stage | Out-Null
foreach ($f in 'XpAlarmTools.Plugin.dll', 'XpAlarmTools.Core.dll', 'plugin.def') {
    Copy-Item (Join-Path $out $f) $stage
}
"Plugin staged in $stage"
Get-ChildItem $stage -Recurse -File | ForEach-Object { '  {0,9}  {1}' -f $_.Length, $_.FullName.Substring($stage.Length + 1) }

if ($Msi) {
    $msiOut = Join-Path $repo 'artifacts\msi'
    if (Test-Path $msiOut) { Remove-Item $msiOut -Recurse -Force -Confirm:$false }
    & $dotnet build (Join-Path $repo 'installer\AlarmTools.Installer.wixproj') -c Release --nologo -v minimal @versionArgs "-p:PluginDir=$stage" "-p:OutputPath=$msiOut\"
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
    Get-ChildItem $msiOut -Filter *.msi | ForEach-Object { 'Installer: {0} ({1:N0} bytes)' -f $_.FullName, $_.Length }
}
