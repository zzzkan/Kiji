[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Sdk,
    [switch] $NoBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
dotnet new globaljson --output (Join-Path $repository 'artifacts/package-tests') --sdk-version $Sdk --roll-forward latestFeature --force
if ($LASTEXITCODE) { exit $LASTEXITCODE }

if ($env:KIJI_TEST_TRACE) { New-Item -ItemType File -Force $env:KIJI_TEST_TRACE | Out-Null }
$testArguments = @('test', '-c', 'Release')
if ($NoBuild) { $testArguments += '--no-build' }
$test = Start-Process dotnet -ArgumentList $testArguments -WorkingDirectory $PSScriptRoot -NoNewWindow -PassThru
$null = $test.Handle
if ($env:KIJI_TEST_TRACE) {
    $trace = [IO.StreamReader]::new([IO.FileStream]::new($env:KIJI_TEST_TRACE, 'Open', 'Read', 'ReadWrite'))
    try {
        while (-not $test.HasExited) {
            while ($null -ne ($line = $trace.ReadLine())) { $line }
            Start-Sleep -Milliseconds 500
        }
        while ($null -ne ($line = $trace.ReadLine())) { $line }
    }
    finally {
        $trace.Dispose()
    }
}
$test.WaitForExit()
exit $test.ExitCode
