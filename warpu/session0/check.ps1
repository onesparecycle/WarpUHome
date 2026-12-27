# SPDX-License-Identifier: MIT
# Run only in an isolated, elevated Windows lab. The only payload is the test core.
$ErrorActionPreference='Stop'
$fixture=Join-Path $env:GITHUB_WORKSPACE 'fixture/tests/test'
$root=Join-Path $env:ProgramFiles ("WarpULab-"+[guid]::NewGuid())
$name='WarpULabSessionZero'
$created=$false
New-Item $root -ItemType Directory | Out-Null
try {
    & clang.exe -O2 -std=c11 -D_USE_MATH_DEFINES "-I$fixture" "$PSScriptRoot/worker.c" "$fixture/libretro-test.c" d3d11.lib -o "$root/worker.exe"
    if($LASTEXITCODE) { throw 'Worker build failed' }
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:exe /platform:x64 /reference:System.ServiceProcess.dll "/out:$root\probe.exe" "$PSScriptRoot\Probe.cs"
    if($LASTEXITCODE) { throw 'Service build failed' }
    New-Item "$root/results" -ItemType Directory | Out-Null
    icacls.exe "$root/results" /grant '*S-1-5-19:(OI)(CI)M'
    if($LASTEXITCODE) { throw 'Result directory setup failed' }
    sc.exe create $name binPath= ('"'+$root+'\probe.exe"') start= demand obj= 'NT AUTHORITY\LocalService'
    if($LASTEXITCODE) { throw 'Could not create temporary lab service' }
    $created=$true
    Start-Service $name
    $log="$root/results/probe.log"
    for($i=0;$i -lt 100 -and !(Test-Path $log);$i++) { Start-Sleep -Milliseconds 200 }
    Stop-Service $name
    $result=Get-Content $log -Raw
    Write-Host $result
    if(!$result.StartsWith('PASS ')) { throw 'Session 0 test failed' }
} finally {
    if($created) {
        Stop-Service $name -ErrorAction SilentlyContinue
        sc.exe delete $name
        if($LASTEXITCODE) { throw 'Service cleanup failed' }
    }
    Remove-Item -LiteralPath $root -Recurse -Force
}
