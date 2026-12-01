# run-autotest.ps1 [-Dry] : Wings of the Valkyrie's unattended in-game test on Windows, single player.
# Installs the PACKED ZIP (what would be uploaded) into a private copy of the game, seeded with a 2.2.x config so the
# migration runs, and drives it with WingsAutoTest. Modelled on StabbyMcStabface's runner.
#
# IT OPENS A GAME WINDOW: only with the owner's go. One heavy job at a time on this machine.
#
# What it never touches:
#   - the Steam install: the game is mirrored to a private copy (testbed\game) and BepInEx's winhttp.dll goes only there;
#   - any Gale profile;
#   - the real saves: the driver sends every save to testbed\saves and refuses to run without it;
#   - the game's settings in the registry (HKCU\Software\IronGate\Valheim): exported before and put back after.
#
# Exit: 0 PASS, 1 FAIL, 4 NOT ASSESSED, 2 setup error (nothing run), 3 not safe to start.
param([switch]$Dry, [int]$Timeout = 900)
$ErrorActionPreference = "Stop"

$Here = $PSScriptRoot
$Mod = (Resolve-Path "$Here\..\..").Path
$LT = (Resolve-Path "$Mod\..\libs-Tools").Path
$BepZip = "$LT\denikson-BepInExPack_Valheim-5.4.2360.zip"
$SteamGame = "C:\Program Files (x86)\Steam\steamapps\common\Valheim"
$Base = "$env:USERPROFILE\valheim-testbed\autotest-wings"
$Game = "$Base\game"
$Saves = "$Base\saves"
$Pack = "$Base\pack"
$Out = "$Base\results-$(Get-Date -Format yyyyMMdd-HHmmss)"
$Version = (Get-Content "$Mod\HexiumDist\manifest.json" -Raw | ConvertFrom-Json).version_number
$ModZip = "$Mod\HexiumDist\WingsoftheValkyrie-v$Version-hexium.zip"
$DriverDll = "$Here\bin\WingsAutoTest.dll"
$PrefsKey = "HKCU\Software\IronGate\Valheim"

# ---- preflight
foreach ($f in @($BepZip, "$SteamGame\valheim.exe", $ModZip, $DriverDll)) {
    if (-not (Test-Path $f)) { Write-Output "missing $f"; exit 2 }
}
if (Get-ChildItem "$Here\src" -Filter *.cs | Where-Object LastWriteTime -gt (Get-Item $DriverDll).LastWriteTime) {
    Write-Output "the driver DLL is older than its source: rebuild"; exit 2
}
Write-Output "package $ModZip (sha256 $((Get-FileHash $ModZip).Hash.Substring(0,12)))"
Write-Output "results $Out"
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Output "start Steam first"; exit 3 }
if (Get-Process valheim -ErrorAction SilentlyContinue) { Write-Output "a Valheim client is running: not starting another"; exit 3 }
if ($Dry) { exit 0 }

New-Item -ItemType Directory -Force "$Out\img" | Out-Null
if (Test-Path $Saves) { Remove-Item $Saves -Recurse -Force }   # the test's own folder: a fresh character and world each run
New-Item -ItemType Directory -Force $Saves | Out-Null

# ---- the private game copy, mirrored from the install, then BepInEx and the packed mod
robocopy $SteamGame $Game /MIR /XD BepInEx /XF winhttp.dll doorstop_config.ini /R:2 /W:5 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Write-Output "copying the game failed (robocopy $LASTEXITCODE)"; exit 2 }
if (-not (Test-Path "$Pack\BepInExPack_Valheim")) { Expand-Archive $BepZip $Pack -Force }
$bp = "$Pack\BepInExPack_Valheim"
Copy-Item "$bp\winhttp.dll", "$bp\doorstop_config.ini" $Game -Force
if (Test-Path "$Game\BepInEx") { Remove-Item "$Game\BepInEx" -Recurse -Force }
$ModDir = "$Game\BepInEx\plugins\Wubarrk-Wings_of_the_Valkyrie"
New-Item -ItemType Directory -Force "$Game\BepInEx\config", $ModDir, "$Game\BepInEx\plugins\WingsAutoTest" | Out-Null
Copy-Item "$bp\BepInEx\core" "$Game\BepInEx\" -Recurse -Force
Copy-Item "$bp\BepInEx\config\BepInEx.cfg" "$Game\BepInEx\config\" -Force
Expand-Archive $ModZip $ModDir -Force
Copy-Item $DriverDll "$Game\BepInEx\plugins\WingsAutoTest\" -Force

