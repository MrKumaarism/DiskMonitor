@echo off
rem Builds everything into the bin folder: DiskMonitor.exe, the portable ZIP and, with Inno Setup 6, the installer.
rem Build.bat preview  builds DiskMonitorPreview.exe: a separate test app without real power actions.
setlocal
cd /d "%~dp0"
if /i "%~1"=="preview" (
  dotnet build DiskMonitor.csproj -c Release -v q -nologo -p:Preview=true -o bin\Preview || exit /b 1
  echo Built bin\Preview\DiskMonitorPreview.exe
  exit /b 0
)
dotnet build DiskMonitor.csproj -c Release -v q -nologo -o bin\Release || exit /b 1
for /f "delims=" %%v in ('dotnet msbuild DiskMonitor.csproj -getProperty:Version') do set "VER=%%v"
if not exist bin\Portable mkdir bin\Portable
"%SystemRoot%\System32\tar.exe" -a -c -f "bin\Portable\DiskMonitor-Portable-v%VER%.zip" -C bin\Release DiskMonitor.exe || exit /b 1
echo Built bin\Release\DiskMonitor.exe and the portable ZIP in bin\Portable
set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" (
  echo Inno Setup 6 was not found. The installer was not built.
  exit /b 0
)
"%ISCC%" /Q DiskMonitorSetup.iss || exit /b 1
echo Built the installer in bin\Installer
