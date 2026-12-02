@echo off
cd /d "%~dp0"
taskkill /im BatLook.exe /f >nul 2>&1
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set MANIFEST=
if exist BatLook.manifest set MANIFEST=/win32manifest:BatLook.manifest
set ICON=
if exist BatLook.ico set ICON=/win32icon:BatLook.ico
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 %MANIFEST% %ICON% /out:BatLook.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /recurse:src\*.cs > build_log.txt 2>&1
if errorlevel 1 (
  type build_log.txt
  echo.
  echo BUILD FAILED - see build_log.txt
  pause
  exit /b 1
)
echo BUILD OK
start "" BatLook.exe
