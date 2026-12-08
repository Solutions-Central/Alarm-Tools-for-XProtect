# Developer tool: installs the staged plugin on an XProtect server over SSH and restarts its Event Server.
# Run .\build.ps1 first. The Event Server is down for about ten seconds. Everyone else: use the MSI.
#
# The server must have Windows' OpenSSH server on and accept your SSH key.
# Nothing is replaced unless every plugin file on the server can be replaced: the Event Server keeps
# them open for a moment after its service says it has stopped, and a Management Client open on the
# server keeps them open for as long as it runs.
#
#   .\tools\deploy-server.ps1 -Server xprotect-server
#   .\tools\deploy-server.ps1 -Server xprotect-server -CloseManagementClient   # also close a Management Client open there
param(
    [Parameter(Mandatory)][string]$Server,
    [string]$User = 'Administrator',
    [string]$Key = "$env:USERPROFILE\.ssh\id_ed25519",
    [switch]$CloseManagementClient
)

$ErrorActionPreference = 'Stop'
$stage = Join-Path (Split-Path $PSScriptRoot) 'artifacts\plugin\XpAlarmTools'
if (-not (Test-Path (Join-Path $stage 'XpAlarmTools.Plugin.dll'))) { throw 'Nothing is staged. Run .\build.ps1 first.' }

$remote = @'
param([switch]$CloseManagementClient)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$incoming = Join-Path $env:USERPROFILE 'xpalarmtools-incoming'
$target = 'C:\Program Files\Milestone\MIPPlugins\XpAlarmTools'
$service = 'MilestoneEventServerService'

function Find-HeldFile {
    if (-not (Test-Path $target)) { return $null }
    foreach ($f in Get-ChildItem $target -Recurse -File) {
        try { $s = [IO.File]::Open($f.FullName, 'Open', 'ReadWrite', 'None'); $s.Close() } catch { return $f.Name }
    }
    return $null
}

try {
    if (-not (Test-Path (Join-Path $incoming 'files\XpAlarmTools.Plugin.dll'))) { throw 'The new files did not arrive.' }
    $mc = @(Get-Process VideoOS.Administration -ErrorAction SilentlyContinue)
    if ($mc.Count -gt 0) {
        if (-not $CloseManagementClient) { throw 'A Management Client is open on the server and holds the plugin files. Close it, or run again with -CloseManagementClient.' }
        $mc | Stop-Process -Force -Confirm:$false
        $mc | Wait-Process -Timeout 20 -ErrorAction SilentlyContinue
        'Closed the Management Client on the server.'
    }

    Stop-Service $service -Force -WarningAction SilentlyContinue
    (Get-Service $service).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90))
    try {
        Get-Process VideoOS.Event.Server -ErrorAction SilentlyContinue | Wait-Process -Timeout 60 -ErrorAction SilentlyContinue
        $held = $null
        foreach ($try in 1..15) { $held = Find-HeldFile; if (-not $held) { break }; Start-Sleep -Seconds 2 }
        if ($held) { throw "Still held open after 30 seconds: $held. Nothing was replaced." }

        $from = Join-Path $incoming 'files'
        New-Item -ItemType Directory -Force $target | Out-Null
        $wanted = Get-ChildItem $from -Recurse -File | ForEach-Object { $_.FullName.Substring($from.Length + 1) }
        Get-ChildItem $target -Recurse -File | Where-Object { $wanted -notcontains $_.FullName.Substring($target.Length + 1) } | Remove-Item -Force -Confirm:$false
        Copy-Item (Join-Path $from '*') $target -Recurse -Force
    }
    finally {
        Start-Service $service -WarningAction SilentlyContinue
        (Get-Service $service).WaitForStatus('Running', [TimeSpan]::FromSeconds(120))
    }

    Get-ChildItem $target -Recurse -File | ForEach-Object { 'HASH ' + (Get-FileHash $_.FullName -Algorithm SHA256).Hash + ' ' + $_.FullName.Substring($target.Length + 1) }
    'Event Server: ' + (Get-Service $service).Status
}
catch {
    'NOT INSTALLED: ' + $_.Exception.Message
    'Event Server: ' + (Get-Service $service).Status
}
finally {
    Remove-Item $incoming -Recurse -Force -Confirm:$false -ErrorAction SilentlyContinue
}
'@

$ssh = @('-i', $Key, '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=10')
$where = "$User@$Server"
$work = Join-Path ([IO.Path]::GetTempPath()) ('xpalarmtools-deploy-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $work 'files') | Out-Null
try {
    Copy-Item (Join-Path $stage '*') (Join-Path $work 'files') -Recurse
    [IO.File]::WriteAllText((Join-Path $work 'install.ps1'), $remote, (New-Object Text.UTF8Encoding($true)))

    # The server's SSH shell is cmd, so the remote steps are kept to single commands.
    & ssh @ssh $where 'if exist "%USERPROFILE%\xpalarmtools-incoming" rmdir /s /q "%USERPROFILE%\xpalarmtools-incoming"'
    & ssh @ssh $where 'mkdir "%USERPROFILE%\xpalarmtools-incoming"'
    if ($LASTEXITCODE -ne 0) { throw "Could not reach $Server over SSH." }
    & scp @ssh -r (Join-Path $work '*') "${where}:xpalarmtools-incoming/"
    if ($LASTEXITCODE -ne 0) { throw 'Could not copy the files to the server. Nothing was changed there.' }

    $flag = if ($CloseManagementClient) { ' -CloseManagementClient' } else { '' }
    $output = & ssh @ssh $where ('powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%USERPROFILE%\xpalarmtools-incoming\install.ps1"' + $flag)
    $output | Where-Object { $_ -notlike 'HASH *' }

    if ($output -match '^NOT INSTALLED') { return }
    $there = $output | Where-Object { $_ -like 'HASH *' } | Sort-Object
    $here = Get-ChildItem $stage -Recurse -File | ForEach-Object { 'HASH ' + (Get-FileHash $_.FullName -Algorithm SHA256).Hash + ' ' + $_.FullName.Substring($stage.Length + 1) } | Sort-Object
    if (($there -join "`n") -eq ($here -join "`n")) { "Installed on ${Server}: the files there match this build." }
    else { "CHECK NEEDED: the files on $Server do not match this build." }
}
finally {
    Remove-Item $work -Recurse -Force -Confirm:$false -ErrorAction SilentlyContinue
}
