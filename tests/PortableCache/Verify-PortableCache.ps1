param()
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$logRoot = Join-Path $repository ('artifacts/portable-cache-check/' + [guid]::NewGuid().ToString('N'))
$runRoot = Join-Path $logRoot 'work'
New-Item -ItemType Directory -Path $runRoot | Out-Null
Write-Output "Portable cache verification logs: $logRoot"

try {
    & (Join-Path $PSScriptRoot 'Invoke-PortableCacheScenarios.ps1') -Repository $repository -RunRoot $runRoot
}
catch {
    ($_ | Out-String), $_.ScriptStackTrace | Set-Content -LiteralPath (Join-Path $logRoot 'result.log')
    throw
}
finally {
    $resolvedRoot = Get-Item -LiteralPath $runRoot -Force
    if ($resolvedRoot.Parent.FullName -ne $logRoot -or ($resolvedRoot.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected portable cache workspace: $resolvedRoot"
    }
    foreach ($log in Get-ChildItem -LiteralPath $runRoot -File -Filter '*.log') {
        Move-Item -LiteralPath $log.FullName -Destination $logRoot
    }
    Remove-Item -LiteralPath $resolvedRoot.FullName -Recurse -Force
    if (Test-Path -LiteralPath $runRoot) {
        throw "Portable cache workspace was not removed: $runRoot"
    }
}

'Portable cache verification passed.' | Tee-Object -LiteralPath (Join-Path $logRoot 'result.log')
