# Copyright (c) 2026 Kayser. Licensed under the MIT License.
#Requires -Version 7.0
param(
    [string]$Source = (Join-Path $PSScriptRoot '../src/ATD.Localization.cs'),
    [string]$Bundle = (Join-Path $PSScriptRoot '../translations/en.json')
)
$ErrorActionPreference = 'Stop'

# PowerShell 7 ships Roslyn. Read decoded C# literals, including multiline
# concatenations, without loading the game or executing the mod.
function Read-LocalizationString($Expression) {
    if ($Expression.Kind() -eq 'StringLiteralExpression') {
        return $Expression.Token.ValueText
    }
    if ($Expression.Kind() -eq 'AddExpression') {
        return (Read-LocalizationString $Expression.Left) + (Read-LocalizationString $Expression.Right)
    }
    throw "Expected a string literal or concatenation at $($Expression.GetLocation())"
}

$tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($Source))
$root = $tree.GetRoot()
if ($root.ContainsDiagnostics) { throw ($tree.GetDiagnostics() -join [Environment]::NewLine) }
$strings = [ordered]@{}
foreach ($node in $root.DescendantNodes()) {
    if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax] -or
        $node.Expression.ToString() -cnotmatch '^Loc\.Str[123]?$') { continue }
    $arguments = $node.ArgumentList.Arguments
    $key = Read-LocalizationString $arguments[0].Expression
    if ($strings.Contains($key)) { throw "Duplicate localization key $key" }
    $strings.Add($key, (Read-LocalizationString $arguments[1].Expression))
}
if (!$strings.Count) { throw "No localization strings found in $Source" }

# Preserve native shortcut entries and any other keys owned outside this file.
$original = [IO.File]::ReadAllText($Bundle)
$entries = ConvertFrom-Json -InputObject $original -NoEnumerate
$seen = [Collections.Generic.HashSet[string]]::new()
$changed = 0
foreach ($entry in $entries) {
    if ($entry -isnot [array] -or $entry.Length -ne 2 -or !$seen.Add($entry[0])) {
        throw "Invalid or duplicate English entry in $Bundle"
    }
    if ($strings.Contains($entry[0]) -and $entry[1] -cne $strings[$entry[0]]) {
        $entry[1] = $strings[$entry[0]]
        $changed++
    }
}
foreach ($key in $strings.Keys) {
    if (!$seen.Contains($key)) {
        $entries += ,@($key, $strings[$key])
        $changed++
    }
}
if ($changed) {
    $json = (ConvertTo-Json -InputObject $entries -Depth 4).Replace("`r`n", "`n") + "`n"
    $temp = "$Bundle.$PID.tmp"
    try {
        [IO.File]::WriteAllText($temp, $json)
        [IO.File]::Move($temp, $Bundle, $true)
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
    Write-Host "Synced $changed English localization entries to translations/en.json"
}
