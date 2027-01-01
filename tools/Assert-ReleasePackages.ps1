[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [string] $Directory
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$version = $Tag.Substring(1)
$expected = @(
    'Kiji'
    'Kiji.Runtime.linux-arm64'
    'Kiji.Runtime.linux-x64'
    'Kiji.Runtime.osx-arm64'
    'Kiji.Runtime.osx-x64'
    'Kiji.Runtime.win-arm64'
    'Kiji.Runtime.win-x64'
) | ForEach-Object { "$_ $version" }

$actual = @(foreach ($file in Get-ChildItem -LiteralPath $Directory -Filter '*.nupkg') {
    $archive = [IO.Compression.ZipFile]::OpenRead($file.FullName)
    try {
        $nuspec = $archive.Entries | Where-Object FullName -Like '*.nuspec'
        $reader = [IO.StreamReader]::new($nuspec.Open())
        $metadata = ([xml] $reader.ReadToEnd()).package.metadata
        "$($metadata.id) $($metadata.version)"
    }
    finally {
        $archive.Dispose()
    }
})

$differences = @(Compare-Object $expected $actual -CaseSensitive | ForEach-Object {
    "$($_.SideIndicator -eq '<=' ? 'missing' : 'unexpected') $($_.InputObject)"
})
if ($differences) { throw "$Directory does not hold the packages of ${Tag}: $($differences -join ', ')." }

"$Directory holds the $($expected.Count) packages of $Tag."
