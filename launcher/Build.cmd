@echo off
rem Build.cmd [output folder] [tests]   One exe with the compiler that is already in Windows.
setlocal
chcp 65001 >nul
pushd "%~dp0"
set "C=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%C%" (echo No .NET Framework 4 compiler & popd & exit /b 2)
set "OUT=%~1"
if not defined OUT set "OUT=%~dp0bin"
if not exist "%OUT%" mkdir "%OUT%"
set "R=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Numerics.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.CSharp.dll"
set "A=/nologo /codepage:65001 /platform:x64 /optimize+ /warn:3 /win32icon:assets\waystone.ico /win32manifest:src\app.manifest /resource:assets\waystone.ico,Waystone.ico /resource:assets\back.jpg,back.jpg"
"%C%" %A% /target:winexe /out:"%OUT%\Waystone.exe" %R% src\*.cs
if errorlevel 1 (popd & exit /b 3)
if /I not "%~2"=="tests" (popd & exit /b 0)
"%C%" %A% /target:exe /define:TESTS /out:"%OUT%\WaystoneTests.exe" %R% src\*.cs tests\*.cs
set "RC=%errorlevel%"
popd
exit /b %RC%
