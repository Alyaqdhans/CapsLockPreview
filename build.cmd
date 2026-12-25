@echo off
rem Builds CapsLockPreview.exe with the C# compiler included in Windows (no SDK needed).
cd /d "%~dp0"
if not exist CapsLockPreview.ico powershell -NoProfile -ExecutionPolicy Bypass -File make-images.ps1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /target:winexe /optimize+ /unsafe /warn:4 ^
  /out:CapsLockPreview.exe /win32icon:CapsLockPreview.ico /win32manifest:app.manifest CapsLockPreview.cs
if errorlevel 1 (
  echo Build failed. If CapsLockPreview is running, exit it from its tray menu first.
  exit /b 1
)
echo Built CapsLockPreview.exe
