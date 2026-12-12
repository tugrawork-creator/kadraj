@echo off
rem Builds and starts the test that uses build\Kadraj.exe with the real mouse and keyboard. Only for GitHub's machines.
setlocal
cd /d "%~dp0\.."
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set PICTURES=%~1
if "%PICTURES%"=="" set PICTURES=build\desktop
"%FW%\csc.exe" /nologo /utf8output /codepage:65001 /target:exe /platform:x64 /out:build\DesktopTest.exe "/lib:%FW%\WPF" ^
 /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 /r:System.Web.Extensions.dll tests\DesktopTest.cs || exit /b 1
build\DesktopTest.exe build\Kadraj.exe "%PICTURES%"
