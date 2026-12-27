# Runs the whole installer lifecycle for real, with test names, on a hidden Windows desktop.
# It never touches an installed DiskMonitor: other AppId, folder, process name, lock, registry keys and task name.
# An open DiskMonitor or DiskMonitorPreview is not touched either.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'bin\SetupTest'
$iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
if (Get-Process DiskMonitorSetupTest -ErrorAction SilentlyContinue) { throw 'Another installer test is running.' }

dotnet build "$root\DiskMonitor.csproj" -c Release -v q -nologo -p:Preview=true -p:SetupTest=true -o $out | Select-String ' error '
dotnet build "$PSScriptRoot\DiskMonitor.Tests.csproj" -v q -nologo | Select-String ' error '
& $iscc /Q /DTestSetup "/DSourceExe=$out\DiskMonitorPreview.exe" "/O$out" "$root\DiskMonitorSetup.iss"
if ($LASTEXITCODE) { throw 'The test installer did not compile.' }
$setup = Get-ChildItem "$out\DiskMonitorSetupTest-Setup-*.exe" | Sort-Object LastWriteTime | Select-Object -Last 1
$old = Join-Path $out 'real107'
& "$PSScriptRoot\build_real_107.ps1" -Out $old
& "$PSScriptRoot\bin\Debug\net48\DiskMonitor.Tests.exe" /setup $setup.FullName "$old\out\Old107-Setup.exe"
exit $LASTEXITCODE
