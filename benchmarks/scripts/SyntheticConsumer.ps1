function Write-BuildIsolation([string] $directory) {
    '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>' | Set-Content -LiteralPath (Join-Path $directory 'Directory.Build.props')
    '<Project />' | Set-Content -LiteralPath (Join-Path $directory 'Directory.Build.targets')
    '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>' | Set-Content -LiteralPath (Join-Path $directory 'Directory.Packages.props')
}

function New-SyntheticSite([string] $repository, [string] $corpus, [string] $site) {
    New-Item -ItemType Directory -Path $site | Out-Null
    foreach ($directory in @('contents', 'wwwroot')) { Copy-Item -LiteralPath (Join-Path $corpus $directory) -Destination $site -Recurse }
    $sources = Join-Path $repository 'benchmarks/Kiji.SyntheticSite'
    foreach ($source in Get-ChildItem -LiteralPath $sources -Filter '*.cs' -File -Recurse | Where-Object FullName -NotMatch '[\\/](bin|obj|Harness)[\\/]') {
        $target = Join-Path $site ([IO.Path]::GetRelativePath($sources, $source.FullName))
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath $source.FullName -Destination $target
    }
}

function New-PackagedSite([string] $repository, [string] $corpus, [string] $site, [string] $package, [string] $restoreDirectory) {
    New-SyntheticSite $repository $corpus $site
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $reader = [IO.StreamReader]::new(@($archive.Entries | Where-Object FullName -Like '*.nuspec')[0].Open())
        try { $version = ([xml] $reader.ReadToEnd()).package.metadata.version } finally { $reader.Dispose() }
    } finally { $archive.Dispose() }
    $feed = Join-Path $site 'feed'
    New-Item -ItemType Directory -Path $feed | Out-Null
    Copy-Item -LiteralPath $package -Destination (Join-Path $feed "Kiji.$version.nupkg")
    Get-ChildItem -LiteralPath (Split-Path $package) -Filter "Kiji.Runtime.*.$version.nupkg" | Copy-Item -Destination $feed
    $feedXml = [Security.SecurityElement]::Escape($feed)
    $restoreXml = [Security.SecurityElement]::Escape($restoreDirectory)
    "<configuration><packageSources><clear /><add key='local' value='$feedXml' /><add key='nuget' value='https://api.nuget.org/v3/index.json' /></packageSources></configuration>" | Set-Content -LiteralPath (Join-Path $site 'NuGet.Config')
    "<Project Sdk='Microsoft.NET.Sdk.Razor'><PropertyGroup><OutputType>Exe</OutputType><UseCurrentRuntimeIdentifier>true</UseCurrentRuntimeIdentifier><AssemblyName>Kiji.SyntheticSite</AssemblyName><RootNamespace>Kiji.SyntheticSite</RootNamespace><RestorePackagesPath>$restoreXml</RestorePackagesPath></PropertyGroup><ItemGroup><PackageReference Include='Kiji' Version='$version' /></ItemGroup></Project>" | Set-Content -LiteralPath (Join-Path $site 'Site.csproj')
}

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    ($sorted[[Math]::Floor(($sorted.Count - 1) / 2)] + $sorted[[Math]::Floor($sorted.Count / 2)]) / 2
}
