[CmdletBinding()]
param(
    [string] $Project = 'docs',
    [string] $Url = 'http://127.0.0.1:8080',
    [string] $Page = '/docs/getting-started/',
    [string] $Screenshot
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($IsMacOS -and $env:GITHUB_ACTIONS -eq 'true') {
    Write-Output "Skipped: dotnet watch stalls GitHub's macOS runners; see tests/Kiji.PackageTests/README.md."
    return
}

$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$driver = Join-Path $repository 'tests/VerifySite/dev-server.ps1'

function Get-Status([string] $path) {
    try { [int](Invoke-WebRequest -Uri "$Url$path" -TimeoutSec 10 -SkipHttpErrorCheck).StatusCode } catch { 0 }
}

Push-Location $repository
try {
    if ((Get-Status '/') -ne 0) { throw "$Url already answers before the driver starts a server; pass another -Url." }
    try {
        & $driver start $Project $Url
        & $driver doctor $Project $Url
        $status = Get-Status $Page
        if ($status -ne 200) { throw "GET $Url$Page returned $status from the server the driver started." }
        if ($Screenshot) {
            & node (Join-Path $repository 'tests/VerifySite/screenshot.mjs') "$Url$Page" $Screenshot
            if ($LASTEXITCODE) { throw "screenshot.mjs failed on $Url$Page with exit code $LASTEXITCODE." }
            if (-not (Test-Path -LiteralPath $Screenshot)) { throw "screenshot.mjs did not write $Screenshot." }
        }
    }
    finally {
        & $driver stop $Project $Url
    }
    if ((Get-Status '/') -ne 0) { throw "$Url still answers after stop: the driver left a process serving the site." }
}
finally {
    Pop-Location
}

Write-Output 'verify-site driver verification passed'
