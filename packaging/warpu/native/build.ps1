# SPDX-License-Identifier: GPL-3.0-only
param([switch]$TestOnly)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 /out:WarpUHome.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:Microsoft.CSharp.dll /reference:System.Management.dll Home.cs Maintenance.cs PlayTest.cs SessionHealth.cs Headless.cs Profiles.cs Recovery.cs GameLists.cs
if ($LASTEXITCODE) { throw 'Desktop compilation failed' }
function Invoke-Checked([string]$File, [string]$Arguments) {
  $options = @{}
  if ($Arguments -eq '--test') { $options.RedirectStandardError = Join-Path $env:TEMP ("WarpU-{0}.log" -f [guid]::NewGuid()) }
  $task = Start-Process -FilePath $File -ArgumentList $Arguments -PassThru @options
  if (!$task.WaitForExit(90000)) { $task.Kill(); throw "Timeout $File" }
  if ($options.RedirectStandardError) {
    Get-Content -LiteralPath $options.RedirectStandardError
    Remove-Item -LiteralPath $options.RedirectStandardError
  }
  if ($task.ExitCode) { throw "$File exited with $($task.ExitCode)" }
}
Invoke-Checked "$PWD\WarpUHome.exe" '--test'

$payload = Join-Path $PWD 'payload'
$base = Join-Path $env:GITHUB_WORKSPACE 'desktop'
if ($TestOnly) {
  # Exercise the installer before the C++ build completes. Never upload this staging folder.
  New-Item $base -ItemType Directory | Out-Null
  Copy-Item WarpUHome.exe "$base/sunshine.exe"
  New-Item "$base/Start-WarpU-Home.cmd" -ItemType File | Out-Null
}
if (!(Test-Path "$base\sunshine.exe")) { throw 'Missing tested portable host' }
Move-Item $base $payload
Rename-Item "$payload\sunshine.exe" 'WarpUHost.exe'
Remove-Item "$payload\Start-WarpU-Home.cmd"
# Only trim the native staging tree. Leave the portable comparison build intact.
foreach ($item in @('assets/web','scripts','tools/sunshinesvc.exe','sunshinesvc.exe')) {
  $old = Join-Path $payload $item
  if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Recurse -Force }
}
if (Get-ChildItem $payload -Recurse -File | Where-Object { $_.Extension -in '.inf','.sys','.cat','.msi' -or $_.Name -match '(virtualhid|broker).*\.exe$' }) {
  throw 'Unexpected driver or broker. Review distribution rights before packaging.'
}
if ($TestOnly) {
  Copy-Item notices "$payload/notices" -Recurse
} else {
  $version=(Get-Content "$payload/WarpU-Home-version.txt" -Raw).Trim()
  if ("AppVersion=$version" -notin (Get-Content Setup.iss)) { throw 'Setup version mismatch' }
}
Copy-Item ../../../warpu/lan/LICENSE "$payload/notices/WarpU-LAN-MIT"
Copy-Item ../../../package-lock.cmake "$payload/notices/package-lock.cmake"
Copy-Item WarpUHome.exe $payload
& "$PSScriptRoot/../library/build.ps1" -OutputDirectory $payload
$driver = "$payload\ViGEmBus.exe"
Invoke-WebRequest -MaximumRetryCount 3 -RetryIntervalSec 5 -Uri 'https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe' -OutFile $driver
if ((Get-FileHash $driver).Hash -ne '89220a7865076b342892f98865f3499fb7c4cfd673159e89d352c360fd014c6a') { throw 'Unexpected ViGEmBus hash' }
$signature = Get-AuthenticodeSignature $driver
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Nefarius Software Solutions') { throw 'Driver signature verification failed' }
# nefarius/ViGEmBus d986e1d93708ec9b11049542fa6027272cce716c/LICENSE
if ((Get-FileHash "$payload\notices\ViGEmBus-BSD").Hash -ne '3959f6ca50466675190590dfd024585744b6456ae7d39a3222e6550d62882586') { throw 'Driver license mismatch' }
$kit = Join-Path $env:RUNNER_TEMP 'inno-kit.exe'
Invoke-WebRequest -MaximumRetryCount 3 -RetryIntervalSec 5 -Uri 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe' -OutFile $kit
if ((Get-FileHash $kit).Hash -ne 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c') { throw 'Compiler hash mismatch' }
$compilerDir=Join-Path $env:RUNNER_TEMP 'inno'
Invoke-Checked $kit ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR="' + $compilerDir + '"')
$inno = Join-Path $compilerDir 'ISCC.exe'
Get-ChildItem -LiteralPath $payload -Recurse -File | Sort-Object FullName | ForEach-Object {
  [pscustomobject]@{Path=[IO.Path]::GetRelativePath($payload,$_.FullName);Bytes=$_.Length;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}
} | Export-Csv COMPONENTS.csv -NoTypeInformation -Encoding utf8
Copy-Item COMPONENTS.csv $payload
& $inno /Qp Setup.iss
if ($LASTEXITCODE) { throw 'Packaging failed' }
Copy-Item COMPONENTS.csv Output/
Invoke-Checked "$PWD\Output\WarpU-Home-Setup-x64.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=install.log'
$install = "$env:ProgramFiles\WarpU Home"
try {
  $rules = @(Get-NetFirewallRule -DisplayName 'WarpU Home - Private LAN *')
  if ($rules.Count -ne 2) { throw 'Firewall rule count mismatch' }
  foreach($rule in $rules) {
    if ($rule.Profile -ne 'Private' -or $rule.Direction -ne 'Inbound' -or $rule.Action -ne 'Allow') { throw 'Incorrect firewall scope' }
    if (($rule | Get-NetFirewallApplicationFilter).Program -ne "$install\WarpUHost.exe") { throw 'Incorrect firewall program' }
    if ((($rule | Get-NetFirewallAddressFilter).RemoteAddress -join ',') -ne 'LocalSubnet') { throw 'Wrong remote scope' }
  }
  if (!$TestOnly) {
  foreach ($item in (Import-Csv COMPONENTS.csv)) {
    if ((Get-FileHash -LiteralPath (Join-Path $install $item.Path)).Hash -ne $item.SHA256) { throw "Installed file mismatch $($item.Path)" }
  }
  $localConfig=Join-Path $env:LOCALAPPDATA 'WarpU Home/config'
  New-Item $localConfig -ItemType Directory -Force | Out-Null
  $configPath=Join-Path $localConfig 'sunshine.conf'
  if(Test-Path $configPath) { throw 'Refusing to overwrite an existing profile' }
  @('upnp = enabled','warpu_pacing = 1','warpu_peer = 192.168.1.35') | Set-Content $configPath -Encoding ascii
  $wroteConfig=$true
  $start = [Diagnostics.ProcessStartInfo]::new("$install\WarpUHost.exe")
  $start.WorkingDirectory=$install
  $start.UseShellExecute=$false
  $start.CreateNoWindow=$true
  $start.RedirectStandardInput=$true
  $start.RedirectStandardOutput=$true
  $p = [Diagnostics.Process]::Start($start)
  try {
    $p.StandardInput.WriteLine('"status"')
    $reply=$p.StandardOutput.ReadLineAsync()
    if (!$reply.Wait(90000) -or !$reply.Result) { throw 'No Doctor reply' }
    $probe=$reply.Result | ConvertFrom-Json
    if ($null -eq $probe.streams -or $probe.streams.Count -ne 0 -or $null -eq $probe.doctor.samples -or !$probe.doctor -or $null -eq $probe.doctor.controller -or $null -eq $probe.doctor.audio) { throw 'Incomplete Doctor reply' }
    if ($probe.upnp -ne $false -or $probe.pacing -ne 1) { throw 'Unexpected native network policy' }
    Write-Host ($probe.doctor | ConvertTo-Json -Compress)
    Start-Sleep 3
    $sockets=@(Get-NetTCPConnection -State Listen -OwningProcess $p.Id -ErrorAction SilentlyContinue)
    if ($p.HasExited -or 47989 -notin $sockets.LocalPort -or 47990 -in $sockets.LocalPort) { throw 'Expected GameStream only, without the web console' }
    $p.StandardInput.WriteLine('{"id":"invalid","pin":"0000","name":"test"}')
    $denied=$p.StandardOutput.ReadLineAsync()
    if (!$denied.Wait(5000) -or ($denied.Result | ConvertFrom-Json).approved -ne $false) { throw 'Invalid pairing was not rejected' }
    $p.StandardInput.WriteLine('{"forget":""}')
    $invalid=$p.StandardOutput.ReadLineAsync()
    if (!$invalid.Wait(5000) -or ($invalid.Result | ConvertFrom-Json).removed -ne $false) { throw 'Invalid removal was not rejected' }
  } finally {
    $p.StandardInput.Close()
    if (!$p.WaitForExit(20000)) { $p.Kill(); throw 'Host did not stop with the desktop owner' }
  }
  # Exercise the installed UI and its owned child, including a real worker exit.
  $ui=Start-Process -FilePath "$install\WarpUHome.exe" -WorkingDirectory $install -ArgumentList '--background' -PassThru
  try {
    $previous=0
    foreach($phase in @('initial','recovered')) {
      $ready=$false
      for($attempt=0;$attempt -lt 100;$attempt++) {
        if($ui.HasExited) { throw "Desktop owner exited during $phase" }
        $child=Get-CimInstance Win32_Process -Filter "Name='WarpUHost.exe' AND ParentProcessId=$($ui.Id)" |
          Where-Object { $_.ProcessId -ne $previous -and $_.ExecutablePath -eq "$install\WarpUHost.exe" } | Select-Object -First 1
        if($child -and (Get-NetTCPConnection -OwningProcess $child.ProcessId -LocalPort 47989 -State Listen -ErrorAction SilentlyContinue)) {
          $ready=$true
          break
        }
        Start-Sleep -Milliseconds 500
      }
      if(!$ready) { throw "Missing $phase child" }
      Write-Host "Desktop $phase child listening: $($child.ProcessId)"
      if($phase -eq 'initial') {
        Start-Sleep 7
        $previous=$child.ProcessId
        Stop-Process -Id $previous -Force -ErrorAction Stop
      }
    }
  } finally {
    if(!$ui.HasExited) { $ui.Kill(); $ui.WaitForExit() }
    if($child) { Wait-Process -Id $child.ProcessId -Timeout 30 -ErrorAction SilentlyContinue }
    if(Get-Process -Name WarpUHost -ErrorAction SilentlyContinue) { throw 'Orphan host after owner exit' }
  }
  }
} finally {
  if ($configPath -and (Test-Path $configPath) -and $wroteConfig) { Remove-Item $configPath }
  Invoke-Checked "$install\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
}
if (Get-NetFirewallRule -DisplayName 'WarpU Home - Private LAN *' -ErrorAction SilentlyContinue) { throw 'Firewall cleanup failed' }
Get-FileHash Output\*.exe | ForEach-Object { "$($_.Hash)  $(Split-Path $_.Path -Leaf)" } | Set-Content Output\SHA256SUMS -Encoding ascii
