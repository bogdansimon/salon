@echo off
rem Installs or upgrades Salon from this folder. Double-click it.
rem install.ps1 asks for administrator approval only to trust this build's test certificate;
rem the package itself is installed for the account that double-clicked this file.
setlocal
title Install Salon
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
set "RESULT=%ERRORLEVEL%"
echo.
if "%RESULT%"=="0" (
  echo Done.
) else (
  echo Salon was not installed. The message above says why.
)
echo.
pause
exit /b %RESULT%
