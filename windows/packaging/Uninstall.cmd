@echo off
rem Removes Salon (and its data) for this account, then the Salon test certificates. Double-click it.
rem install.ps1 asks for administrator approval only to remove the certificates.
setlocal
title Uninstall Salon
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Uninstall
set "RESULT=%ERRORLEVEL%"
echo.
if "%RESULT%"=="0" (
  echo Done.
) else (
  echo Salon was not fully removed. The message above says why.
)
echo.
pause
exit /b %RESULT%
