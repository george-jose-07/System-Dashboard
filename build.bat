@echo off
rem Builds SystemDashboard.exe with the C# compiler that ships with Windows (.NET Framework 4.8). Nothing to install.
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
set CSC=%FW%\csc.exe
if not exist "%CSC%" (
  echo The C# compiler of .NET Framework 4 was not found in %WINDIR%\Microsoft.NET.
  pause
  exit /b 1
)
echo Building SystemDashboard.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /langversion:5 /out:SystemDashboard.exe /win32manifest:app.manifest /win32icon:app.ico /resource:web\history-template.html,history-template.html /resource:web\oui.txt,oui.txt /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Management.dll /lib:"%FW%\WPF" /reference:UIAutomationClient.dll /reference:UIAutomationTypes.dll /reference:WindowsBase.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build FAILED. Copy the error lines above and send them.
  pause
  exit /b 1
)
echo.
echo Done: %CD%\SystemDashboard.exe
pause