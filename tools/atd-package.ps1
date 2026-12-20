# Package checks shared by the standalone build and regression runner.
function Assert-AtdDependencies([string]$BinaryDirectory) {
    $root = Split-Path -Parent $PSScriptRoot
    $manifest = Get-Content -Raw -LiteralPath "$root/manifest.json" | ConvertFrom-Json
    $required = '0Harmony.dll','Newtonsoft.Json.dll','AutoTerrainDesignations.dll'
    if (($manifest.primary_dlls -join '/') -cne ($required -join '/')) {
        throw "Expected primary_dlls in load order: $($required -join ', ')"
    }
    foreach ($dll in $required) {
        $identity = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $BinaryDirectory $dll))
        if ("$($identity.Name).dll" -cne $dll) { throw "Unexpected assembly in $dll." }
    }

    # Unity's DLL and the NuGet DLL have the same assembly version. Compare the bytes.
    $package = dotnet msbuild "$root/AutoTerrainDesignations.csproj" -nologo -getProperty:PkgNewtonsoft_Json
    if ($LASTEXITCODE -ne 0 -or !$package) { throw 'Could not locate the restored Newtonsoft.Json package.' }
    $inputs = @{
        'Newtonsoft.Json.dll' = 'lib/net45/Newtonsoft.Json.dll'
        'Newtonsoft.Json.LICENSE.md' = 'LICENSE.md'
    }
    foreach ($file in $inputs.Keys) {
        $original = Join-Path $package $inputs[$file]
        if ((Get-FileHash -LiteralPath "$BinaryDirectory/$file").Hash -ne (Get-FileHash -LiteralPath $original).Hash) {
            throw "$file does not match the restored Newtonsoft.Json package."
        }
    }
}

function Assert-AtdArchive([IO.Stream]$Stream, [hashtable]$Inputs) {
    $Stream.Position = 0
    $zip = [IO.Compression.ZipArchive]::new($Stream, [IO.Compression.ZipArchiveMode]::Read, $true)
    try {
        foreach ($name in 'manifest.json','0Harmony.dll','Newtonsoft.Json.dll','Newtonsoft.Json.LICENSE.md','AutoTerrainDesignations.dll') {
            if (!$zip.GetEntry("AutoTerrainDesignations/$name")) { throw "Missing required ZIP entry: $name" }
        }
        if ($zip.Entries.Count -ne $Inputs.Count) { throw 'Unexpected ZIP entry count.' }
        foreach ($name in $Inputs.Keys) {
            $entry = $zip.GetEntry("AutoTerrainDesignations/$name")
            if (!$entry) { throw "Missing or non-portable ZIP entry: $name" }
            $data = $entry.Open()
            try { $actual = (Get-FileHash -InputStream $data).Hash }
            finally { $data.Dispose() }
            if ($actual -ne (Get-FileHash -LiteralPath $Inputs[$name]).Hash) {
                throw "ZIP entry differs from its build input: $name"
            }
        }
        Write-Host "Verified $($Inputs.Count) ZIP entries against their build inputs."
    } finally { $zip.Dispose() }
}
