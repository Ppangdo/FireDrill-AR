param([switch]$Quick, [switch]$Map, [switch]$Zones, [switch]$Turned, [switch]$Heat, [switch]$NoBuild)
$mode = if ($Heat) {"-heat"} elseif ($Turned) {"-turned"} elseif ($Zones) {"-zones"} elseif ($Map) {"-map"} elseif ($Quick) {"-quick"}; $file = if ($Heat) {"heat"} elseif ($Turned) {"turned"} elseif ($Zones) {"zones"} elseif ($Map) {"map"} elseif ($Quick) {"quick"} else {"report"}
# Builds SmokeLab, runs its self test, prints the report. Unity Hub must be open (license).
$p = $PSScriptRoot
if (-not $NoBuild) {
$a = "-batchmode -projectPath `"$p`" -executeMethod SmokeLab.LabBuild.Run -logFile `"$p\build.log`""
if (Test-Path "$p\build.log") { Remove-Item "$p\build.log" }
Invoke-CommandInDesktopPackage -PackageFamilyName 'UnityTechnologies.UnityHub_2vrhnee42bhxm' -AppId UnityHub -Command 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe' -Args $a
$n = 0
do { Start-Sleep 1; $n++; $t = Get-Content "$p\build.log" -Raw -ErrorAction SilentlyContinue } until ($t -match 'SMOKELAB BUILD \w+|error CS|Aborting batchmode|Exiting batchmode' -or $n -gt 240)
Start-Sleep 3
Select-String "$p\build.log" -Pattern 'error CS|Shader error|SMOKELAB BUILD \w+$|Aborting|Exception' | Select-Object -Unique -First 12 | ForEach-Object Line
$t = Get-Content "$p\build.log" -Raw
if ($t -notmatch 'SMOKELAB BUILD Succeeded' -or $t -match 'Shader error') { 'STOPPED: build or shader error'; return }
"build took $n s"
}
$proc = Start-Process "$p\Build\SmokeLab.exe" -ArgumentList "-selftest `"$p\TestResults`" $mode -logFile `"$p\player-$file.log`"" -PassThru
"test finished: " + $proc.WaitForExit(240000)
Get-Content "$p\TestResults\$file.txt" -Encoding UTF8
Select-String "$p\player-$file.log" -Pattern 'Exception|error' | Select-Object -First 8 | ForEach-Object Line
