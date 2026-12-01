@echo off
setlocal
set "pws=%LocalAppData%\Microsoft\WindowsApps\pwsh.exe"
if not exist "%pws%" set "pws=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
"%pws%" -NoLogo -NoProfile -NonInteractive -File "%~dp0tools\Start-Kks.ps1" -Mode DX12
if errorlevel 1 pause
