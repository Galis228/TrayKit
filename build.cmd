@echo off
cd /d "%~dp0"
if not exist lib\LibreHardwareMonitorLib.dll (
  powershell -NoProfile -ExecutionPolicy Bypass -File restore-deps.ps1 || exit /b 1
)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /out:TrayKit.exe ^
  /win32manifest:app.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  /r:lib\LibreHardwareMonitorLib.dll /recurse:src\*.cs
if errorlevel 1 exit /b 1
echo Done: TrayKit.exe
