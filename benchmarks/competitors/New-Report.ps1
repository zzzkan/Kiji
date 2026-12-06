#Requires -Version 7.4
[CmdletBinding()]
param(
    [string] $Results = (Join-Path $PSScriptRoot 'results'),
    [string] $Output = (Join-Path $PSScriptRoot 'results/report.html')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $middle = [int][math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { $sorted[$middle] } else { ($sorted[$middle - 1] + $sorted[$middle]) / 2 }
}

$rows = foreach ($scenario in 'blog', 'docs') {
    $runs = Get-Content (Join-Path $Results "$scenario.jsonl") | ForEach-Object { $_ | ConvertFrom-Json }
    foreach ($group in $runs | Group-Object generator, size) {
        $first = $group.Group[0]
        $ok = @($group.Group | Where-Object ok)
        [ordered]@{
            scenario = $scenario
            generator = $first.generator
            size = [int]$first.size
            runs = $group.Count
            ok = $ok.Count
            median = if ($ok.Count) { [math]::Round((Get-Median $ok.seconds), 3) } else { $null }
            min = if ($ok.Count) { ($ok.seconds | Measure-Object -Minimum).Minimum } else { $null }
            max = if ($ok.Count) { ($ok.seconds | Measure-Object -Maximum).Maximum } else { $null }
            cpu = if ($ok.Count) { [math]::Round((Get-Median $ok.cpu), 2) } else { $null }
            rss = if ($ok.Count) { [math]::Round((Get-Median $ok.maxRssMb)) } else { $null }
        }
    }
}

$environment = [ordered]@{}
foreach ($line in Get-Content (Join-Path $Results 'docs-environment.txt')) {
    $index = $line.IndexOf(': ')
    if ($index -gt 0) { $environment[$line.Substring(0, $index)] = $line.Substring($index + 2) }
}

$data = [ordered]@{ rows = @($rows); environment = $environment } | ConvertTo-Json -Depth 5 -Compress
$data = $data.Replace('<', '<')
$template = Get-Content -Raw (Join-Path $PSScriptRoot 'report.html')
if (-not $template.Contains('__DATA__')) { throw 'report.html has no __DATA__ placeholder.' }
Set-Content -LiteralPath $Output -Value $template.Replace('__DATA__', $data) -NoNewline
Write-Host "Wrote $Output with $(@($rows).Count) results."
