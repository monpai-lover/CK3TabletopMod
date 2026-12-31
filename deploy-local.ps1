[CmdletBinding()]
param(
    [string]$SourceRoot = 'F:\WorldBox New Mod\CK3TabletopMod',
    [string]$DestinationRoot = 'D:\SteamLibrary\steamapps\common\worldbox\Mods\CK3TabletopMod'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $SourceRoot)) {
    throw "Source directory does not exist: $SourceRoot"
}

if (-not (Test-Path -LiteralPath $DestinationRoot)) {
    New-Item -ItemType Directory -Path $DestinationRoot -Force | Out-Null
    Write-Output "Created destination directory: $DestinationRoot"
}

# Remove any accidental compiled DLL/PDB/csproj artifacts from destination root
# (NeoModLoader compiles Code/ directly at runtime; stray DLLs can cause conflicts)
Get-ChildItem -LiteralPath $DestinationRoot -Filter '*.dll' -ErrorAction SilentlyContinue | Remove-Item -Force
Get-ChildItem -LiteralPath $DestinationRoot -Filter '*.pdb' -ErrorAction SilentlyContinue | Remove-Item -Force

# Never leave UnityAssetBuilder, Tools, bin, or obj in the deployed mod folder
foreach ($excludedDir in @('UnityAssetBuilder', 'Tools', 'bin', 'obj')) {
    $excludedPath = Join-Path $DestinationRoot $excludedDir
    if (Test-Path -LiteralPath $excludedPath) {
        Remove-Item -LiteralPath $excludedPath -Recurse -Force
        Write-Output "Removed excluded directory from destination: $excludedDir"
    }
}

$productionDirectories = @(
    'Code',
    'GameResources',
    'WordLibraries',
    'ABPackages',
    'Locales',
    'Data'
)

$productionRootFiles = @(
    'mod.json',
    'default_config.json',
    'icon.png'
)

foreach ($dir in $productionDirectories) {
    $src = Join-Path $SourceRoot $dir
    if (-not (Test-Path -LiteralPath $src)) {
        Write-Warning "Missing source directory (skipped): $dir"
        continue
    }
    $dst = Join-Path $DestinationRoot $dir
    robocopy $src $dst /MIR /XD bin obj .vs /XF *.pdb *.dll *.meta /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed for $dir (exit code $LASTEXITCODE)"
    }
    Write-Output "Mirrored: $dir"
}

foreach ($file in $productionRootFiles) {
    $src = Join-Path $SourceRoot $file
    if (-not (Test-Path -LiteralPath $src)) {
        Write-Warning "Missing source root file (skipped): $file"
        continue
    }
    Copy-Item -LiteralPath $src -Destination (Join-Path $DestinationRoot $file) -Force
    Write-Output "Copied: $file"
}

Write-Output "DEPLOY-DONE -> $DestinationRoot"
exit 0
