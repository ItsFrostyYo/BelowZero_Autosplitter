param(
    [string]$BelowZeroGameDir = "C:\Program Files (x86)\Steam\steamapps\common\SubnauticaZero",
    [string]$SubnauticaGameDir = "C:\Program Files (x86)\Steam\steamapps\common\Subnautica",
    [string]$BepInExCoreDir = ""
)

$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "ConsoleSwimspeedMod.csproj"
$releaseDir = Join-Path $PSScriptRoot "Release"

function Build-Game {
    param(
        [string]$Game,
        [string]$GameDir,
        [string]$OutputName
    )

    if (-not (Test-Path -LiteralPath $GameDir)) {
        throw "Game directory not found: $GameDir"
    }

    $referenceDir = Join-Path $GameDir "BepInEx\core"
    if (-not (Test-Path -LiteralPath (Join-Path $referenceDir "BepInEx.dll"))) {
        $referenceDir = $BepInExCoreDir
    }
    if (-not (Test-Path -LiteralPath (Join-Path $referenceDir "BepInEx.dll"))) {
        throw "BepInEx.dll reference not found for $OutputName."
    }

    $outputDir = Join-Path $releaseDir $OutputName
    dotnet build $project `
        --configuration Release `
        --output $outputDir `
        -p:Game=$Game `
        -p:GameDir=$GameDir `
        -p:BepInExCoreDir=$referenceDir `
        -p:DebugSymbols=false `
        -p:DebugType=None

    if ($LASTEXITCODE -ne 0) {
        throw "$OutputName build failed."
    }
}

$defaultBepInExCoreDir = Join-Path $BelowZeroGameDir "BepInEx\core"
if ([string]::IsNullOrWhiteSpace($BepInExCoreDir)) {
    $BepInExCoreDir = $defaultBepInExCoreDir
}

Build-Game -Game "BelowZero" -GameDir $BelowZeroGameDir -OutputName "BelowZero"
Build-Game -Game "Subnautica" -GameDir $SubnauticaGameDir -OutputName "Subnautica"

Get-ChildItem -LiteralPath $releaseDir -Recurse -File |
    Where-Object { $_.Extension -ne ".dll" } |
    Remove-Item -Force

Write-Host "Release builds created in $releaseDir"
