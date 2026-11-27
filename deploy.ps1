[CmdletBinding()]
param(
    [ValidateSet("Build", "Install", "Uninstall")]
    [string]$Action = "Install",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    # Game folder. Defaults to BANNERLORD_DIR, then the Steam path used by the csproj.
    [string]$GameDir,
    # Skip the confirmation prompt and deploy even while Bannerlord is running.
    [switch]$Force,
    [switch]$DryRun
)

# Builds src/Ironflesh and copies Module/ to <Game>/Modules/Ironflesh. It only ever writes to that one folder,
# which is our own; it never touches other modules or game files.

$ErrorActionPreference = "Stop"

function Write-Step([string]$Message) {
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Confirm-Action([string]$Question) {
    if ($Force) { return $true }
    $answer = Read-Host "$Question [y/N]"
    return $answer -match '^(y|yes)$'
}

function Assert-GameNotRunning {
    if ($null -eq (Get-Process -Name "Bannerlord*" -ErrorAction SilentlyContinue)) { return }
    if (-not $Force) { throw "Bannerlord is running. Close it before deploying, or pass -Force." }
    Write-Warning "Bannerlord is running; files may be locked."
}

try {
    if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = $env:BANNERLORD_DIR }
    if ([string]::IsNullOrWhiteSpace($GameDir)) { $GameDir = "D:\steam\steamapps\common\Mount & Blade II Bannerlord" }

    $project = Join-Path $PSScriptRoot "src\Ironflesh\Ironflesh.csproj"
    $sourceModule = Join-Path $PSScriptRoot "Module"
    $builtDll = Join-Path $sourceModule "bin\Win64_Shipping_Client\Ironflesh.dll"
    $modulesDir = Join-Path $GameDir "Modules"
    $targetModule = [System.IO.Path]::GetFullPath((Join-Path $modulesDir "Ironflesh"))

    if (-not (Test-Path -LiteralPath $modulesDir -PathType Container)) {
        throw "Game Modules folder not found: $modulesDir (pass -GameDir or set BANNERLORD_DIR)"
    }
    $modulesFull = [System.IO.Path]::GetFullPath($modulesDir).TrimEnd('\') + '\'
    if (-not $targetModule.StartsWith($modulesFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to deploy outside the game Modules folder: $targetModule"
    }

    if ($Action -in "Build", "Install") {
        Write-Step "Building Ironflesh ($Configuration)"
        $dotnetArgs = @("build", $project, "-c", $Configuration, "--nologo", "-p:GameDir=$GameDir")
        if ($DryRun) {
            Write-Host "dotnet $($dotnetArgs -join ' ')"
        }
        else {
            & dotnet @dotnetArgs
            if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
            if (-not (Test-Path -LiteralPath $builtDll -PathType Leaf)) { throw "Built DLL not found: $builtDll" }
            Write-Host "Built: $builtDll" -ForegroundColor Green
        }
    }

    if ($Action -eq "Install") {
        Write-Step "Installing module"
        Write-Host "  From: $sourceModule"
        Write-Host "  To:   $targetModule"
        if ($DryRun) { Write-Host "Dry run: no files were changed."; exit 0 }
        Assert-GameNotRunning
        if (Test-Path -LiteralPath $targetModule) {
            if (-not (Confirm-Action "Replace the existing $targetModule?")) { Write-Host "Cancelled."; exit 0 }
            Remove-Item -LiteralPath $targetModule -Recurse -Force
        }
        New-Item -ItemType Directory -Path $targetModule -Force | Out-Null
        Get-ChildItem -LiteralPath $sourceModule -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $targetModule -Recurse -Force
        }
        Write-Host "Installed to $targetModule" -ForegroundColor Green
    }

    if ($Action -eq "Uninstall") {
        if (-not (Test-Path -LiteralPath $targetModule)) { Write-Host "Not installed: $targetModule"; exit 0 }
        Write-Step "Uninstalling $targetModule"
        if ($DryRun) { Write-Host "Dry run: no files were changed."; exit 0 }
        Assert-GameNotRunning
        if (-not (Confirm-Action "Remove $targetModule?")) { Write-Host "Cancelled."; exit 0 }
        Remove-Item -LiteralPath $targetModule -Recurse -Force
        Write-Host "Removed $targetModule" -ForegroundColor Green
    }

    exit 0
}
catch {
    Write-Host ""
    Write-Host "ERROR: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
