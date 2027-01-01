<#
.DESCRIPTION
Run it on a local tag before pushing the tag: nobody can delete a version tag from GitHub.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Tag
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($Tag -cnotmatch '\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-rc\.[1-9][0-9]*)?\z') {
    throw "'$Tag' is not a release tag. Use the form v1.2.3 or v1.2.3-rc.1."
}

$commit = git rev-parse --verify HEAD
if ($LASTEXITCODE) { throw 'HEAD is not a commit.' }
$tagged = git rev-parse --verify --quiet "refs/tags/$Tag^{commit}"
if ($tagged -cne $commit) { throw "$Tag does not point to HEAD, $commit." }

git merge-base --is-ancestor $commit refs/remotes/origin/main
if ($LASTEXITCODE) { throw "$commit is not on origin/main." }

$api = $env:GITHUB_API_URL ? $env:GITHUB_API_URL : 'https://api.github.com'
$headers = $env:GITHUB_TOKEN ? @{ Authorization = "Bearer $env:GITHUB_TOKEN" } : @{}
$response = Invoke-RestMethod "$api/repos/zzzkan/kiji/actions/workflows/ci.yml/runs?head_sha=$commit&per_page=100" -Headers $headers

# A pull_request run tests a merge commit that GitHub makes, not its head_sha.
$run = $response.workflow_runs |
    Where-Object event -CIn 'push', 'workflow_dispatch' |
    Sort-Object run_started_at -Descending |
    Select-Object -First 1
if ($null -eq $run) { throw "CI has not run for $commit." }
if ($run.status -cne 'completed' -or $run.conclusion -cne 'success') {
    throw "CI has not passed for $commit. Attempt $($run.run_attempt) is $($run.status) $($run.conclusion): $($run.html_url)"
}

"$Tag may be released: CI passed for $commit in $($run.html_url)"
