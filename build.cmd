@echo off
chcp 65001 >nul
cd /d "%~dp0"
if not exist lib\LibreHardwareMonitorLib.dll (
  powershell -NoProfile -ExecutionPolicy Bypass -File restore-deps.ps1 || goto fail
)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /out:TrayKit.exe ^
  /win32manifest:app.manifest ^
  /lib:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll ^
  /r:lib\LibreHardwareMonitorLib.dll /recurse:src\*.cs || goto fail
echo.
echo Готово: TrayKit.exe собран. Запустите его двойным кликом.
pause
exit /b 0
:fail
echo.
echo ОШИБКА СБОРКИ — пришлите текст выше.
pause
exit /b 1