# a 2.2.x config with one value an admin changed, so the real migration runs on boot
(Get-Content "$Mod\tests\ConfigMigrationTests\fixtures\v3-stock-2.2.x.cfg") -replace '^GlideSpeed = 8$', 'GlideSpeed = 9.5' |
    Set-Content "$Game\BepInEx\config\wubarrk.wingsofthevalkyrie.cfg" -Encoding ascii

# ---- the game's registry settings: kept, and put back whatever happens
$hadPrefs = $false
cmd /c "reg query `"$PrefsKey`" >nul 2>&1"
if ($LASTEXITCODE -eq 0) { cmd /c "reg export `"$PrefsKey`" `"$Out\prefs-before.reg`" /y >nul 2>&1"; $hadPrefs = $true }

$env:WINGS_AUTOTEST_OUT = $Out
$env:WINGS_AUTOTEST_SAVEDIR = $Saves
$env:WINGS_AUTOTEST_VERSION = $Version
$env:SteamAppId = "892970"
try {
    $gameArgs = @("--doorstop-enabled", "true", "--doorstop-target-assembly", "`"$Game\BepInEx\core\BepInEx.Preloader.dll`"",
        "-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720", "-logFile", "`"$Out\Player.log`"")
    $proc = Start-Process "$Game\valheim.exe" -ArgumentList $gameArgs -WorkingDirectory $Game -PassThru
    Write-Output "started valheim (pid $($proc.Id))"
    if (-not $proc.WaitForExit(($Timeout + 180) * 1000)) { Write-Output "the game did not quit in time: killing it"; $proc.Kill() }
}
finally {
    Start-Sleep -Seconds 3
    $ErrorActionPreference = "Continue"
    if ($hadPrefs) {
        cmd /c "reg delete `"$PrefsKey`" /f >nul 2>&1"
        cmd /c "reg import `"$Out\prefs-before.reg`" >nul 2>&1"
        $importCode = $LASTEXITCODE
        cmd /c "reg export `"$PrefsKey`" `"$Out\prefs-after.reg`" /y >nul 2>&1"
        $same = -not (Compare-Object (Get-Content "$Out\prefs-before.reg") (Get-Content "$Out\prefs-after.reg"))
        Write-Output ("registry settings put back: " + $(if ($importCode -eq 0 -and $same) { "PASS" } else { "FAIL (see $Out)" }))
    }
    Copy-Item "$Game\BepInEx\LogOutput.log" $Out -ErrorAction SilentlyContinue
}

# ---- verdict
$tsv = "$Out\results.tsv"
if (-not (Test-Path $tsv)) { Write-Output "NOT ASSESSED: no results.tsv (see $Out)"; exit 4 }
$rows = Import-Csv $tsv -Delimiter "`t"
$rows | ForEach-Object { "{0,-4}  {1,-7}  {2}  [{3}]" -f $_.verdict, $_.phase, $_.check, $_.detail }
$p = @($rows | Where-Object verdict -eq "PASS").Count
$f = @($rows | Where-Object verdict -eq "FAIL").Count
$n = @($rows | Where-Object verdict -eq "NOT ASSESSED").Count
$finished = Test-Path "$Out\done.txt"
$code = if ($f -gt 0) { 1 } elseif ($n -gt 0 -or -not $finished) { 4 } else { 0 }
Write-Output ("VERDICT: " + @{0 = "PASS"; 1 = "FAIL"; 4 = "NOT ASSESSED"}[$code] + " - $p pass, $f fail, $n not assessed of $($p + $f + $n) checks" +
    $(if (-not $finished) { " (the driver did not finish)" }))
Write-Output "--- the mod's own warnings and errors in the BepInEx log"
Select-String -Path "$Out\LogOutput.log" -Pattern '\[(Warning|Error|Fatal)\s*:\s*Wings of the Valkyrie\]' | ForEach-Object Line
Write-Output "results: $Out"
exit $code
