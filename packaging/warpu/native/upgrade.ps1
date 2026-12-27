# SPDX-License-Identifier: GPL-3.0-only
# Run only after build.ps1 has finished and uninstalled its clean-install probe.
# Never use this script on a developer PC or a self-hosted runner.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or !$env:RUNNER_TEMP -or $env:GITHUB_ACTIONS -ne 'true' -or
    $env:WARPU_UPGRADE_RUNNER -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REPOSITORY -ne 'onesparecycle/WarpUHome' -or
    $env:GITHUB_EVENT_NAME -notin @('push', 'workflow_dispatch')) {
    throw 'This destructive installation test requires a disposable GitHub-hosted Windows job in the WarpU Home repository.'
}

$root = Join-Path $env:ProgramFiles 'WarpU Home'
$uninstallKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\WarpUHomeNative_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'WarpU Home'
$config = Join-Path $profileDirectory 'config'
$setupName = 'WarpU-Home-Setup-x64.exe'
$current = Join-Path $PSScriptRoot "Output\$setupName"
$currentVersion = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Setup.iss') |
    Where-Object { $_ -match '^AppVersion=' }) -replace '^AppVersion=', ''
if ($currentVersion -notmatch '^20\d\d\.\d{4}\.\d+$') { throw 'Invalid installer version' }
$expected = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Output\SHA256SUMS') -Raw).Trim()
if ($expected -ne "$((Get-FileHash -LiteralPath $current).Hash)  $setupName") { throw 'Current setup checksum mismatch' }
$packages = @(
    @{ Version = '2026.1227.5'; Tag = 'warpu-v2026.1227.5-rc.1'; Digest = 'd8053221dc919ae0f700115f098ef9ca0832f705010837ea9c4ddb30b7867780' }
    @{ Version = '2026.1228.1'; Tag = 'warpu-v2026.1228.1-rc.2'; Digest = 'e43d7dc37c426aabef8c6a06101cd9ab59489809ee0ee4742307554c202e6876' }
)

function Assert-NoRunningHost {
    if (Get-Process -Name WarpUHome,WarpUHost,sunshine -ErrorAction SilentlyContinue) {
        throw 'Unexpected desktop or streaming process. Refusing to close it.'
    }
}

function Assert-Uninstalled {
    Assert-NoRunningHost
    # Inno Setup can finish deleting its own launcher asynchronously.
    for ($i=0; $i -lt 40 -and (Test-Path -LiteralPath "$root\unins000.exe"); ++$i) {
        Start-Sleep -Milliseconds 250
    }
    if ((Test-Path -LiteralPath $uninstallKey) -or
        ((Test-Path -LiteralPath $root) -and (Get-ChildItem -LiteralPath $root -Force))) {
        throw 'Installation directory or uninstall registration is not clean'
    }
    if (Get-NetFirewallRule -DisplayName 'WarpU Home - Private LAN *' -ErrorAction SilentlyContinue) {
        throw 'Unexpected WarpU Home firewall rule'
    }
    if ((Test-Path -LiteralPath $runKey) -and $null -ne (Get-Item -LiteralPath $runKey).GetValue('WarpU Home')) {
        throw 'Unexpected WarpU Home startup entry'
    }
}

function Invoke-SilentSetup([string]$Path) {
    Assert-NoRunningHost
    $task = Start-Process -FilePath $Path -PassThru -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS'
    try {
        if (!$task.WaitForExit(120000)) { throw "Timeout running $Path" }
        if ($task.ExitCode -ne 0) { throw "$Path exited with $($task.ExitCode)" }
    } finally { $task.Dispose() }
    Assert-NoRunningHost
}

