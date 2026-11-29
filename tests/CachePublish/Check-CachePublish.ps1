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
        }
    }
} finally {
    Pop-Location
}
Remove-Item -LiteralPath $run -Recurse -Force
