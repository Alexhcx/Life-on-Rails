param(
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\Underrail",
    [switch]$OverwriteConfigs
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distDir = Join-Path $root "dist"

if (-not (Test-Path (Join-Path $distDir "UnderrailModLoader.exe"))) {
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

Write-Host ""
Write-Host "Installation complete! underrail.exe was not modified."
Write-Host "Launch the game with mods via: $(Join-Path $GameDir 'UnderrailModLoader.exe')"
