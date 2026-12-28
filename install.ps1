<#
    Life on Rails  Copyright (C) 2026  Alexhcx
    This program comes with ABSOLUTELY NO WARRANTY; for details type `show w'.
    This is free software, and you are welcome to redistribute it
    under certain conditions.
#>

param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\Underrail",
    [switch]$OverwriteConfigs
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distDir = Join-Path $root "dist"

if (-not (Test-Path (Join-Path $distDir "UnderrailModLoader.exe")) -or
    -not (Test-Path (Join-Path $distDir "UnderrailMods\Modules\advancedTatics\advancedTatics.dll")) -or
    -not (Test-Path (Join-Path $distDir "UnderrailMods\Modules\CompanionHud\CompanionHud.dll")) -or
    -not (Test-Path (Join-Path $distDir "UnderrailMods\Modules\gunslingerAlly\gunslingerAlly.dll"))) {
    Write-Host "dist\ has not been built yet. Running build.ps1..."
    & (Join-Path $root "build.ps1")
}

if (-not (Test-Path (Join-Path $GameDir "underrail.exe"))) {
    throw "underrail.exe not found at: $GameDir"
}

Write-Host "Installing UnderrailModLoader to: $GameDir"
Copy-Item (Join-Path $distDir "UnderrailModLoader.exe") -Destination $GameDir -Force
Copy-Item (Join-Path $distDir "UnderrailModLoader.exe.config") -Destination $GameDir -Force

$srcMods = Join-Path $distDir "UnderrailMods"
$dstMods = Join-Path $GameDir "UnderrailMods"
New-Item -ItemType Directory -Force -Path (Join-Path $dstMods "lib"), (Join-Path $dstMods "Modules"), (Join-Path $dstMods "logs") | Out-Null

# Copy framework libraries
Copy-Item (Join-Path $srcMods "lib\*") -Destination (Join-Path $dstMods "lib") -Force

# Copy modules while preserving existing config.json files unless -OverwriteConfigs is set
$modDirs = Get-ChildItem (Join-Path $srcMods "Modules") -Directory
foreach ($mDir in $modDirs) {
    if ($mDir.Name -eq "HumanCompanion") { continue }
    $targetModDir = Join-Path $dstMods ("Modules\" + $mDir.Name)
    New-Item -ItemType Directory -Force -Path $targetModDir | Out-Null

    foreach ($file in (Get-ChildItem $mDir.FullName -File)) {
        $dstFile = Join-Path $targetModDir $file.Name
        if ($file.Name -eq "config.json" -and (Test-Path $dstFile) -and (-not $OverwriteConfigs)) {
            Write-Host "  [PRESERVED] $dstFile"
            continue
        }
        Copy-Item $file.FullName -Destination $dstFile -Force
    }
}

# Preserve the old companion settings and retire the duplicate DLL after its replacement is installed.
$legacyDir = Join-Path $dstMods "Modules\HumanCompanion"
$newDir = Join-Path $dstMods "Modules\gunslingerAlly"
if (Test-Path $legacyDir) {
    $oldConfig = Join-Path $legacyDir "config.json"
    if ((Test-Path $oldConfig) -and -not (Test-Path (Join-Path $newDir "config.json"))) {
        Move-Item -LiteralPath $oldConfig -Destination $newDir
    }
    $oldDll = Join-Path $legacyDir "HumanCompanion.dll"
    if (Test-Path $oldDll) { Remove-Item -LiteralPath $oldDll }
    if (-not (Get-ChildItem -LiteralPath $legacyDir -Force)) { Remove-Item -LiteralPath $legacyDir }
}

$registry = Join-Path $dstMods "modules.json"
if (Test-Path $registry) {
    $settings = Get-Content -LiteralPath $registry -Raw -Encoding UTF8 | ConvertFrom-Json
    $legacy = $settings.Modules | Where-Object Id -eq "HumanCompanion"
    if ($legacy) {
        if ($settings.Modules.Id -contains "gunslingerAlly") {
            $settings.Modules = @($settings.Modules | Where-Object Id -ne "HumanCompanion")
        } else {
            $legacy.Id = "gunslingerAlly"
        }
        $settings | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $registry -Encoding UTF8
    }
}

Write-Host ""
Write-Host "Installation complete! underrail.exe was not modified."
Write-Host "Launch the game with mods via: $(Join-Path $GameDir 'UnderrailModLoader.exe')"