function Assert-Installed([string]$Version) {
    $actual = Get-ItemPropertyValue -LiteralPath $uninstallKey -Name DisplayVersion
    if ($actual -ne $Version) { throw "Expected $Version and found $actual" }
    foreach ($name in @('WarpUHost.exe','WarpUHome.exe','unins000.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw "Missing $name" }
    }
    if ($Version -eq $currentVersion) {
        $items = Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'Output\COMPONENTS.csv')
        foreach ($name in @('WarpUHost.exe','WarpUHome.exe','WarpULibrary.exe')) {
            $entry = @($items | Where-Object { $_.Path -eq $name })
            if ($entry.Count -ne 1 -or (Get-FileHash -LiteralPath (Join-Path $root $name)).Hash -ne $entry[0].SHA256) {
                throw "Incorrect upgraded binary $name"
            }
        }
        $rules = @(Get-NetFirewallRule -DisplayName 'WarpU Home - Private LAN *')
        if ($rules.Count -ne 2) { throw 'Upgrade left missing or duplicate firewall rules' }
        foreach ($rule in $rules) {
            if ($rule.Profile -ne 'Private' -or $rule.Enabled -ne 'True' -or $rule.Action -ne 'Allow' -or
                $rule.Direction -ne 'Inbound' -or ($rule | Get-NetFirewallApplicationFilter).Program -ne "$root\WarpUHost.exe" -or
                (($rule | Get-NetFirewallAddressFilter).RemoteAddress -join ',') -ne 'LocalSubnet') {
                throw 'Firewall rule scope changed'
            }
        }
    }
}

function Assert-Fixtures([hashtable]$Hashes) {
    foreach ($path in $Hashes.Keys) {
        if ((Get-FileHash -LiteralPath $path).Hash -ne $Hashes[$path]) { throw "Changed fixture $path" }
    }
}

Assert-Uninstalled
foreach ($directory in @($root,$profileDirectory,$config)) {
    if ((Test-Path -LiteralPath $directory) -and ((Get-Item -LiteralPath $directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Refusing redirected installation or profile directories'
    }
}
$null = [IO.Directory]::CreateDirectory($config)
$inputs = @('sunshine.conf','sunshine_state.json','sunshine_state.json.recovery')
foreach ($name in $inputs) {
    if (Test-Path -LiteralPath (Join-Path $config $name)) { throw "Refusing to overwrite existing $name" }
}

# Download into a unique runner temp folder, never into Output or a release artifact.
$working = New-Item -ItemType Directory -Path (Join-Path $env:RUNNER_TEMP ("warpu-upgrade-" + [guid]::NewGuid().ToString('N')))
foreach ($package in $packages) {
    $package.Path = Join-Path $working.FullName ($package.Tag + '.exe')
    $url = "https://github.com/onesparecycle/WarpUHome/releases/download/$($package.Tag)/$setupName"
    Invoke-WebRequest -Uri $url -OutFile $package.Path -MaximumRetryCount 3 -RetryIntervalSec 5
    if ((Get-FileHash -LiteralPath $package.Path -Algorithm SHA256).Hash -ne $package.Digest) {
        throw "Pinned checksum mismatch for $($package.Tag)"
    }
}

foreach ($package in $packages) {
    Assert-Uninstalled
    $hashes = @{}
    # Leave failed installations to runner disposal. Never remove a folder or force-close a process.
    Invoke-SilentSetup $package.Path
    Assert-Installed $package.Version
    $id = [guid]::NewGuid().ToString('D')
    $mock = @{ root = @{ uniqueid = $id; named_devices = @(@{
        uuid = [guid]::NewGuid().ToString('D'); name = 'CI GamePad'; cert = 'fixture-only'; enabled = $true
    }) }} | ConvertTo-Json -Depth 6 -Compress
    foreach ($name in $inputs) {
        $path = Join-Path $config $name
        $text = if ($name -eq 'sunshine.conf') { "# CI $id`r`nupnp = disabled`r`n" } else { $mock }
        $bytes = [Text.Encoding]::UTF8.GetBytes($text)
        $file = [IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try { $file.Write($bytes,0,$bytes.Length) } finally { $file.Dispose() }
        $hashes[$path] = (Get-FileHash -LiteralPath $path).Hash
    }
    foreach ($phase in @('upgrade','reinstall')) {
        Invoke-SilentSetup $current
        Assert-Installed $currentVersion
        Assert-Fixtures $hashes
        Invoke-SilentSetup "$root\unins000.exe"
        Assert-Uninstalled
        Assert-Fixtures $hashes
        Write-Host "$($package.Tag) -> $currentVersion $phase passed. Configuration and mock pairings unchanged after uninstall."
    }
    # Delete only unchanged, exclusively-created synthetic files, never a pre-existing profile.
    foreach ($path in $hashes.Keys) {
        if ((Get-FileHash -LiteralPath $path).Hash -ne $hashes[$path]) { throw 'Refusing to delete changed fixture' }
        Remove-Item -LiteralPath $path
    }
}
