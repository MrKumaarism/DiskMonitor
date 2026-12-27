# Builds the released 1.0.7 (from git) with the test names of run_setup_tests.ps1, for the upgrade test.
# Only names and paths change. The script stops when a real name is left anywhere.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$commit = '83026f3'
New-Item $Out -ItemType Directory -Force | Out-Null
foreach ($f in 'MainForm.cs', 'Program.cs', 'DiskMonitor.csproj', 'DiskMonitorSetup.iss') {
    [IO.File]::WriteAllText("$Out\$f", ((git -C $root show "${commit}:$f") -join "`r`n"))
}
cmd /c "git -C ""$root"" show ${commit}:DiskMonitor.ico > ""$Out\DiskMonitor.ico"""
$test = 'DiskMonitorSetupTest'
function Edit([string]$file, [hashtable[]]$changes) {
    $text = [IO.File]::ReadAllText("$Out\$file")
    foreach ($c in $changes) {
        if (-not $text.Contains($c.a)) { throw "$file no longer contains: $($c.a)" }
        $text = $text.Replace($c.a, $c.b)
    }
    [IO.File]::WriteAllText("$Out\$file", $text)
}
$windows = 'Software\Microsoft\Windows\CurrentVersion'
$testKey = "Software\DgLogiQ\$test"
Edit 'MainForm.cs' @(
    @{ a = $windows; b = $testKey },
    @{ a = 'Software\DgLogiQ\DiskMonitor"'; b = 'Software\DgLogiQ\DiskMonitorSetupTestSettings"' },
    @{ a = '"DiskMonitor"'; b = "`"$test`"" },
    @{ a = '"DiskMonitor.lnk"'; b = "`"$test.lnk`"" },
    @{ a = 'Environment.SpecialFolder.Startup'; b = 'Environment.SpecialFolder.LocalApplicationData' },
    @{ a = "            startupDir,"; b = "            startupDir, @`"DgLogiQ\${test}_Startup`"," })
Edit 'Program.cs' @(@{ a = '"DiskMonitor-4DDA3865'; b = '"DiskMonitorSetupTest-4DDA3865' }, @{ a = '"DgLogiQ", "DiskMonitor"'; b = "`"DgLogiQ`", `"$test`"" })
Edit 'DiskMonitor.csproj' @(@{ a = '<AssemblyName>DiskMonitor<'; b = "<AssemblyName>$test<" })
Edit 'DiskMonitorSetup.iss' @(
    @{ a = '4DDA3865-5FD4-47F2-AB90-4803BCE34DB1'; b = '7C1B0E52-3D0B-4B7E-9A5E-1F2D6C8A9B10' },
    @{ a = $windows; b = $testKey },
    @{ a = '{userstartup}\DiskMonitor'; b = "{localappdata}\DgLogiQ\${test}_Startup\$test" },
    @{ a = '{group}\DiskMonitor'; b = "{group}\$test" }, @{ a = '{autodesktop}\DiskMonitor'; b = "{autodesktop}\$test" },
    @{ a = 'bin\Release\net48\DiskMonitor.exe'; b = "out\$test.exe" },
    @{ a = '\DiskMonitor.exe'; b = "\$test.exe" }, @{ a = '"DiskMonitor.exe"'; b = "`"$test.exe`"" }, @{ a = '/im DiskMonitor.exe'; b = "/im $test.exe" },
    @{ a = '"DiskMonitor"'; b = "`"$test`"" }, @{ a = "'DiskMonitor'"; b = "'$test'" }, @{ a = "'DiskMonitor.lnk'"; b = "'$test.lnk'" },
    @{ a = 'DgLogiQ\DiskMonitor' + "`r`n"; b = "DgLogiQ\$test`r`n" }, @{ a = '=DiskMonitor' + "`r`n"; b = "=$test`r`n" },
    @{ a = 'OutputDir=Installer'; b = 'OutputDir=out' }, @{ a = 'DiskMonitor-Setup-v1.07'; b = 'Old107-Setup' })
$left = Select-String -Path "$Out\*.cs", "$Out\*.iss" -Pattern 'DiskMonitor(?!SetupTest|Preview|\.ico)' |
    Where-Object { $_.Line -notmatch '^\s*//|namespace|About DiskMonitor|Description|Launch DiskMonitor|could not change|"Start DiskMonitor|DiskMonitor Startup Task' }
if ($left) { $left | ForEach-Object { "$($_.Filename):$($_.LineNumber): $($_.Line.Trim())" }; throw 'Real names are left; nothing was built.' }
if (Select-String -Path "$Out\*.cs", "$Out\*.iss" -Pattern 'Windows\\CurrentVersion|userstartup|SpecialFolder\.Startup' -Quiet) { throw 'A real Windows location is left; nothing was built.' }
dotnet build "$Out\DiskMonitor.csproj" -c Release -v q -nologo -o "$Out\out" | Select-String ' error '
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" /Q "$Out\DiskMonitorSetup.iss"
if ($LASTEXITCODE) { throw 'The 1.0.7 test installer did not compile.' }
