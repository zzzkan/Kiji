$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$scripts = @(git -C $repository ls-files -- '*.ps1')
if ($LASTEXITCODE) { throw 'git ls-files failed.' }

$failures = @(foreach ($script in $scripts) {
    $tokens = $null
    $problems = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $repository $script), [ref] $tokens, [ref] $problems)
    foreach ($problem in $problems) { "${script}:$($problem.Extent.StartLineNumber): $($problem.Message)" }
})
if ($failures.Count -gt 0) { throw "These PowerShell scripts do not parse:`n$($failures -join "`n")" }

Write-Output "$($scripts.Count) PowerShell scripts parse"
