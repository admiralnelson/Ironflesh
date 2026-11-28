<#
.SYNOPSIS
  Ironflesh in-game test runner (docs/TESTING.md section 4). Builds, runs the offline unit tests, deploys
  Ironflesh and the IronfleshTests module, launches Bannerlord without the launcher, waits for the test
  module to write its done marker, collects the evidence and restores everything it touched.

.DESCRIPTION
  Writes only to:
    - <game>\Modules\Ironflesh                 (replaced by the freshly built Module/ folder)
    - <game>\Modules\IronfleshTests            (created, removed afterwards unless -KeepTestModule)
    - Documents\Mount and Blade II Bannerlord\Configs\BannerlordConfig.txt   AutoSaveInterval=-1
    - Documents\Mount and Blade II Bannerlord\Configs\engine_config.txt      display_mode = 1
      (both backed up into the run folder first and ALWAYS restored in a finally block, also after a
      timeout kill, an error or Ctrl+C; the user approved these two edits)
    - out\test-runs\<yyyyMMdd-HHmmss>\         (job.txt, results.jsonl, done.txt, logs, harness.log)
  Never touches LauncherData.xml, the workshop folder, DADG files or any other game file. Never lists
  Brd.ModTools on the command line.

  Exit codes:
    0  summary line present, failed == 0 and a done marker
    1  test failures (complete run, failed > 0 or done marker says FAIL)
    2  timeout, crash dump, no result file, no summary/done marker, or a preflight/deploy/harness error
    3  build or unit-test failure

  The game's own exit code is never used (kit-test read -1 on a clean exit).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -Tests troop_hp_fresh,model_is_wrapper
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-IronTest.ps1 -DryRun -SkipBuild -SkipUnitTests
#>
[CmdletBinding()]
param(
    [ValidateSet('default', 'dadg')]
    [string]$Profile = 'default',
    # Test names, or 'all'. Through powershell -File a list arrives as one comma-joined string; both work.
    [string[]]$Tests = @('all'),
    [ValidateRange(1, 240)]
    # 30 min: a campaign load with a campaign battle, plus a custom-battle load and mission, in one launch
    # (TESTING §4.1). Re-check against the first real run.
    [int]$TimeoutMinutes = 30,
    # Game folder. Defaults to BANNERLORD_DIR, then the Steam path used by deploy.ps1 and the csproj.
    [string]$GameDir,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$SkipBuild,
    [switch]$SkipUnitTests,
    # Run the dadg profile although UIExtenderEx is older than v3.0.3 (DADG runtime behaviour is then unverified).
    [switch]$AllowDadgMismatch,
    [switch]$KeepTestModule,
    # Restore the configs left modified by a runner that died without its finally block, then exit.
    [switch]$RestorePending,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

# --- constants ------------------------------------------------------------------------------------
$HarmonyWorkshopId = '2859188632'
$UiExtenderWorkshopId = '2859222409'
$MinUiExtenderVersion = [version]'3.0.3'
$GraceAfterDoneSeconds = 120      # time the game gets to quit by itself after writing the done marker
$DeployRetrySeconds = 60          # DLLs can stay locked for a moment after a previous game exit (KT/README)
$ModuleStrings = @{
    # docs/TESTING.md section 2.2. Ironflesh after DADG so its OnGameStart wraps DADG's models (AGENTS.md).
    'default' = @('Bannerlord.Harmony', 'Native', 'SandBoxCore', 'CustomBattle', 'Sandbox', 'StoryMode',
                  'Ironflesh', 'IronfleshTests')
    'dadg'    = @('Bannerlord.Harmony', 'Bannerlord.UIExtenderEx', 'Native', 'SandBoxCore', 'CustomBattle',
                  'Sandbox', 'StoryMode', 'DellarteDellaGuerra', 'Ironflesh', 'IronfleshTests')
}

# --- paths ----------------------------------------------------------------------------------------
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:BANNERLORD_DIR }
if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = 'D:\steam\steamapps\common\Mount & Blade II Bannerlord' }
$GameDir = [IO.Path]::GetFullPath($GameDir).TrimEnd('\')
$gameBin = Join-Path $GameDir 'bin\Win64_Shipping_Client'
$gameExe = Join-Path $gameBin 'Bannerlord.exe'
$modulesDir = Join-Path $GameDir 'Modules'
# <steamapps>\common\<game>  ->  <steamapps>\workshop\content\261550
$workshopDir = [IO.Path]::GetFullPath((Join-Path $GameDir '..\..\workshop\content\261550'))

$unitTestProject = Join-Path $repo 'tests\Ironflesh.Tests\Ironflesh.Tests.csproj'
$modProject = Join-Path $repo 'src\Ironflesh\Ironflesh.csproj'
$testModProject = Join-Path $repo 'tests\IronfleshTests\IronfleshTests.csproj'
$modSource = Join-Path $repo 'Module'
$testModSource = Join-Path $repo 'tests\IronfleshTests\Module'
$modDll = Join-Path $modSource 'bin\Win64_Shipping_Client\Ironflesh.dll'
$testModDll = Join-Path $testModSource 'bin\Win64_Shipping_Client\IronfleshTests.dll'
$modTarget = Join-Path $modulesDir 'Ironflesh'
$testModTarget = Join-Path $modulesDir 'IronfleshTests'

$configDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Mount and Blade II Bannerlord\Configs'
$bannerlordConfig = Join-Path $configDir 'BannerlordConfig.txt'
$engineConfig = Join-Path $configDir 'engine_config.txt'
$logDir = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'Mount and Blade II Bannerlord\logs'
$crashDir = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'Mount and Blade II Bannerlord\crashes'
$saveDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Mount and Blade II Bannerlord\Game Saves'

$runsRoot = Join-Path $repo 'out\test-runs'
$pendingMarker = Join-Path $runsRoot 'pending-restore.txt'
$runId = Get-Date -Format 'yyyyMMdd-HHmmss'
$runDir = Join-Path $runsRoot $runId
$jobFile = Join-Path $runDir 'job.txt'
$resultFile = Join-Path $runDir 'results.jsonl'
$doneFile = Join-Path $runDir 'done.txt'
$bannerlordBackup = Join-Path $runDir 'BannerlordConfig.backup.txt'
$engineBackup = Join-Path $runDir 'engine_config.backup.txt'

# --- helpers --------------------------------------------------------------------------------------
$script:harnessLog = $null
function Write-Step([string]$Text, [string]$Color = 'Gray') {
    $line = '[{0}] {1}' -f (Get-Date -Format 'HH:mm:ss'), $Text
    Write-Host $line -ForegroundColor $Color
    # Never let logging throw: Write-Step runs inside the finally block that restores the configs.
    if ($script:harnessLog) { try { Add-Content -LiteralPath $script:harnessLog -Value $line -ErrorAction Stop } catch { } }
}
function Write-Plan([string]$Text) { Write-Step "DRY RUN: $Text" 'Yellow' }
function Write-Warn([string]$Text) { Write-Step "WARNING: $Text" 'Yellow' }

function Stop-Harness([int]$Code, [string]$Message) {
    # Carries the runner exit code to the catch block; code 0 ends a dry run normally.
    $ex = New-Object System.Exception($Message)
    $ex.Data['IronTestExit'] = $Code
    throw $ex
}

function Split-List([string[]]$Values) {
    @($Values | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Test-UnderPath([string]$Path, [string]$Root) {
    if ([string]::IsNullOrEmpty($Path)) { return $false }
    $full = [IO.Path]::GetFullPath($Path)
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    return $full.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-OwnModuleTarget([string]$Target) {
    # Only <game>\Modules\Ironflesh and <game>\Modules\IronfleshTests may ever be written or removed.
    $full = [IO.Path]::GetFullPath($Target).TrimEnd('\')
    $allowed = @($modTarget, $testModTarget) | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\') }
    if (-not ($allowed -contains $full)) { Stop-Harness 2 "Refusing to write outside our own module folders: $full" }
    if (-not ([IO.Path]::GetDirectoryName($full) -ieq [IO.Path]::GetFullPath($modulesDir).TrimEnd('\'))) {
        Stop-Harness 2 "Refusing unexpected module path: $full"
    }
    # A junction or symlink here would make Remove-Item -Recurse (PowerShell 5.1) delete the link target's files.
    if (Test-Path -LiteralPath $full) {
        $attrs = (Get-Item -LiteralPath $full -Force).Attributes
        if ($attrs -band [IO.FileAttributes]::ReparsePoint) {
            Stop-Harness 2 "Refusing to touch $full : it is a junction or symlink. Remove the link by hand (rmdir, not del /s)."
        }
    }
}

function Get-GameProcesses {
    # Bannerlord, its native host and the crash watchdog, filtered on Path under the game folder so an
    # unrelated process with the same name is never touched. Path can be null without access: skipped.
    @(Get-Process -Name 'Bannerlord', 'Bannerlord.Native', 'Watchdog' -ErrorAction SilentlyContinue |
        Where-Object { Test-UnderPath $_.Path $GameDir })
}

function Test-StartedByThisRun($p) {
    # Only processes born after our launch are ours (the launched pid, its native host, its watchdog). A game the
    # user started before the run is refused by the preflight; one started during the run is left alone.
    if (-not $launchedAt) { return $false }
    try { return $p.StartTime -ge $launchedAt.AddSeconds(-2) } catch { return $false }
}

function Test-OwnGameAlive {
    if ($process) { try { if (-not $process.HasExited) { return $true } } catch { } }
    return [bool](@(Get-GameProcesses | Where-Object { Test-StartedByThisRun $_ }).Count)
}

function Stop-GameProcesses([string]$Why) {
    # The launched process first, through the handle we own (no Path filter needed, works without Path access),
    # then Bannerlord / Bannerlord.Native, then the watchdog (TESTING.md section 4 step 8), all born during this run.
    # Never throws; returns $true when nothing of this run is still alive.
    try {
        if ($process -and -not $process.HasExited) {
            Write-Step "stopping launched Bannerlord pid $($process.Id) ($Why)" 'Yellow'
            try { $process.Kill() } catch { Write-Warn "could not kill pid $($process.Id): $($_.Exception.Message)" }
            try { $process.WaitForExit(15000) | Out-Null } catch { }
        }
        foreach ($names in @(@('Bannerlord', 'Bannerlord.Native'), @('Watchdog'))) {
            foreach ($p in @(Get-GameProcesses | Where-Object { ($names -contains $_.ProcessName) -and (Test-StartedByThisRun $_) })) {
                Write-Step "stopping $($p.ProcessName) pid $($p.Id) ($Why)" 'Yellow'
                try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { Write-Warn "could not stop pid $($p.Id): $($_.Exception.Message)" }
                try { $p.WaitForExit(15000) | Out-Null } catch { }
            }
        }
    }
    catch { Write-Host "WARNING: stopping the game failed: $($_.Exception.Message)" -ForegroundColor Yellow }
    try { return -not (Test-OwnGameAlive) } catch { return $false }
}

function Get-SubModuleVersion([string]$SubModuleXml) {
    if (-not (Test-Path -LiteralPath $SubModuleXml)) { return $null }
    [xml]$xml = Get-Content -LiteralPath $SubModuleXml -Raw
    $raw = $xml.Module.Version.value
    if (-not $raw) { return $null }
    $digits = ($raw -replace '^[vVeEdDaAbB]', '') -replace '[^0-9.].*$', ''
    $v = $null
    if ([version]::TryParse($digits, [ref]$v)) { return $v }
    return $null
}

function Set-ConfigValue([string]$Path, [string]$Key, [string]$Separator, [string]$Value) {
    # Line edit that keeps the file's encoding, BOM and line endings (BannerlordConfig.txt is UTF-8 with
    # BOM and LF, engine_config.txt is ASCII with CRLF on this machine).
    $bytes = [IO.File]::ReadAllBytes($Path)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $encoding = New-Object System.Text.UTF8Encoding($hasBom)
    $text = $encoding.GetString($bytes, $(if ($hasBom) { 3 } else { 0 }), $bytes.Length - $(if ($hasBom) { 3 } else { 0 }))
    # Case-insensitive like Get-ConfigValue (Select-String), so a key read there is also replaced here.
    $pattern = '(?im)^' + [regex]::Escape($Key) + '\s*=[^\r\n]*'
    if ([regex]::IsMatch($text, $pattern)) {
        $text = [regex]::Replace($text, $pattern, "$Key$Separator$Value")
    }
    else {
        $newline = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }
        if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text += $newline }
        $text += "$Key$Separator$Value$newline"
    }
    [IO.File]::WriteAllText($Path, $text, $encoding)
}

function Get-ConfigValue([string]$Path, [string]$Key) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $m = Select-String -LiteralPath $Path -Pattern ('^' + [regex]::Escape($Key) + '\s*=\s*(.*)$') | Select-Object -First 1
    if ($m) { return $m.Matches[0].Groups[1].Value.Trim() }
    return $null
}

function Copy-ModuleFolder([string]$Source, [string]$Target) {
    Assert-OwnModuleTarget $Target
    if (-not (Test-Path -LiteralPath (Join-Path $Source 'SubModule.xml'))) { Stop-Harness 2 "No SubModule.xml in $Source" }
    $deadline = (Get-Date).AddSeconds($DeployRetrySeconds)
    while ($true) {
        try {
            if (Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Recurse -Force -ErrorAction Stop }
            New-Item -ItemType Directory -Path $Target -Force | Out-Null
            Get-ChildItem -LiteralPath $Source -Force | ForEach-Object {
                Copy-Item -LiteralPath $_.FullName -Destination $Target -Recurse -Force -ErrorAction Stop
            }
            return
        }
        catch {
            if ((Get-Date) -ge $deadline) { Stop-Harness 2 "Deploy to $Target failed after $DeployRetrySeconds s: $($_.Exception.Message)" }
            Write-Step "deploy to $Target failed (file locked?), retrying: $($_.Exception.Message)" 'Yellow'
            Start-Sleep -Seconds 2
        }
    }
}

function Remove-TestModule {
    Assert-OwnModuleTarget $testModTarget
    if (-not (Test-Path -LiteralPath $testModTarget)) { return }
    $live = @(Get-GameProcesses | Where-Object { $_.ProcessName -ne 'Watchdog' })
    if ($live) {
        Write-Warn "not removing $testModTarget while a game is running (pid $(($live | ForEach-Object { $_.Id }) -join ', ')); delete it after the game exits. It is inert without IRONFLESH_TEST_JOB."
        return
    }
    # The DLL stays locked for a moment after the game exits: retry for 60 s (KT/Invoke-KitTest.ps1).
    for ($i = 0; $i -lt 30; $i++) {
        try { Remove-Item -LiteralPath $testModTarget -Recurse -Force -ErrorAction Stop; Write-Step "removed $testModTarget"; return }
        catch { Start-Sleep -Seconds 2 }
    }
    Write-Warn "could not remove $testModTarget (still locked); delete it by hand. It is inert without IRONFLESH_TEST_JOB."
}

function Restore-Configs([switch]$KeepMarker) {
    # -KeepMarker: restore anyway, but leave pending-restore.txt so the next run re-checks (game maybe still alive).
    $ok = $true
    foreach ($pair in @(@($bannerlordBackup, $bannerlordConfig), @($engineBackup, $engineConfig))) {
        if (-not (Test-Path -LiteralPath $pair[0])) {
            $ok = $false
            Write-Step "ERROR: backup $($pair[0]) is missing; $($pair[1]) was NOT restored. Check AutoSaveInterval / display_mode by hand." 'Red'
            continue
        }
        try {
            Copy-Item -LiteralPath $pair[0] -Destination $pair[1] -Force -ErrorAction Stop
            Write-Step "restored $($pair[1])"
        }
        catch {
            $ok = $false
            Write-Step "ERROR: restore of $($pair[1]) failed. Copy $($pair[0]) back by hand: $_" 'Red'
        }
    }
    # safely_exited (engine_config.txt:57): the restored backup holds the pre-run value, so a killed run does
    # not leave the safe-mode prompt behind (whether that prompt appears is unverified, TESTING.md section 6).
    try {
        $safe = Get-ConfigValue $engineConfig 'safely_exited'
        if ($null -ne $safe -and $safe -ne '1') {
            Write-Warn "engine_config.txt has safely_exited = $safe (it was already so before the run); the next launch may offer safe mode."
        }
    }
    catch { Write-Warn "could not read safely_exited: $($_.Exception.Message)" }
    if ($KeepMarker) {
        Write-Warn "kept $pendingMarker because a game process of this run may still be alive and could rewrite the configs on exit. Once it is gone, run again with -RestorePending."
    }
    elseif ($ok -and (Test-Path -LiteralPath $pendingMarker)) {
        try { Remove-Item -LiteralPath $pendingMarker -Force -ErrorAction Stop }
        catch { Write-Warn "could not remove $pendingMarker; delete it by hand: $($_.Exception.Message)" }
    }
    return $ok
}

function Read-Results([string]$Path) {
    $rows = @()
    if (-not (Test-Path -LiteralPath $Path)) { return , $rows }
    $n = 0
    foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8) {
        $n++
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $rows += , ($line | ConvertFrom-Json) }
        catch { $rows += , [pscustomobject]@{ event = 'unparsed'; line = $n; text = $line } }
    }
    return , $rows
}

function Format-Value($v) {
    if ($null -eq $v) { return '-' }
    if ($v -is [string]) { return $v }
    return ($v | ConvertTo-Json -Compress -Depth 5)
}

# --- main -----------------------------------------------------------------------------------------
$exitCode = 2
$process = $null
$configsTouched = $false
$launchedAt = $null
$testList = Split-List $Tests
if ($testList.Count -eq 0) { $testList = @('all') }
$moduleIds = $ModuleStrings[$Profile]
$moduleString = '_MODULES_*' + ($moduleIds -join '*') + '*_MODULES_'
$argsLine = "/singleplayer $moduleString"
$timeoutSeconds = $TimeoutMinutes * 60
# The in-game global timeout must fire before this script kills the game, so a hung run still writes its summary and
# done marker. Its clock starts in OnSubModuleLoad, seconds after launch, and teardown (EndGame up to 180 s plus a 3 s
# settle, then QuitGame) needs time too: reserve 240 s, but never less than half of the budget for short timeouts.
$TeardownReserveSeconds = 240
$gameTimeoutSeconds = [Math]::Max([int][Math]::Floor($timeoutSeconds / 2), $timeoutSeconds - $TeardownReserveSeconds)
$testModDeployed = $false

try {
    # --- leftover from a runner that died without its finally block ------------------------------
    if (Test-Path -LiteralPath $pendingMarker) {
        $pendingRun = (Get-Content -LiteralPath $pendingMarker -Raw).Trim()
        if ($RestorePending -and -not $DryRun) {
            $bannerlordBackup = Join-Path $pendingRun 'BannerlordConfig.backup.txt'
            $engineBackup = Join-Path $pendingRun 'engine_config.backup.txt'
            if (Get-GameProcesses) { Stop-Harness 2 'Bannerlord is running; close it before restoring the configs.' }
            if (Restore-Configs) { Write-Step "restored configs from $pendingRun" 'Green'; exit 0 }
            exit 2
        }
        Stop-Harness 2 ("A previous run did not restore the configs (backups in $pendingRun). " +
            'Run again with -RestorePending, or copy the two *.backup.txt files back by hand and delete ' + $pendingMarker)
    }
    elseif ($RestorePending) { Write-Step 'nothing to restore'; exit 0 }

    if ($DryRun) { Write-Step 'DRY RUN: no file is written, nothing is built, deployed or launched.' 'Yellow' }
    Write-Step "profile $Profile, tests [$($testList -join ',')], timeout $TimeoutMinutes min, game $GameDir"
    if ($moduleIds -contains 'Brd.ModTools') { Stop-Harness 2 'Brd.ModTools must never be in the module list (PLAN Step 0).' }

    # --- 1. unit tests and build ------------------------------------------------------------------
    $dotnetSteps = @()
    if (-not $SkipUnitTests) {
        $dotnetSteps += , @('unit tests', @('test', $unitTestProject, '-c', $Configuration, '--nologo', "-p:GameDir=$GameDir"))
    }
    if (-not $SkipBuild) {
        $dotnetSteps += , @('build Ironflesh', @('build', $modProject, '-c', $Configuration, '--nologo', "-p:GameDir=$GameDir"))
        $dotnetSteps += , @('build IronfleshTests', @('build', $testModProject, '-c', $Configuration, '--nologo', "-p:GameDir=$GameDir"))
    }
    foreach ($s in $dotnetSteps) {
        $label = $s[0]; $dotnetArgs = $s[1]
        if ($DryRun) { Write-Plan "$label`: dotnet $($dotnetArgs -join ' ')"; continue }
        if (-not (Test-Path -LiteralPath $dotnetArgs[1])) { Stop-Harness 3 "$label`: project not found: $($dotnetArgs[1])" }
        Write-Step "$label`: dotnet $($dotnetArgs -join ' ')" 'Cyan'
        & dotnet @dotnetArgs
        if ($LASTEXITCODE -ne 0) { Stop-Harness 3 "$label failed (dotnet exit code $LASTEXITCODE)" }
    }
    if ($SkipUnitTests) { Write-Step 'unit tests skipped (-SkipUnitTests)' }
    if ($SkipBuild) { Write-Step 'build skipped (-SkipBuild)' }
    foreach ($dll in $modDll, $testModDll) {
        if (Test-Path -LiteralPath $dll) { Write-Step "built: $dll ($((Get-Item -LiteralPath $dll).LastWriteTime.ToString('s')))" }
        elseif ($DryRun) { Write-Warn "not built yet: $dll" }
        else { Stop-Harness 3 "Built DLL not found: $dll" }
    }

    # --- 3. preflight (before the deploy, so nothing is copied while the game holds the DLLs) ------
    if (-not (Test-Path -LiteralPath $gameExe)) { Stop-Harness 2 "Bannerlord.exe not found: $gameExe (pass -GameDir)" }
    $running = @(Get-Process -Name 'Bannerlord*', 'TaleWorlds.MountAndBlade.Launcher*' -ErrorAction SilentlyContinue)
    if ($running) {
        $msg = 'Bannerlord is running (' + (($running | ForEach-Object { "$($_.ProcessName) pid $($_.Id)" }) -join ', ') + '); close it first. Never run while the user is playing.'
        if ($DryRun) { Write-Warn $msg } else { Stop-Harness 2 $msg }
    }
    else { Write-Step 'preflight: no Bannerlord process running' }
    if (-not (Get-Process -Name 'steam' -ErrorAction SilentlyContinue)) {
        # Workshop modules are found only through SteamPlatformServices (TESTING.md section 2.3).
        $msg = 'Steam is not running; start it (offline mode is fine). Workshop modules such as Harmony are not found without it.'
        if ($DryRun) { Write-Warn $msg } else { Stop-Harness 2 $msg }
    }
    else { Write-Step 'preflight: Steam is running' }
    $harmonyVersion = Get-SubModuleVersion (Join-Path $workshopDir "$HarmonyWorkshopId\SubModule.xml")
    if (-not $harmonyVersion) { Stop-Harness 2 "Bannerlord.Harmony not found in the workshop folder ($workshopDir\$HarmonyWorkshopId). Subscribe to it." }
    Write-Step "preflight: Bannerlord.Harmony v$harmonyVersion (workshop $HarmonyWorkshopId)"
    if ($Profile -eq 'dadg') {
        $uiVersion = Get-SubModuleVersion (Join-Path $workshopDir "$UiExtenderWorkshopId\SubModule.xml")
        if (-not $uiVersion) { Stop-Harness 2 "Bannerlord.UIExtenderEx not found ($workshopDir\$UiExtenderWorkshopId)." }
        if (-not (Test-Path -LiteralPath (Join-Path $modulesDir 'DellarteDellaGuerra\SubModule.xml'))) {
            Stop-Harness 2 "DellarteDellaGuerra not found in $modulesDir."
        }
        if ($uiVersion -lt $MinUiExtenderVersion) {
            $msg = "UIExtenderEx v$uiVersion is installed; DADG requires v$MinUiExtenderVersion (TESTING.md section 2.2)."
            if ($AllowDadgMismatch) { Write-Warn "$msg Continuing because of -AllowDadgMismatch; DADG behaviour is unverified." }
            else { Stop-Harness 2 "$msg Install v$MinUiExtenderVersion+ or pass -AllowDadgMismatch." }
        }
        else { Write-Step "preflight: UIExtenderEx v$uiVersion" }
        Write-Warn 'NavalDLC (a declared DADG dependency) is not checked; DADG without it is unverified.'
    }
    foreach ($f in $bannerlordConfig, $engineConfig) {
        if (-not (Test-Path -LiteralPath $f)) { Stop-Harness 2 "Config file not found: $f" }
    }

    # --- 5. run folder and job --------------------------------------------------------------------
    $jobLines = @(
        "run_id=$runId"
        "result_file=$resultFile"
        "done_file=$doneFile"
        "tests=$($testList -join ',')"
        "profile=$Profile"
        "timeout_s=$gameTimeoutSeconds"
    )
    if ($DryRun) {
        Write-Plan "create run folder $runDir"
        Write-Plan "write $jobFile`:"
        $jobLines | ForEach-Object { Write-Host "    $_" }
    }
    else {
        New-Item -ItemType Directory -Path $runDir -Force | Out-Null
        $script:harnessLog = Join-Path $runDir 'harness.log'
        Write-Step "run folder $runDir"
        [IO.File]::WriteAllLines($jobFile, [string[]]$jobLines, (New-Object System.Text.UTF8Encoding($false)))
    }

    # --- 2. deploy ---------------------------------------------------------------------------------
    Assert-OwnModuleTarget $modTarget
    Assert-OwnModuleTarget $testModTarget
    if ($DryRun) {
        Write-Plan "deploy $modSource -> $modTarget (replace, retry up to $DeployRetrySeconds s)"
        Write-Plan "deploy $testModSource -> $testModTarget (replace, retry up to $DeployRetrySeconds s)"
    }
    else {
        Copy-ModuleFolder $modSource $modTarget
        Write-Step "deployed $modTarget"
        $testModDeployed = $true       # set before the copy: a half-finished copy must be cleaned up too
        Copy-ModuleFolder $testModSource $testModTarget
        Write-Step "deployed $testModTarget"
    }

    # --- 4. config (user-approved edits, always restored in finally) -------------------------------
    $oldAutosave = Get-ConfigValue $bannerlordConfig 'AutoSaveInterval'
    $oldDisplay = Get-ConfigValue $engineConfig 'display_mode'
    $oldSafe = Get-ConfigValue $engineConfig 'safely_exited'
    if ($DryRun) {
        Write-Plan "back up $bannerlordConfig -> $bannerlordBackup"
        Write-Plan "back up $engineConfig -> $engineBackup"
        Write-Plan "set AutoSaveInterval=-1 (now $oldAutosave) and display_mode = 1 (now $oldDisplay); safely_exited is $oldSafe"
        Write-Plan 'restore both files from the backups in finally (after any kill), then remove pending-restore marker'
    }
    else {
        Copy-Item -LiteralPath $bannerlordConfig -Destination $bannerlordBackup -Force
        Copy-Item -LiteralPath $engineConfig -Destination $engineBackup -Force
        Set-Content -LiteralPath $pendingMarker -Value $runDir -Encoding ascii
        $configsTouched = $true
        if ($oldSafe -ne '1') { Write-Warn "safely_exited is '$oldSafe' before the run; the backup keeps that value." }
        # Mandatory: TryAutoSave would overwrite the user's autosave slots (SaveHandler.cs:50,66-76);
        # -1 disables it (SandBoxSaveManager.IsAutoSaveDisabled, SandBoxSaveManager.cs:13-16).
        Set-ConfigValue $bannerlordConfig 'AutoSaveInterval' '=' '-1'
        Set-ConfigValue $engineConfig 'display_mode' ' = ' '1'
        $newAutosave = Get-ConfigValue $bannerlordConfig 'AutoSaveInterval'
        if ($newAutosave -ne '-1') { Stop-Harness 2 "AutoSaveInterval reads '$newAutosave' after the edit, not -1; refusing to launch (autosave would overwrite the user's slots)." }
        Write-Step "config: AutoSaveInterval=-1 (was $oldAutosave), display_mode = 1 (was $oldDisplay); backups in run folder"
    }

    # --- 6. launch ----------------------------------------------------------------------------------
    $logsBefore = @{}
    Get-ChildItem -LiteralPath $logDir -File -ErrorAction SilentlyContinue | ForEach-Object { $logsBefore[$_.Name] = $_.LastWriteTimeUtc }
    $newestRgl = Get-ChildItem -LiteralPath $logDir -Filter 'rgl_log_*.txt' -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -notlike 'rgl_log_errors_*' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $crashesBefore = @(Get-ChildItem -LiteralPath $crashDir -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    Write-Step "newest rgl log before launch: $(if ($newestRgl) { $newestRgl.Name } else { 'none' }); crash entries: $($crashesBefore.Count)"

    if ($DryRun) {
        Write-Plan "launch $gameExe"
        Write-Plan "  working dir $gameBin"
        Write-Plan "  args        $argsLine"
        Write-Plan "  env         IRONFLESH_TEST_JOB=$jobFile"
        Write-Plan "wait for $doneFile, process exit, or $timeoutSeconds s (in-game global timeout $gameTimeoutSeconds s); then $GraceAfterDoneSeconds s grace to quit"
        Write-Plan "on timeout: kill the launched pid by handle, then Bannerlord / Bannerlord.Native, then Watchdog started during this run with Path under $GameDir"
        Write-Plan "collect $resultFile, rgl_log_<pid>, rgl_log_errors_<pid>, watchdog_log_<pid> from $logDir, new dumps from $crashDir, starter_log.txt"
        Write-Plan "check $saveDir for ironflesh_test_*.sav left by veteran_save_roundtrip (its in-game cleanup deletes the save; this only warns)"
        if ($KeepTestModule) { Write-Plan "keep $testModTarget (-KeepTestModule)" } else { Write-Plan "remove $testModTarget" }
        Write-Plan 'print the JSON-lines summary and exit 0/1/2/3'
        Stop-Harness 0 'dry run complete'
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo($gameExe, $argsLine)
    $psi.WorkingDirectory = $gameBin       # Starter loads TaleWorlds.DotNet.dll by relative path (Program.cs:36)
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['IRONFLESH_TEST_JOB'] = $jobFile
    $launchedAt = Get-Date
    $process = [System.Diagnostics.Process]::Start($psi)
    Write-Step "launched Bannerlord.exe pid $($process.Id): $argsLine" 'Cyan'

    # --- 7. wait --------------------------------------------------------------------------------------
    $timedOut = $false
    $killedAfterDone = $false
    $deadline = $launchedAt.AddSeconds($timeoutSeconds)
    $lastNote = Get-Date
    while (-not $process.HasExited -and -not (Test-Path -LiteralPath $doneFile) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2
        if (((Get-Date) - $lastNote).TotalSeconds -ge 60) {
            $lines = if (Test-Path -LiteralPath $resultFile) { @(Get-Content -LiteralPath $resultFile).Count } else { 0 }
            Write-Step ("running {0:N0} s, {1} result line(s)" -f ((Get-Date) - $launchedAt).TotalSeconds, $lines)
            $lastNote = Get-Date
        }
    }
    if (Test-Path -LiteralPath $doneFile) {
        Write-Step "done marker: $((Get-Content -LiteralPath $doneFile -Raw).Trim())"
        if (-not $process.WaitForExit($GraceAfterDoneSeconds * 1000)) {
            $killedAfterDone = $true
            Stop-GameProcesses "no exit $GraceAfterDoneSeconds s after the done marker" | Out-Null
        }
    }
    elseif (-not $process.HasExited) {
        $timedOut = $true
        Write-Step "timeout after $timeoutSeconds s" 'Red'
        Stop-GameProcesses 'timeout' | Out-Null
    }
    $process.WaitForExit(15000) | Out-Null
    # The watchdog outlives the game for a moment; give it time, then stop it if it lingers.
    $wdDeadline = (Get-Date).AddSeconds(20)
    while (@(Get-GameProcesses | Where-Object { Test-StartedByThisRun $_ }) -and (Get-Date) -lt $wdDeadline) { Start-Sleep -Seconds 1 }
    if (@(Get-GameProcesses | Where-Object { Test-StartedByThisRun $_ })) { Stop-GameProcesses 'still running after the game exited' | Out-Null }
    Write-Step ("game ended after {0:N0} s" -f ((Get-Date) - $launchedAt).TotalSeconds)

    # --- 8. collect -----------------------------------------------------------------------------------
    $pidNames = @("rgl_log_$($process.Id).txt", "rgl_log_errors_$($process.Id).txt", "watchdog_log_$($process.Id).txt")
    $newLogs = @(Get-ChildItem -LiteralPath $logDir -File -ErrorAction SilentlyContinue | Where-Object {
            ($pidNames -contains $_.Name) -or (
                $_.Name -match '^(rgl_log_|rgl_log_errors_|watchdog_log_|starter_log)' -and
                (-not $logsBefore.ContainsKey($_.Name) -or $_.LastWriteTimeUtc -gt $logsBefore[$_.Name]))
        })
    foreach ($log in $newLogs) { Copy-Item -LiteralPath $log.FullName -Destination $runDir -Force }
    foreach ($name in $pidNames) { if (-not (Test-Path -LiteralPath (Join-Path $logDir $name))) { Write-Warn "missing $name" } }
    $binStarter = Join-Path $gameBin 'starter_log.txt'     # Program.cs:19-27 writes to the logs folder; checked here too
    if ((Test-Path -LiteralPath $binStarter) -and (Get-Item -LiteralPath $binStarter).LastWriteTime -ge $launchedAt) {
        Copy-Item -LiteralPath $binStarter -Destination $runDir -Force
    }
    Write-Step "copied logs: $(if ($newLogs) { ($newLogs.Name -join ' ') } else { 'none' })"
    $newCrashes = @(Get-ChildItem -LiteralPath $crashDir -ErrorAction SilentlyContinue | Where-Object { $crashesBefore -notcontains $_.Name })
    if ($newCrashes) {
        $crashOut = Join-Path $runDir 'crashes'
        New-Item -ItemType Directory -Path $crashOut -Force | Out-Null
        foreach ($c in $newCrashes) { Copy-Item -LiteralPath $c.FullName -Destination $crashOut -Recurse -Force }
        Write-Step "new crash entries: $($newCrashes.Name -join ' ')" 'Red'
    }

    # veteran_save_roundtrip deletes its save in its cleanup unit (TESTING section 3.7). Warn only: the script never deletes
    # anything in the user's save folder.
    $leftSaves = @(Get-ChildItem -LiteralPath $saveDir -Filter 'ironflesh_test_*.sav' -File -ErrorAction SilentlyContinue)
    if ($leftSaves) { Write-Warn "test saves left in ${saveDir}: $($leftSaves.Name -join ' ') (safe to delete)" }

    # Clean-exit check (informational): rgl_log_16588:3119/3131, watchdog_log_7964.
    $rglCopy = Join-Path $runDir "rgl_log_$($process.Id).txt"
    $wdCopy = Join-Path $runDir "watchdog_log_$($process.Id).txt"
    $cleanRgl = (Test-Path -LiteralPath $rglCopy) -and (Select-String -LiteralPath $rglCopy -SimpleMatch 'Managed Interface deleted.' -Quiet)
    $cleanWd = (Test-Path -LiteralPath $wdCopy) -and (Select-String -LiteralPath $wdCopy -SimpleMatch 'EXIT_PROCESS_DEBUG_EVENT occurred. Detaching...' -Quiet)
    Write-Step "clean exit: rgl $(if ($cleanRgl) { 'yes' } else { 'no' }), watchdog $(if ($cleanWd) { 'yes' } else { 'no' })"

    # --- 10. summary and verdict ------------------------------------------------------------------
    $rows = Read-Results $resultFile
    Write-Host ''
    Write-Host "=== Results ($Profile, run $runId) ===" -ForegroundColor Cyan
    $summaryRow = $null
    foreach ($r in $rows) {
        switch ($r.event) {
            'result' {
                $tag = if ($r.pass) { 'PASS' } else { 'FAIL' }
                $color = if ($r.pass) { 'Green' } else { 'Red' }
                $case = if ($r.case) { " / $($r.case)" } else { '' }
                Write-Host ("  {0}  {1}{2}: expected {3}, actual {4}" -f $tag, $r.test, $case, (Format-Value $r.expected), (Format-Value $r.actual)) -ForegroundColor $color
            }
            'fail' {
                Write-Host ("  FAIL  {0} step {1}: {2}" -f $r.test, $r.step, $r.msg) -ForegroundColor Red
                if ($r.exception) { Write-Host ("        {0}" -f (($r.exception -split "`n")[0])) -ForegroundColor DarkRed }
            }
            'summary' { $summaryRow = $r }
            'unparsed' { Write-Host ("  ????  line {0} is not JSON: {1}" -f $r.line, $r.text) -ForegroundColor Yellow }
            default { Write-Host ("  ....  {0}" -f (($r | ConvertTo-Json -Compress -Depth 5))) -ForegroundColor DarkGray }
        }
    }
    $doneText = if (Test-Path -LiteralPath $doneFile) { (Get-Content -LiteralPath $doneFile -Raw).Trim() } else { $null }
    $failLines = @($rows | Where-Object { $_.event -eq 'fail' -or ($_.event -eq 'result' -and -not $_.pass) }).Count

    $reasons = @()
    if ($timedOut) { $reasons += 'timeout' }
    if ($newCrashes) { $reasons += 'crash dump' }
    if (-not (Test-Path -LiteralPath $resultFile)) { $reasons += 'no result file' }
    if (-not $doneText) { $reasons += 'no done marker' }
    if (-not $summaryRow) { $reasons += 'no summary line' }
    if ($reasons) {
        $exitCode = 2
        $verdict = 'INCOMPLETE (' + ($reasons -join ', ') + ')'
    }
    elseif ([int]$summaryRow.failed -gt 0 -or $doneText -ne 'PASS' -or $failLines -gt 0) {
        $exitCode = 1
        $verdict = 'FAIL'
    }
    else {
        $exitCode = 0
        $verdict = 'PASS'
    }
    if ($killedAfterDone) { Write-Warn 'the game did not quit by itself after the done marker and was stopped' }
    $passed = if ($summaryRow) { $summaryRow.passed } else { '?' }
    $failed = if ($summaryRow) { $summaryRow.failed } else { '?' }
    Write-Host ''
    Write-Step ("verdict {0}: passed {1}, failed {2}, done marker {3}, exit code {4}, run folder {5}" -f `
            $verdict, $passed, $failed, $(if ($doneText) { $doneText } else { 'none' }), $exitCode, $runDir) $(if ($exitCode -eq 0) { 'Green' } else { 'Red' })
    @(
        "run_id=$runId", "profile=$Profile", "tests=$($testList -join ',')", "pid=$($process.Id)", "args=$argsLine",
        "timed_out=$timedOut", "killed_after_done=$killedAfterDone", "crashes=$($newCrashes.Name -join ' ')",
        "clean_rgl=$cleanRgl", "clean_watchdog=$cleanWd", "passed=$passed", "failed=$failed",
        "done=$doneText", "verdict=$verdict", "exit_code=$exitCode"
    ) | Set-Content -LiteralPath (Join-Path $runDir 'summary.txt') -Encoding ascii
}
catch {
    $code = $_.Exception.Data['IronTestExit']
    if ($null -ne $code) { $exitCode = [int]$code } else { $exitCode = 2 }
    if ($exitCode -eq 0) { Write-Step $_.Exception.Message 'Green' }
    else { Write-Step "ERROR: $($_.Exception.Message) (exit code $exitCode)" 'Red' }
}
finally {
    if (-not $DryRun) {
        # Each phase has its own try/catch so one failure never skips the config restore or the module cleanup.
        # Ctrl+C or an error while the game runs: stop it first, otherwise it could rewrite the configs on exit.
        $gameGone = $true
        try {
            if ($launchedAt -and (Test-OwnGameAlive)) { $gameGone = Stop-GameProcesses 'runner interrupted' }
            if (-not $gameGone) {
                Write-Host 'ERROR: a game process of this run is still alive after the kill attempt.' -ForegroundColor Red
                $exitCode = 2
            }
        }
        catch { $gameGone = $false; $exitCode = 2; Write-Host "ERROR: stopping the game failed: $($_.Exception.Message)" -ForegroundColor Red }
        try {
            if ($configsTouched) {
                if (-not (Restore-Configs -KeepMarker:(-not $gameGone))) { $exitCode = 2 }
            }
        }
        catch {
            $exitCode = 2
            Write-Host "ERROR: config restore failed: $($_.Exception.Message). Backups: $bannerlordBackup, $engineBackup; marker $pendingMarker kept." -ForegroundColor Red
        }
        try {
            if ($testModDeployed) {
                if ($KeepTestModule) { Write-Step "kept $testModTarget (-KeepTestModule)" }
                else { Remove-TestModule }
            }
        }
        catch { Write-Host "WARNING: test module cleanup failed: $($_.Exception.Message)" -ForegroundColor Yellow }
    }
}
exit $exitCode
