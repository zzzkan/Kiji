<#
.DESCRIPTION
Once nuget.org has a package of a version, the version belongs to the build of that package. A rerun
publishes the rest only if it built the same content. A fix gets the next version.
It cannot see a package that nuget.org accepted but does not serve yet. Assert-ReleaseTag.ps1 keeps
another commit from getting this far.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Tag,
    [Parameter(Mandatory)] [string] $Directory,
    [string] $Source = 'https://api.nuget.org/v3/index.json'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-PackageContent([IO.Stream] $Stream) {
    $archive = [IO.Compression.ZipArchive]::new($Stream)
    try {
        # nuget.org signs the packages it receives.
        $archive.Entries | Where-Object FullName -CNE '.signature.p7s' | ForEach-Object { "$($_.FullName) $($_.Crc32)" }
    }
    finally {
        $archive.Dispose()
    }
}

$version = $Tag.Substring(1)
$mainPackage = "Kiji.$version.nupkg"

# The runtime packages first: Kiji's runtime graph names them for every restore.
$packages = @(Get-ChildItem -LiteralPath $Directory -Filter '*.nupkg' | Sort-Object { $_.Name -ceq $mainPackage }, Name)
if (-not $packages -or $packages[-1].Name -cne $mainPackage) { throw "$Directory does not hold $mainPackage." }

$index = Invoke-RestMethod $Source
$download = ($index.resources | Where-Object '@type' -CEQ 'PackageBaseAddress/3.0.0' | Select-Object -First 1).'@id'.TrimEnd('/')

$published = @(foreach ($package in $packages) {
    $name = $package.Name.ToLowerInvariant()
    $id = $name.Substring(0, $name.Length - ".$version.nupkg".Length)
    $response = Invoke-WebRequest "$download/$id/$($version.ToLowerInvariant())/$name" -SkipHttpErrorCheck
    if ($response.StatusCode -eq 404) { continue }
    if ($response.StatusCode -ne 200) { throw "Cannot tell whether $($package.Name) is published: status $($response.StatusCode)." }

    $differences = @(Compare-Object (Get-PackageContent $response.RawContentStream) (Get-PackageContent $package.OpenRead()) -CaseSensitive)
    if ($differences) {
        $files = $differences | ForEach-Object { $_.InputObject -replace ' \d+$' } | Sort-Object -Unique
        throw "$($package.Name) is already published from another build, so nothing was pushed. Release the fix as the next version. Different files: $($files -join ', ')."
    }
    $package.Name
})

foreach ($package in $packages) {
    $file = $package.FullName
    $options = @()
    if ($package.Name -cin $published) {
        # NuGet pushes symbols only after a successful push of their package, where the earlier run may have stopped.
        $file = [IO.Path]::ChangeExtension($file, '.snupkg')
        if (-not (Test-Path -LiteralPath $file)) { continue }
        $options = @('--skip-duplicate')
    }

    dotnet nuget push $file --source $Source @options
    if ($LASTEXITCODE) {
        throw "Cannot push $(Split-Path -Leaf $file). If it was published moments ago, rerun the release when nuget.org serves it."
    }
}
