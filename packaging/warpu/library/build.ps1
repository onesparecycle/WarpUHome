# SPDX-License-Identifier: GPL-3.0-only
param([string]$OutputDirectory = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $OutputDirectory -PathType Container)) {
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
}
$exe = Join-Path (Resolve-Path -LiteralPath $OutputDirectory).Path 'WarpULibrary.exe'
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "$PSScriptRoot\Library.cs"
if ($LASTEXITCODE) { throw 'Library compilation failed' }
$test = Start-Process -FilePath $exe -ArgumentList '--test' -PassThru
if (!$test.WaitForExit(30000)) { $test.Kill(); throw 'Game library test timeout' }
if ($test.ExitCode) { throw "Game library check failed at step $($test.ExitCode)" }
Write-Host 'Game library discovery, safe import and recovery checks passed.'
