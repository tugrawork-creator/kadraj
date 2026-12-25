@echo off
rem Builds and starts the test that clicks the icon beside the clock with the real mouse. Only for GitHub's machines.
setlocal
cd /d "%~dp0\.."
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /utf8output /codepage:65001 /target:exe /platform:x64 /out:build\TrayTest.exe "/lib:%FW%\WPF" ^
 /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
 tests\TrayTest.cs || exit /b 1
build\TrayTest.exe build\Kadraj.exe "%~1"
