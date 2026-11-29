param([string] $ToolsJar)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$run = [IO.Directory]::CreateTempSubdirectory('kiji-cache-publish-').FullName
$jar = Join-Path $run 'tla2tools.jar'
Write-Output "TLC working directory: $run"
if ($ToolsJar) {
    Copy-Item -LiteralPath $ToolsJar -Destination $jar
} else {
    Invoke-WebRequest -Uri 'https://github.com/tlaplus/tlaplus/releases/download/v1.7.4/tla2tools.jar' -OutFile $jar
}
if ((Get-FileHash -LiteralPath $jar -Algorithm SHA256).Hash -ne '936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88') {
    throw 'Unexpected SHA-256 digest for tla2tools.jar v1.7.4.'
}

function ConvertTo-TraceDiagram([string[]] $Lines, [string] $Invariant) {
    $states = [Collections.Generic.List[object]]::new()
    $start = [Array]::IndexOf($Lines, 'Error: The behavior up to this point is:')
    for ($i = $start + 1; $start -ge 0 -and $i -lt $Lines.Length; $i++) {
        $line = $Lines[$i]
        if ($line -match '^State \d+: <(\S+)') {
            $states.Add([pscustomobject]@{ Action = $Matches[1]; Values = [Collections.Generic.List[string]]::new() })
        } elseif ($states.Count -gt 0 -and $line -match '^/\\ (\w+) = (.*)$') {
            $states[-1].Values.Add("$($Matches[1]) = $($Matches[2])")
        } elseif ($states.Count -gt 0 -and $line -match '^\s+\S') {
            $states[-1].Values[-1] += ' ' + $line.Trim()
        } elseif ($line -ne '') {
            break
        }
    }
    if ($states.Count -lt 2 -or @($states | Where-Object { $_.Values.Count -eq 0 }).Count -gt 0) {
        throw "The TLC trace for $Invariant could not be read; update ConvertTo-TraceDiagram for this TLC output."
    }

    $diagram = @('```mermaid', 'flowchart TD')
    for ($i = 0; $i -lt $states.Count; $i++) {
        $values = foreach ($value in $states[$i].Values) {
            $text = $value -replace '"', '' -replace ' \|-> ', ': ' -replace '[\[\]]', ''
            if ($i -gt 0 -and $states[$i - 1].Values -notcontains $value) { "<b>$text</b>" } else { $text }
        }
        $label = $values -join '<br/>'
        $node = "s$i[`"$label`"]"
        $diagram += if ($i -eq 0) { "    $node" } else { "    s$($i - 1) -->|$($states[$i].Action)| $node" }
    }
    $diagram += "    classDef violated fill:#fdd,stroke:#c00"
    $diagram += "    class s$($states.Count - 1) violated"
    $diagram += '```'
    return $diagram
}

$traces = Join-Path $PSScriptRoot '../../artifacts/models/CachePublish/traces.md'
New-Item -ItemType Directory -Force -Path (Split-Path $traces) | Out-Null
$report = @('# CachePublish counterexamples', '')

Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CachePublish.tla') -Destination $run
Push-Location $run
try {
    $violations = [ordered]@{
        Ordered = $null
        EarlyPublish = 'ManifestPointsToCompleteBundle'
        EarlyCollect = 'ManifestPointsToCompleteBundle'
        NoLease = 'OneWriter'
    }
    foreach ($model in $violations.Keys) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$model.cfg") -Destination $run
        Write-Output "Checking $model.cfg"
        & java -XX:+UseParallelGC -cp $jar tlc2.TLC -workers 1 -config "$model.cfg" CachePublish.tla 2>&1 |
            Tee-Object -FilePath "$model.log"
        $code = $LASTEXITCODE
        $lines = Get-Content -LiteralPath "$model.log"
        $expected = $violations[$model]
        if (-not $expected) {
            if ($code -ne 0 -or $lines -notcontains 'Model checking completed. No error has been found.') {
                throw "$model did not complete successfully (exit $code)."
            }
        } elseif ($code -ne 12 -or $lines -notcontains "Error: Invariant $expected is violated.") {
            throw "$model did not violate $expected (exit $code)."
        } else {
            $report += "## $model.cfg violates $expected", ''
            $report += ConvertTo-TraceDiagram $lines $expected
            $report += ''
        }
    }
} finally {
    Pop-Location
}
Set-Content -LiteralPath $traces -Value $report
if ($env:GITHUB_STEP_SUMMARY) {
    Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $report
}
Write-Output "Counterexample diagrams: $([IO.Path]::GetFullPath($traces))"
Remove-Item -LiteralPath $run -Recurse -Force
