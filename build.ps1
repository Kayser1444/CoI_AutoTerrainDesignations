# Auto Terrain Designations
# Copyright (c) 2026 Kayser
# Licensed under the MIT License.
#
# Unofficial mod for Captain of Industry. Captain of Industry, MaFi Games, and
# related trademarks, code, and assets belong to MaFi Games. This repository is
# intended to contain only original mod code/configuration; if MaFi Games material
# is included by mistake, I intend to correct it promptly upon discovery or notice.
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Package,
    [switch]$CheckPackage,
    [string]$CurrentManagedPath = '',
    [switch]$ReplayLab
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/tools/atd-package.ps1"
$solution = Join-Path $PSScriptRoot 'AutoTerrainDesignations.sln'
$manifestPath = Join-Path $PSScriptRoot 'manifest.json'
$artifactsDir = Join-Path $PSScriptRoot 'artifacts'
$stagingDir = Join-Path $artifactsDir 'package'
$archiveDir = Join-Path $PSScriptRoot 'archive'

if ($CheckPackage) {
    if ($Package -or $ReplayLab) { throw 'CheckPackage requires a normal build and cannot publish a ZIP.' }
    $stagingDir = Join-Path $artifactsDir 'package-check'
} elseif (-not $PSBoundParameters.ContainsKey('Package')) {
    $Package = $Configuration -eq 'Release' -and -not $ReplayLab
}
if ($Package -and $ReplayLab) {
    throw 'The replay lab is for local development and cannot be packaged.'
}

function Assert-ReleaseRegression {
    if ($Package -and $Configuration -eq 'Release') {
        $check = @{}
        if ($CurrentManagedPath) { $check.Managed = $CurrentManagedPath }
        & "$PSScriptRoot/tools/test-release.ps1" -Verify @check
    }
}

Assert-ReleaseRegression
Write-Host "Building AutoTerrainDesignations ($Configuration)..."
$buildArguments = @('-c', $Configuration, "-p:EnableReplayLab=$($ReplayLab.IsPresent)")
if ($CheckPackage) { $buildArguments += '-p:SkipModDeployment=true' }
if ($CurrentManagedPath) {
    $buildArguments += "-p:CaptainIndustryManagedPath=$CurrentManagedPath"
}
dotnet build $solution @buildArguments
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not ($Package -or $CheckPackage)) {
    Write-Host 'Build completed.'
    exit 0
}

# The build may have synchronized English translations. Check again before moving any ZIP.
Assert-ReleaseRegression
if (-not (Test-Path $manifestPath)) {
    throw 'manifest.json was not found.'
}

$manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$packageId = if ($manifest.id) { [string]$manifest.id } else { 'AutoTerrainDesignations' }
$packageVersion = if ($manifest.version) { [string]$manifest.version } else { 'dev' }

$packageRootName = 'AutoTerrainDesignations'
$zipPath = Join-Path $PSScriptRoot ("{0}-{1}.zip" -f $packageId, $packageVersion)
$packageRootDir = Join-Path $stagingDir $packageRootName
$binaryDirectory = Join-Path $PSScriptRoot "bin\$Configuration\net48"
Assert-AtdDependencies $binaryDirectory

New-Item -ItemType Directory -Path $artifactsDir -Force | Out-Null
if (Test-Path -LiteralPath $stagingDir) {
    $resolvedStaging = [System.IO.Path]::GetFullPath($stagingDir)
    $resolvedArtifacts = [System.IO.Path]::GetFullPath($artifactsDir).TrimEnd('\') + '\'
    if (-not $resolvedStaging.StartsWith($resolvedArtifacts, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe staging path.' }
    Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
}
New-Item -ItemType Directory -Path $packageRootDir -Force | Out-Null

$packageInputs = @{}
foreach ($file in 'manifest.json','config.json','Thumbnail.png','changelog.txt','readme.md','LICENSE','assets/KPIE/LICENSE.md') {
    $packageInputs[$file] = Join-Path $PSScriptRoot $file
}
foreach ($file in @($manifest.primary_dlls) + 'Newtonsoft.Json.LICENSE.md') {
    $packageInputs[$file] = Join-Path $binaryDirectory $file
}
foreach ($translation in Get-ChildItem -LiteralPath "$PSScriptRoot/translations" -Filter '*.json' -File) {
    if (!$translation.Name.StartsWith('.') -and $translation.Name -notin 'source.json','template.json') {
        $packageInputs["translations/$($translation.Name)"] = $translation.FullName
    }
}
foreach ($file in $packageInputs.Keys) {
    $destination = Join-Path $packageRootDir $file
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $packageInputs[$file] -Destination $destination -Force
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# ZIP entry names must use forward slashes.  Compress-Archive has historically
# emitted Windows-style backslashes in some host/module combinations, which
# makes the package fail to extract correctly with some Linux archive tools.
$zipStream = [System.IO.MemoryStream]::new()
try {
    $zip = [System.IO.Compression.ZipArchive]::new(
        $zipStream,
        [System.IO.Compression.ZipArchiveMode]::Create,
        $true)
    try {
        Get-ChildItem -Path $stagingDir -File -Recurse | ForEach-Object {
            $entryName = $_.FullName.Substring($stagingDir.Length).TrimStart('\', '/').
                Replace('\', '/').
                Replace([System.IO.Path]::AltDirectorySeparatorChar, '/')
            $entry = $zip.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
            $entryStream = $entry.Open()
            try {
                $sourceStream = [System.IO.File]::OpenRead($_.FullName)
                try {
                    $sourceStream.CopyTo($entryStream)
                }
                finally {
                    $sourceStream.Dispose()
                }
            }
            finally {
                $entryStream.Dispose()
            }
        }
    }
    finally {
        $zip.Dispose()
    }
    Assert-AtdArchive $zipStream $packageInputs
    if ($CheckPackage) {
        Write-Host 'Package check passed in memory. No release ZIP created.'
        return
    }

    # Only archive the previous package once its replacement has passed verification.
    New-Item -ItemType Directory -Path $archiveDir -Force | Out-Null
    foreach ($oldZip in Get-ChildItem -Path $PSScriptRoot -Filter "$packageId-*.zip" -File) {
        Move-Item -LiteralPath $oldZip.FullName -Destination (Join-Path $archiveDir $oldZip.Name) -Force
        Write-Host "Archived: $($oldZip.Name)"
    }
    $output = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
    try { $zipStream.WriteTo($output) } finally { $output.Dispose() }
    $zipStream.Position = 0
    if ((Get-FileHash -LiteralPath $zipPath).Hash -ne (Get-FileHash -InputStream $zipStream).Hash) {
        throw "Written ZIP differs from the verified archive: $zipPath"
    }
}
finally {
    $zipStream.Dispose()
}

Write-Host "Created package: $zipPath"
exit 0
