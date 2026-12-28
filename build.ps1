<#
    Life on Rails  Copyright (C) 2026  Alexhcx
    This program comes with ABSOLUTELY NO WARRANTY; for details type `show w'.
    This is free software, and you are welcome to redistribute it
    under certain conditions.
#>

param(
    [switch]$DebugBuild
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "C# compiler (.NET Framework 4.0 x86) not found at: $csc"
}

$harmonyDll = Join-Path $root "libs\0Harmony.dll"
if (-not (Test-Path $harmonyDll)) {
    throw "0Harmony.dll not found at: $harmonyDll"
}

$distDir = Join-Path $root "dist"
$modsDir = Join-Path $distDir "UnderrailMods"
$libOutDir = Join-Path $modsDir "lib"
$modulesOutDir = Join-Path $modsDir "Modules"
$logsOutDir = Join-Path $modsDir "logs"

New-Item -ItemType Directory -Force -Path $distDir, $modsDir, $libOutDir, $modulesOutDir, $logsOutDir | Out-Null

$optFlags = if ($DebugBuild) { @("/debug+", "/optimize-", "/define:DEBUG") } else { @("/debug-", "/optimize+") }

Write-Host "[1/4] Copying 0Harmony.dll and license files..."
Copy-Item $harmonyDll -Destination (Join-Path $libOutDir "0Harmony.dll") -Force
$harmonyLic = Join-Path $root "libs\0Harmony.LICENSE.txt"
if (Test-Path $harmonyLic) {
    Copy-Item $harmonyLic -Destination (Join-Path $libOutDir "0Harmony.LICENSE.txt") -Force
}
foreach ($licFile in @("LICENSE", "THIRD_PARTY_LICENSES.md")) {
    $srcLic = Join-Path $root $licFile
    if (Test-Path $srcLic) {
        Copy-Item $srcLic -Destination (Join-Path $distDir $licFile) -Force
    }
}

Write-Host "[2/4] Compiling UnderrailModFramework.dll..."
$coreFiles = @(Get-ChildItem (Join-Path $root "src\Core") -Filter "*.cs" | ForEach-Object { $_.FullName })
$coreOut = Join-Path $libOutDir "UnderrailModFramework.dll"
& $csc /nologo /target:library /platform:x86 @optFlags `
    /r:System.dll /r:System.Core.dll /r:System.Runtime.Serialization.dll /r:System.Xml.dll `
    /r:"$harmonyDll" `
    /out:"$coreOut" `
    @coreFiles
if ($LASTEXITCODE -ne 0) { throw "Failed to compile UnderrailModFramework.dll" }

Write-Host "[3/4] Compiling UnderrailModLoader.exe..."
$loaderFiles = @(Get-ChildItem (Join-Path $root "src\Loader") -Filter "*.cs" | ForEach-Object { $_.FullName })
$loaderOut = Join-Path $distDir "UnderrailModLoader.exe"
& $csc /nologo /target:winexe /platform:x86 @optFlags `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Runtime.Serialization.dll `
    /r:"$harmonyDll" /r:"$coreOut" `
    /out:"$loaderOut" `
    @loaderFiles
if ($LASTEXITCODE -ne 0) { throw "Failed to compile UnderrailModLoader.exe" }

# Set IMAGE_FILE_LARGE_ADDRESS_AWARE (0x0020) to match underrail.exe's 4 GB address space
$exeBytes = [System.IO.File]::ReadAllBytes($loaderOut)
$peOffset = [BitConverter]::ToInt32($exeBytes, 0x3C)
$charsOffset = $peOffset + 22
$chars = [BitConverter]::ToUInt16($exeBytes, $charsOffset)
$newChars = [uint16]($chars -bor 0x0020)
$newCharsBytes = [BitConverter]::GetBytes($newChars)
$exeBytes[$charsOffset] = $newCharsBytes[0]
$exeBytes[$charsOffset + 1] = $newCharsBytes[1]
[System.IO.File]::WriteAllBytes($loaderOut, $exeBytes)

Copy-Item (Join-Path $root "src\Loader\UnderrailModLoader.exe.config") `
    -Destination (Join-Path $distDir "UnderrailModLoader.exe.config") -Force

Write-Host "[4/4] Compiling modules in src\Modules\..."
$moduleDirs = Get-ChildItem (Join-Path $root "src\Modules") -Directory
foreach ($mDir in $moduleDirs) {
    $modName = $mDir.Name
    $modCs = @(Get-ChildItem $mDir.FullName -Filter "*.cs" -Recurse | ForEach-Object { $_.FullName })
    if ($modCs.Count -eq 0) { continue }

    $modTargetDir = Join-Path $modulesOutDir $modName
    New-Item -ItemType Directory -Force -Path $modTargetDir | Out-Null
    $modOut = Join-Path $modTargetDir "$modName.dll"

    Write-Host "  -> Compiling module: $modName"
    & $csc /nologo /target:library /platform:x86 @optFlags `
        /r:System.dll /r:System.Core.dll /r:System.Runtime.Serialization.dll `
        /r:"$harmonyDll" /r:"$coreOut" `
        /out:"$modOut" `
        @modCs
    if ($LASTEXITCODE -ne 0) { throw "Failed to compile module $modName" }
}

# The loader scans every module directory, including stale builds from before the rename.
$legacyDir = Join-Path $modulesOutDir "HumanCompanion"
if (Test-Path $legacyDir) {
    foreach ($name in "HumanCompanion.dll", "HumanCompanion.pdb") {
        $artifact = Join-Path $legacyDir $name
        if (Test-Path $artifact) { Remove-Item -LiteralPath $artifact }
    }
    if (-not (Get-ChildItem -LiteralPath $legacyDir -Force)) { Remove-Item -LiteralPath $legacyDir }
}

Write-Host ""
Write-Host "Build completed successfully! Output directory: $distDir"
