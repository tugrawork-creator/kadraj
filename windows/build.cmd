@echo off
rem Builds build\Kadraj.exe with nothing but what Windows 10 (2004) and 11 bring along: the C# compiler and the
rem libraries of .NET Framework 4.8. That compiler speaks C# 5.
rem "build.cmd release" leaves out the place of the debug file (Kadraj.pdb), which names a folder of this computer.
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set DEBUG=/debug:pdbonly
if "%~1"=="release" set DEBUG=/debug-
if not exist build mkdir build
rem WPF finds fonts inside a program only under this name, and in the form that ResourceWriter makes.
powershell -NoProfile -NonInteractive -Command "$ErrorActionPreference = 'Stop'; $w = New-Object System.Resources.ResourceWriter (Join-Path (Get-Location) 'build\Kadraj.g.resources'); foreach ($f in Get-ChildItem res\fonts\*.ttf, res\letters\*.ttf) { $w.AddResource($f.Directory.Name + '/' + $f.Name, [IO.Stream][IO.File]::OpenRead($f.FullName)) }; $w.Close()"
if errorlevel 1 exit /b 1
"%FW%\csc.exe" /nologo /noconfig /utf8output /codepage:65001 /target:winexe /platform:x64 /optimize+ /unsafe %DEBUG% ^
 /warn:4 /nowarn:0649 /out:build\Kadraj.exe /win32manifest:res\app.manifest /win32icon:res\kadraj.ico ^
 "/lib:%FW%,%FW%\WPF,%WINDIR%\System32\WinMetadata" ^
 /r:System.dll /r:System.Core.dll /r:System.IO.Compression.dll /r:System.Xml.dll /r:System.Runtime.dll /r:System.Security.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
 /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll ^
 /r:UIAutomationTypes.dll /r:UIAutomationProvider.dll ^
 /r:System.Runtime.WindowsRuntime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll ^
 /r:Windows.Foundation.winmd /r:Windows.Graphics.winmd /r:Windows.Security.winmd /r:Windows.Media.winmd /r:Windows.Storage.winmd /r:Windows.Globalization.winmd /r:Windows.AI.winmd ^
 /res:build\Kadraj.g.resources,Kadraj.g.resources ^
 /res:src\Rendering\Shaders.hlsl,Shaders.hlsl ^
 /res:src\Characters\Characters.hlsl,Characters.hlsl ^
 /res:src\Design\Styles.xaml,Styles.xaml ^
 /res:..\Resources\en.lproj\Localizable.strings,en.strings ^
 /res:..\Resources\en.lproj\Localizable.stringsdict,en.stringsdict ^
 /res:res\en.strings,en.windows.strings ^
 /res:res\kadraj.ico,kadraj.ico ^
 /res:res\licenses.txt,licenses.txt ^
 /res:..\Resources\claude\tools.json,claude.tools.json ^
 /res:..\Resources\claude\instructions.txt,claude.instructions.txt ^
 /res:..\Resources\claude\panel.txt,claude.panel.txt ^
 /recurse:src\*.cs
