param([Parameter(Mandatory)][string]$SavePath)
$ErrorActionPreference = 'Stop'
# b640 stores a gzip stream after the 40-byte save header.
$file = [IO.File]::OpenRead((Resolve-Path -LiteralPath $SavePath).Path)
try {
    $file.Position = 40
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($gzip, [Text.Encoding]::Latin1)
    try { $payload = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally { $file.Dispose() }
if (!$payload.Length) { throw 'Empty save payload' }
$source = Get-Content -Raw "$PSScriptRoot/../src/ATD.Notifications.cs"
$ids = [regex]::Matches($source, '\.ID\("([^"]+)"\)') | ForEach-Object { $_.Groups[1].Value }
if (!$ids) { throw 'No notification IDs discovered' }
$found = $ids | Where-Object { $payload.Contains($_) }
if ($found) { throw "Saved ATD notification references found in $SavePath — $($found -join ', ')" }
"PASS – no ATD notification IDs in $SavePath"
