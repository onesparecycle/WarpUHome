@echo off
setlocal
title WarpU Home
cd /d "%~dp0" || exit /b 1
echo WarpU Home - Windows portable
echo Keep this folder together. Allow Sunshine on private networks only.
echo The local setup page uses a self-signed certificate at https://localhost:47990/
echo If you already run Sunshine, close it before starting this copy.
set "WARPU_CHECK="
if /i "%~1"=="--check" set "WARPU_CHECK=1"
powershell.exe -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference='Stop';" ^
  "$exe=(Resolve-Path -LiteralPath '.\sunshine.exe').Path;" ^
  "if (!(Test-Path -LiteralPath '.\assets' -PathType Container)) {throw 'Extract the entire ZIP before starting.'};" ^
  "if ($env:WARPU_CHECK) {exit 0};" ^
  "$running=@(Get-Process -Name sunshine -ErrorAction SilentlyContinue);" ^
  "if ($running.Count -gt 1 -or ($running.Count -eq 1 -and $running[0].Path -ne $exe)) {throw 'A different Sunshine is running. Close it or stop its service first.'};" ^
  "if ($running.Count) {$app=$running[0]} else {$app=Start-Process -FilePath $exe -WorkingDirectory (Get-Location).Path -PassThru};" ^
  "for ($i=0; $i -lt 60; $i++) {" ^
  "if ($app.HasExited) {throw 'Sunshine stopped. Check config\sunshine.log.'};" ^
  "$owners=@(Get-NetTCPConnection -State Listen -LocalPort 47990 -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique);" ^
  "if ($owners.Count -eq 1 -and $owners[0] -eq $app.Id) {Start-Process 'https://localhost:47990/'; exit 0};" ^
  "Start-Sleep -Milliseconds 500}; throw 'Cannot find the default Web UI. Open Sunshine from the tray and check config\sunshine.log.'"
if errorlevel 1 (
  if not defined WARPU_CHECK pause
  exit /b 1
)
