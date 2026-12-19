@echo off
setlocal
chcp 65001 >nul
pushd "%~dp0"
set "C=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%C%" set "C=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%C%" (popd & exit /b 2)
set "OUT=%~1"
if not defined OUT set "OUT=%~dp0out"
if not exist "%OUT%" mkdir "%OUT%"
set "REF=/r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.Net.Http.dll /r:System.Xml.Linq.dll /r:System.Xml.dll"
set "SRC=src\Installer.cs src\Launcher.cs src\GitHub.cs src\Torrent.cs src\Patch.cs src\SetupFlow.cs src\FrostFlight.cs src\HostPlan.cs src\LocalProject.cs src\PublicReleaseConfig.cs"
"%C%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:"%OUT%\LastHarborLauncher.exe" %REF% %SRC%
if errorlevel 1 (popd & exit /b 3)
if /I not "%~2"=="fixture" (popd & exit /b 0)
"%C%" /nologo /codepage:65001 /target:winexe /platform:anycpu /define:FIXTURE /optimize+ /out:"%OUT%\LastHarborFixture.exe" %REF% %SRC% tests\Checks.cs tests\R04Tests.cs
set "RC=%errorlevel%"
popd
exit /b %RC%

