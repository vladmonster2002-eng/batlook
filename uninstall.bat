@echo off
setlocal
set "APPDIR=%~dp0"
if "%APPDIR:~-1%"=="\" set "APPDIR=%APPDIR:~0,-1%"

echo ============================================
echo   BatLook uninstaller
echo ============================================
echo This will:
echo   - close BatLook
echo   - remove it from Windows startup
echo   - delete its settings: %APPDATA%\BatLook
echo   - delete the whole folder: %APPDIR%
echo.
choice /c YN /m "Remove BatLook completely"
if errorlevel 2 (
  echo Cancelled.
  timeout /t 2 >nul
  exit /b
)

taskkill /im BatLook.exe /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v BatLook /f >nul 2>&1
if exist "%APPDATA%\BatLook" rmdir /s /q "%APPDATA%\BatLook"
if exist "%TEMP%\BatLookUpdate" rmdir /s /q "%TEMP%\BatLookUpdate"

rem the folder can't delete itself while this script runs from it,
rem so a tiny helper in TEMP finishes the job and then deletes itself
set "HELPER=%TEMP%\batlook_cleanup.cmd"
> "%HELPER%" (
  echo @echo off
  echo timeout /t 2 /nobreak ^>nul
  echo rmdir /s /q "%APPDIR%"
  echo del "%%~f0"
)
echo.
echo BatLook removed.
cd /d "%TEMP%"
start "" /min "%HELPER%"
timeout /t 1 >nul
exit
