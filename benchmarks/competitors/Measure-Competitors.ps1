#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Work,
    [ValidateSet('blog', 'docs')] [string] $Scenario = 'blog',
    [string[]] $Sizes,
    [ValidateRange(1, 100)] [int] $Runs = 5,
    [string[]] $Generators,
    [int] $TimeoutSeconds = 900,
    [string] $Results = (Join-Path $PSScriptRoot 'results'),
    [switch] $Append
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsLinux) { throw 'The harness runs on Linux: it times with GNU time (/usr/bin/time).' }
if (-not (Test-Path /usr/bin/time)) { throw 'Install GNU time (apt-get install time).' }

$V = [ordered]@{
    Node = '24.22.1'
    Hugo = '0.168.0'
    Douze = '0.5.4'
    DouzeCommit = 'c29a5852486b1c1adcb443b7b8b932dfc8188534'
    BenchCommit = 'fbda1c16fdf9d06bc2a3d785207a05c5c7f3b148'
    Eleventy = '3.1.7'
    EleventyBaseBlog = 'cf0cc1f1b5972d9d7d06b9a0f0488e61839f3207'
    EleventySyntaxHighlight = '5.0.2'
    MarkdownItAnchor = '10.0.0'
    Astro = '7.4.0'
    Jekyll = '4.4.1'
    Minima = '2.5.2'
    BlazorStatic = '1.0.0-beta.17'
    Tint = '0.3.0'
}

$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Work = [IO.Path]::GetFullPath($Work)
if ($Work.StartsWith($repository + '/', [StringComparison]::Ordinal)) {
    throw "Choose a work directory outside the repository, whose MSBuild files would apply to the sites."
}
$tools = Join-Path $Work 'tools'
$rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$sitesSource = Join-Path $PSScriptRoot 'sites'
$sites = Join-Path $Work "sites/$Scenario"
$corpus = Join-Path $Work "corpus/$Scenario"
$douzeSource = Join-Path $Work 'douze'
$comparison = Join-Path $douzeSource 'bench/ssg-comparison/scenarios'

$env:PATH = @("$tools/node/bin", "$tools/gems/bin", $tools, "$tools/douze", $env:PATH) -join ':'
$env:GEM_HOME = "$tools/gems"
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:ASTRO_TELEMETRY_DISABLED = '1'
$env:JEKYLL_ENV = 'production'
$env:JEKYLL_VERSION = $V.Jekyll

function Invoke-In([string] $directory, [scriptblock] $script) {
    Push-Location $directory
    try { & $script } finally { Pop-Location }
}

function Copy-Tree([string] $source, [string] $destination) {
    New-Item -ItemType Directory -Force $destination | Out-Null
    Copy-Item -Recurse -Force (Join-Path $source '*') $destination
}

function Get-GitCommit([string] $url, [string] $commit, [string] $destination) {
    if (Test-Path (Join-Path $destination '.git')) { return }
    git init -q $destination
    Invoke-In $destination { git fetch -q --depth 1 $url $commit; git checkout -q FETCH_HEAD }
}

function Install-Tools {
    New-Item -ItemType Directory -Force $tools, (Join-Path $Work 'corpus') | Out-Null
    foreach ($name in 'Directory.Build.props', 'Directory.Build.targets') {
        Set-Content -LiteralPath (Join-Path $Work $name) -Value '<Project />'
    }
    Set-Content -LiteralPath (Join-Path $Work 'Directory.Packages.props') -Value '<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>'

    if (-not (Test-Path "$tools/node")) {
        Invoke-In $tools {
            curl -fsSL "https://nodejs.org/dist/v$($V.Node)/node-v$($V.Node)-linux-x64.tar.xz" -o node.tar.xz
            tar -xJf node.tar.xz
            Move-Item "node-v$($V.Node)-linux-x64" node
            Remove-Item node.tar.xz
        }
    }
    if (-not (Test-Path "$tools/hugo")) {
        Invoke-In $tools {
            curl -fsSL "https://github.com/gohugoio/hugo/releases/download/v$($V.Hugo)/hugo_extended_$($V.Hugo)_linux-amd64.tar.gz" -o hugo.tar.gz
            tar -xzf hugo.tar.gz hugo
            Remove-Item hugo.tar.gz
        }
    }
    if (-not (Test-Path "$tools/douze/douze")) {
        dotnet tool install Douze --version $V.Douze --tool-path "$tools/douze"
    }
    if (-not (Test-Path "$tools/gems/bin/jekyll")) {
        gem install --no-document jekyll -v $V.Jekyll
        gem install --no-document bundler
    }
    Get-GitCommit 'https://github.com/sebastienros/douze.git' $V.DouzeCommit $douzeSource
    Get-GitCommit 'https://github.com/zachleat/bench-framework-markdown.git' $V.BenchCommit (Join-Path $Work 'bench-framework-markdown')

    $source = if (git -C $repository status --porcelain -- src) { 'uncommitted' } else { git -C $repository rev-parse HEAD:src }
    $feed = Join-Path $Work 'feed'
    $stamp = Join-Path $feed 'source.txt'
    if ($source -eq 'uncommitted' -or -not (Test-Path $stamp) -or (Get-Content -Raw $stamp).Trim() -ne $source) {
        $staleSites = @(Get-ChildItem (Join-Path $Work 'sites') -Directory -Filter 'kiji*' -Depth 1 -ErrorAction Ignore | ForEach-Object FullName)
        Remove-Paths $Work (@('feed', 'packages-kiji') + $staleSites)
        Invoke-In $repository { dotnet pack src/Kiji -c Release -o $feed }
        Set-Content -LiteralPath $stamp -Value $source
    }
}

function Get-KijiVersion {
    $package = Get-ChildItem (Join-Path $Work 'feed') -Filter 'Kiji.*.nupkg' |
        Where-Object { -not $_.Name.StartsWith('Kiji.Runtime.') } | Select-Object -First 1
    $package.Name.Substring('Kiji.'.Length, $package.Name.Length - 'Kiji.'.Length - '.nupkg'.Length)
}

function Get-SiteName { if ($Scenario -eq 'blog') { 'BlogSite' } else { 'DocsSite' } }

function New-KijiSite([string] $directory) {
    if (Test-Path $directory) { return }
    Copy-Tree (Join-Path $sitesSource "$Scenario/kiji") $directory
    $extra = ''
    if ($Scenario -eq 'blog') {
        Copy-Tree (Join-Path $sitesSource 'blog/css') (Join-Path $directory 'css')
        $extra = '<ItemGroup><EmbeddedResource Include="css/*.css" LogicalName="%(Filename)%(Extension)" /></ItemGroup>'
    }
    else {
        Copy-Item (Join-Path $sitesSource 'TintHighlighting.cs') $directory
        $extra = "<ItemGroup><PackageReference Include=`"Tint`" Version=`"$($V.Tint)`" /><PackageReference Include=`"Tint.Grammars`" Version=`"$($V.Tint)`" /><PackageReference Include=`"Tint.Themes`" Version=`"$($V.Tint)`" /></ItemGroup>"
    }
    Set-Content -LiteralPath (Join-Path $directory "$(Get-SiteName).csproj") -Value @"
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <UseCurrentRuntimeIdentifier>true</UseCurrentRuntimeIdentifier>
    <RestorePackagesPath>$Work/packages-kiji</RestorePackagesPath>
    <RestoreAdditionalProjectSources>$Work/feed</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="Kiji" Version="$(Get-KijiVersion)" /></ItemGroup>
  $extra
</Project>
"@
}

function New-BlazorStaticSite([string] $directory) {
    if (Test-Path $directory) { return }
    Copy-Tree (Join-Path $sitesSource "$Scenario/blazorstatic") $directory
    Copy-Item (Join-Path $sitesSource 'appsettings.json') $directory
    New-Item -ItemType Directory -Force (Join-Path $directory 'wwwroot') | Out-Null
    $extra = ''
    if ($Scenario -eq 'blog') {
        Copy-Tree (Join-Path $sitesSource 'blog/css') (Join-Path $directory 'css')
        $extra = '<ItemGroup><EmbeddedResource Include="css/*.css" LogicalName="%(Filename)%(Extension)" /></ItemGroup>'
    }
    else {
        Copy-Item (Join-Path $sitesSource 'TintHighlighting.cs') $directory
        $extra = "<ItemGroup><PackageReference Include=`"Tint`" Version=`"$($V.Tint)`" /><PackageReference Include=`"Tint.Grammars`" Version=`"$($V.Tint)`" /><PackageReference Include=`"Tint.Themes`" Version=`"$($V.Tint)`" /></ItemGroup>"
    }
    Set-Content -LiteralPath (Join-Path $directory "$(Get-SiteName).csproj") -Value @"
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RestorePackagesPath>$Work/packages-blazorstatic</RestorePackagesPath>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="BlazorStatic" Version="$($V.BlazorStatic)" /></ItemGroup>
  $extra
  <ItemGroup><None Remove="output\**" /><Content Remove="output\**" /></ItemGroup>
  <ItemGroup><None Update="Content/**/*;Data/**/*"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None></ItemGroup>
</Project>
"@
}

function Install-BlogSites {
    $samples = Join-Path $Work 'bench-framework-markdown/_markdown-samples'
    if (-not (Test-Path $corpus)) { Copy-Tree $samples $corpus }
    foreach ($name in 'douze', 'douze-warm') {
        if (-not (Test-Path "$sites/$name")) { Copy-Tree (Join-Path $comparison 'douze') "$sites/$name" }
    }
    if (-not (Test-Path "$sites/hugo")) { Copy-Tree (Join-Path $Work 'bench-framework-markdown/hugo/quickstart') "$sites/hugo" }
    if (-not (Test-Path "$sites/eleventy")) {
        Get-GitCommit 'https://github.com/11ty/eleventy-base-blog.git' $V.EleventyBaseBlog "$sites/eleventy"
        Invoke-In "$sites/eleventy" {
            Remove-Item -Recurse -Force .git
            npm ci --no-audit --no-fund
            Get-ChildItem content/blog | Where-Object Name -ne 'blog.11tydata.js' | Remove-Item -Recurse -Force
        }
    }
    if (-not (Test-Path "$sites/astro")) {
        $clone = Join-Path $Work 'astro-source'
        git clone -q --depth 1 --branch "astro@$($V.Astro)" --filter=blob:none --sparse https://github.com/withastro/astro.git $clone
        Invoke-In $clone { git sparse-checkout set examples/blog }
        Copy-Tree (Join-Path $clone 'examples/blog') "$sites/astro"
        Remove-Item -Recurse -Force $clone
        Invoke-In "$sites/astro" {
            npm install --no-audit --no-fund
            npm install --no-audit --no-fund --save-exact "astro@$($V.Astro)"
            Remove-Item -Recurse -Force src/content/blog/*
            $config = (Get-Content -Raw src/content.config.ts).
                Replace('description: z.string(),', "description: z.string().default(''),").
                Replace('pubDate: z.coerce.date(),', "pubDate: z.coerce.date().default(new Date('2022-07-29')),")
            if (-not $config.Contains('default(new Date')) { throw 'The Astro blog schema changed.' }
            Set-Content -LiteralPath src/content.config.ts -Value $config -NoNewline
        }
    }
    if (-not (Test-Path "$sites/jekyll")) {
        jekyll new "$sites/jekyll"
        Invoke-In "$sites/jekyll" {
            $gemfile = (Get-Content Gemfile) -replace '^gem "minima".*', "gem `"minima`", `"$($V.Minima)`"" -replace '^gem "jekyll".*', "gem `"jekyll`", `"$($V.Jekyll)`""
            Set-Content -LiteralPath Gemfile -Value $gemfile
            bundle install
            Remove-Item _posts/*
        }
    }
}

function Install-DocsSites {
    foreach ($size in $Sizes) {
        if (-not (Test-Path "$corpus/$size")) {
            node (Join-Path $comparison 'docs-heavy/generate.mjs') $size "$corpus/$size/pages"
        }
    }
    foreach ($name in 'douze', 'douze-warm', 'hugo', 'eleventy', 'astro', 'astro-warm', 'jekyll', 'jekyll-warm') {
        $source = Join-Path $comparison "docs-heavy/$($name -replace '-warm$', '')"
        if (Test-Path "$sites/$name") { continue }
        Copy-Tree $source "$sites/$name"
        Invoke-In "$sites/$name" {
            switch -Wildcard ($name) {
                'astro*' { npm install --no-audit --no-fund --save-exact "astro@$($V.Astro)" }
                'eleventy' {
                    npm init -y | Out-Null
                    npm pkg set type=module
                    npm install --no-audit --no-fund --save-exact "@11ty/eleventy@$($V.Eleventy)" "@11ty/eleventy-plugin-syntaxhighlight@$($V.EleventySyntaxHighlight)" "markdown-it-anchor@$($V.MarkdownItAnchor)"
                }
                'jekyll*' { bundle install }
            }
        }
    }
}

function Install-DotNetSites([Collections.Specialized.OrderedDictionary] $generators) {
    $site = Get-SiteName
    foreach ($name in @($generators.Keys) -like 'kiji*') {
        New-KijiSite "$sites/$name"
        Initialize-Run "$sites/$name" $generators[$name] $Sizes[0]
        Invoke-In "$sites/$name" { dotnet publish -c Release -o dist | Out-Null }
    }
    foreach ($name in @($generators.Keys) -like 'blazorstatic*') {
        New-BlazorStaticSite "$sites/$name"
        Initialize-Run "$sites/$name" $generators[$name] $Sizes[0]
        Invoke-In "$sites/$name" { dotnet build -c Release | Out-Null }
    }
    if (-not (Test-Path "$sites/kiji-gen/bin/Release/net10.0/$rid/$site.dll")) { throw 'The Kiji site did not build.' }
}

function Remove-Paths([string] $directory, [string[]] $paths) {
    foreach ($path in $paths) {
        $full = if ([IO.Path]::IsPathRooted($path)) { $path } else { Join-Path $directory $path }
        if (Test-Path $full) { Remove-Item -Recurse -Force $full }
    }
}

function Get-Generators {
    $site = Get-SiteName
    $kijiExec = "dotnet exec --runtimeconfig obj/Release/net10.0/$rid/kiji/publish.runtimeconfig.json bin/Release/net10.0/$rid/$site.dll"
    $blazorUrls = @{ ASPNETCORE_URLS = 'http://127.0.0.1:5077' }
    $hugoCache = Join-Path $HOME '.cache/hugo_cache'
    if ($Scenario -eq 'blog') {
        $kijiClean = @('dist', '.kiji')
        [ordered]@{
            'douze' = @{ Content = '_content/blog'; Clean = '_site', '.douze'; Command = 'douze --no-cache -q'; Out = '_site'; Pages = 'blog/*/index.html' }
            'douze-warm' = @{ Content = '_content/blog'; Clean = '_site', '.douze'; Command = 'douze -q'; Out = '_site'; Pages = 'blog/*/index.html'; Warm = $true }
            'hugo' = @{ Content = 'content/posts'; Clean = 'public', 'resources/_gen', '.hugo_build.lock', $hugoCache; Command = 'hugo --quiet'; Out = 'public'; Pages = 'posts/*/index.html' }
            'eleventy' = @{ Content = 'content/blog'; Clean = '_site', '.cache', 'node_modules/.cache'; Command = 'npx @11ty/eleventy --quiet'; Out = '_site'; Pages = 'blog/*/index.html' }
            'astro' = @{ Content = 'src/content/blog'; Clean = 'dist', '.astro', 'node_modules/.astro', 'node_modules/.vite'; Command = 'npx astro build --silent'; Out = 'dist'; Pages = 'blog/*/index.html' }
            'jekyll' = @{ Content = '_posts'; Prefix = '2022-07-29-'; Clean = '_site', '.jekyll-cache', '.sass-cache'; Command = 'bundle exec jekyll build --quiet'; Out = '_site'; Pages = '2022/07/29/*.html' }
            'kiji' = @{ Content = 'content/blog'; Clean = $kijiClean; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'blog/*/index.html' }
            'kiji-compile' = @{ Content = 'content/blog'; Touch = 'Program.cs'; Clean = $kijiClean; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'blog/*/index.html' }
            'kiji-clean' = @{ Content = 'content/blog'; Clean = 'dist', '.kiji', 'bin', 'obj'; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'blog/*/index.html' }
            'kiji-gen' = @{ Content = 'content/blog'; Clean = $kijiClean; Command = $kijiExec; Out = 'dist'; Pages = 'blog/*/index.html' }
            'kiji-warm' = @{ Content = 'content/blog'; Clean = $kijiClean; Command = $kijiExec; Out = 'dist'; Pages = 'blog/*/index.html'; Warm = $true }
            'blazorstatic' = @{ Content = 'Content/Blog'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'blog/*.html'; Exclude = 'index.html'; Env = $blazorUrls }
            'blazorstatic-compile' = @{ Content = 'Content/Blog'; Touch = 'Program.cs'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'blog/*.html'; Exclude = 'index.html'; Env = $blazorUrls }
            'blazorstatic-clean' = @{ Content = 'Content/Blog'; Clean = 'output', 'bin', 'obj'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'blog/*.html'; Exclude = 'index.html'; Env = $blazorUrls }
            'blazorstatic-gen' = @{ Content = 'Content/Blog'; Mirror = 'bin/Release/net10.0'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = "dotnet bin/Release/net10.0/$site.dll"; Out = 'output'; Pages = 'blog/*.html'; Exclude = 'index.html'; Env = $blazorUrls }
        }
    }
    else {
        $kijiClean = @('dist', '.kiji')
        $styled = '<span style="color:#'
        [ordered]@{
            'douze' = @{ Content = '_content/docs'; Data = '_data'; Clean = '_site', '.douze'; Command = 'douze --no-cache -q'; Out = '_site'; Pages = 'docs/*/index.html'; Token = '<span style="--0:#' }
            'douze-warm' = @{ Content = '_content/docs'; Data = '_data'; Clean = '_site', '.douze'; Command = 'douze -q'; Out = '_site'; Pages = 'docs/*/index.html'; Token = '<span style="--0:#'; Warm = $true }
            'hugo' = @{ Content = 'content/docs'; Data = 'data'; Clean = 'public', 'resources/_gen', '.hugo_build.lock', $hugoCache; Command = 'hugo --quiet'; Out = 'public'; Pages = 'docs/*/index.html'; Token = $styled }
            'eleventy' = @{ Content = 'content/docs'; Data = '_data'; Clean = '_site', '.cache', 'node_modules/.cache'; Command = 'npx @11ty/eleventy --quiet'; Out = '_site'; Pages = 'docs/*/index.html'; Token = '<span class="token ' }
            'astro' = @{ Content = 'src/content/docs'; Data = 'src/data'; Clean = 'dist', '.astro', 'node_modules/.astro', 'node_modules/.vite'; Command = 'npx astro build --silent'; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled }
            'astro-warm' = @{ Content = 'src/content/docs'; Data = 'src/data'; Clean = 'dist', '.astro', 'node_modules/.astro', 'node_modules/.vite'; Command = 'npx astro build --silent'; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled; Warm = $true }
            'jekyll' = @{ Content = 'docs'; Data = '_data'; Clean = '_site', '.jekyll-cache', '.sass-cache', '.jekyll-metadata'; Command = 'bundle exec jekyll build --quiet'; Out = '_site'; Pages = 'docs/*/index.html'; Token = '<span class="(k|kd|kn|kt|nt|nb|nx|nf|nc|na|nv|s|s1|s2|p|o|c|c1|mi)">' }
            'jekyll-warm' = @{ Content = 'docs'; Data = '_data'; Clean = '_site', '.jekyll-cache', '.sass-cache', '.jekyll-metadata'; Command = 'bundle exec jekyll build --quiet --incremental'; Out = '_site'; Pages = 'docs/*/index.html'; Token = '<span class="(k|kd|kn|kt|nt|nb|nx|nf|nc|na|nv|s|s1|s2|p|o|c|c1|mi)">'; Warm = $true }
            'kiji' = @{ Content = 'content/docs'; Data = 'data'; Clean = $kijiClean; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled }
            'kiji-compile' = @{ Content = 'content/docs'; Data = 'data'; Touch = 'Program.cs'; Clean = $kijiClean; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled }
            'kiji-clean' = @{ Content = 'content/docs'; Data = 'data'; Clean = 'dist', '.kiji', 'bin', 'obj'; Command = 'dotnet publish -c Release -o dist'; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled }
            'kiji-gen' = @{ Content = 'content/docs'; Data = 'data'; Clean = $kijiClean; Command = $kijiExec; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled }
            'kiji-warm' = @{ Content = 'content/docs'; Data = 'data'; Clean = $kijiClean; Command = $kijiExec; Out = 'dist'; Pages = 'docs/*/index.html'; Token = $styled; Warm = $true }
            'blazorstatic' = @{ Content = 'Content/Docs'; Data = 'Data'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'docs/*.html'; Token = $styled; Env = $blazorUrls }
            'blazorstatic-compile' = @{ Content = 'Content/Docs'; Data = 'Data'; Touch = 'Program.cs'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'docs/*.html'; Token = $styled; Env = $blazorUrls }
            'blazorstatic-clean' = @{ Content = 'Content/Docs'; Data = 'Data'; Clean = 'output', 'bin', 'obj'; Command = 'dotnet run -c Release'; Out = 'output'; Pages = 'docs/*.html'; Token = $styled; Env = $blazorUrls }
            'blazorstatic-gen' = @{ Content = 'Content/Docs'; Data = 'Data'; Mirror = 'bin/Release/net10.0'; Clean = 'output', 'bin/Release/net10.0/Content'; Command = "dotnet bin/Release/net10.0/$site.dll"; Out = 'output'; Pages = 'docs/*.html'; Token = $styled; Env = $blazorUrls }
        }
    }
}

function Initialize-Run([string] $directory, [hashtable] $generator, [int] $size) {
    Remove-Paths $directory $generator.Clean
    $content = Join-Path $directory $generator.Content
    New-Item -ItemType Directory -Force $content | Out-Null
    if ($Scenario -eq 'blog') {
        Get-ChildItem $content -Filter '*.md' | Remove-Item -Force
        $prefix = if ($generator.ContainsKey('Prefix')) { $generator.Prefix } else { '' }
        foreach ($file in Get-ChildItem "$corpus/$size" -Filter '*.md') {
            Copy-Item $file.FullName (Join-Path $content "$prefix$($file.Name)")
        }
    }
    else {
        Get-ChildItem $content -Filter 'page-*.md' | Remove-Item -Force
        Copy-Item "$corpus/$size/pages/*.md" $content
        $data = Join-Path $directory $generator.Data
        New-Item -ItemType Directory -Force $data | Out-Null
        Copy-Item "$corpus/$size/sidebar.json" $data
    }
    if ($generator.ContainsKey('Touch')) { (Get-Item (Join-Path $directory $generator.Touch)).LastWriteTimeUtc = [DateTime]::UtcNow }
    if ($generator.ContainsKey('Mirror')) {
        foreach ($folder in @($generator.Content) + @(if ($generator.ContainsKey('Data')) { $generator.Data })) {
            $target = Join-Path $directory $generator.Mirror $folder
            Remove-Paths $directory $target
            Copy-Tree (Join-Path $directory $folder) $target
        }
    }
}

function Invoke-Timed([string] $directory, [hashtable] $generator, [string] $log) {
    $timeFile = "$log.time"
    $start = [Diagnostics.ProcessStartInfo]::new('/usr/bin/time')
    foreach ($argument in '-f', '%U %S %M', '-o', $timeFile, '/bin/sh', '-c', "exec $($generator.Command) > '$log' 2>&1") {
        $start.ArgumentList.Add($argument)
    }
    $start.WorkingDirectory = $directory
    if ($generator.ContainsKey('Env')) { foreach ($key in $generator.Env.Keys) { $start.Environment[$key] = $generator.Env[$key] } }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    $timedOut = -not $process.WaitForExit($TimeoutSeconds * 1000)
    if ($timedOut) { $process.Kill($true); $process.WaitForExit() }
    $watch.Stop()
    $usage = if (Test-Path $timeFile) { ((Get-Content $timeFile | Select-Object -Last 1) -split ' ') } else { @('0', '0', '0') }
    [ordered]@{
        seconds = [math]::Round($watch.Elapsed.TotalSeconds, 3)
        cpu = [math]::Round([double]$usage[0] + [double]$usage[1], 2)
        maxRssMb = [math]::Round([double]$usage[2] / 1024, 1)
        exit = if ($timedOut) { 124 } else { $process.ExitCode }
    }
}

function Get-PageFiles([string] $out, [string] $pattern) {
    $parts = $pattern -split '/\*/'
    if ($parts.Count -eq 2) {
        $parent = Join-Path $out $parts[0]
        if (-not (Test-Path $parent)) { return }
        foreach ($directory in [IO.Directory]::EnumerateDirectories($parent)) {
            $file = Join-Path $directory $parts[1]
            if ([IO.File]::Exists($file)) { $file }
        }
        return
    }
    $directory = Join-Path $out ([IO.Path]::GetDirectoryName($pattern))
    if (Test-Path $directory) { [IO.Directory]::EnumerateFiles($directory, [IO.Path]::GetFileName($pattern)) }
}

function Measure-Output([string] $directory, [hashtable] $generator, [int] $size) {
    $out = Join-Path $directory $generator.Out
    $pages = @(Get-PageFiles $out $generator.Pages)
    if ($generator.ContainsKey('Exclude')) { $pages = @($pages | Where-Object { [IO.Path]::GetFileName($_) -ne $generator.Exclude }) }
    $html = if (Test-Path $out) { @([IO.Directory]::EnumerateFiles($out, '*.html', [IO.SearchOption]::AllDirectories)).Count } else { 0 }
    $result = [ordered]@{ html = $html; pages = $pages.Count }
    $ok = $pages.Count -eq $size
    if ($Scenario -eq 'docs') {
        $token = [regex]::new($generator.Token)
        $highlighted = 0
        $ids = 0
        foreach ($page in $pages) {
            $text = [IO.File]::ReadAllText($page)
            if ($token.IsMatch($text)) { $highlighted++ }
            if ($text.Contains('<h2 id="')) { $ids++ }
        }
        $result.highlighted = $highlighted
        $result.ids = $ids
        $ok = $ok -and $highlighted -eq $size -and $ids -eq $size
    }
    $result.ok = $ok
    $result
}

function Write-Environment([string] $path) {
    $cpu = (Get-Content /proc/cpuinfo | Where-Object { $_ -like 'model name*' } | Select-Object -First 1) -replace '^model name\s*:\s*', ''
    $memory = [math]::Round(((Get-Content /proc/meminfo | Select-Object -First 1) -replace '\D', '') / 1MB, 1)
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add("date: $([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ'))")
    $lines.Add("cpu: $cpu, $([Environment]::ProcessorCount) logical processors, $memory GB")
    $lines.Add("kernel: $(uname -sr)")
    $lines.Add("dotnet: $(dotnet --version)")
    $lines.Add("node: $(node --version)")
    $lines.Add("ruby: $(ruby --version)")
    $lines.Add("hugo: $(hugo version)")
    $lines.Add("douze: $(douze --version)")
    $lines.Add("kiji: $(Get-KijiVersion) from $(git -C $repository rev-parse HEAD)$(if (git -C $repository status --porcelain -- src) { ' with uncommitted changes' })")
    foreach ($entry in $V.GetEnumerator()) { $lines.Add("pinned $($entry.Key): $($entry.Value)") }
    Set-Content -LiteralPath $path -Value $lines
}

function Write-Report([string] $jsonl, [string] $markdown) {
    $rows = Get-Content $jsonl | ForEach-Object { $_ | ConvertFrom-Json }
    $median = { param([double[]] $values) $sorted = @($values | Sort-Object); $n = $sorted.Count; if ($n % 2) { $sorted[($n - 1) / 2] } else { ($sorted[$n / 2 - 1] + $sorted[$n / 2]) / 2 } }
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('| Size | Generator | Median s | Min s | Max s | OK runs | CPU s (median) | CPU / wall | Peak RSS MB (median) | Pages |')
    $lines.Add('|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|')
    foreach ($group in $rows | Group-Object size, generator | Sort-Object { [int]$_.Group[0].size }, { [double](& $median ([double[]]@($_.Group.seconds))) }) {
        $first = $group.Group[0]
        $ok = @($group.Group | Where-Object ok)
        if ($ok.Count -eq 0) {
            $lines.Add("| $($first.size) | $($first.generator) | failed | | | 0/$($group.Count) | | | | $($first.pages) |")
            continue
        }
        $wall = & $median ([double[]]@($ok.seconds))
        $cpu = & $median ([double[]]@($ok.cpu))
        $rss = & $median ([double[]]@($ok.maxRssMb))
        $lines.Add(('| {0} | {1} | {2:F3} | {3:F3} | {4:F3} | {5}/{6} | {7:F2} | {8:F2} | {9:F0} | {10} |' -f
            $first.size, $first.generator, $wall, ($ok.seconds | Measure-Object -Minimum).Minimum, ($ok.seconds | Measure-Object -Maximum).Maximum,
            $ok.Count, $group.Count, $cpu, ($cpu / $wall), $rss, $first.pages))
    }
    Set-Content -LiteralPath $markdown -Value $lines
}

$Sizes = if ($Sizes) { @($Sizes | ForEach-Object { $_ -split ',' } | ForEach-Object { [int]::Parse($_, [Globalization.CultureInfo]::InvariantCulture) }) } elseif ($Scenario -eq 'blog') { 1000, 4000 } else { 1000, 4000, 16000 }

Install-Tools
if ($Scenario -eq 'blog') { Install-BlogSites } else { Install-DocsSites }
$all = Get-Generators
Install-DotNetSites $all
$selected = if ($Generators) { @($Generators | ForEach-Object { $_ -split "," }) } else { @($all.Keys) }
foreach ($name in $selected) { if (-not $all.Contains($name)) { throw "Unknown generator '$name' for $Scenario." } }

New-Item -ItemType Directory -Force $Results | Out-Null
$logs = Join-Path $Work "logs/$Scenario"
New-Item -ItemType Directory -Force $logs | Out-Null
$jsonl = Join-Path $Results "$Scenario.jsonl"
if (-not $Append -or -not (Test-Path $jsonl)) {
    Set-Content -LiteralPath $jsonl -Value $null -NoNewline
    Write-Environment (Join-Path $Results "$Scenario-environment.txt")
}

$failed = [Collections.Generic.HashSet[string]]::new()
foreach ($size in $Sizes) {
    $active = @($selected | Where-Object { -not $failed.Contains($_) })
    foreach ($name in $active) {
        $generator = $all[$name]
        $directory = Join-Path $sites $name
        Initialize-Run $directory $generator $size
        $warmup = Invoke-Timed $directory $generator (Join-Path $logs "$name-$size-warmup.log")
        Write-Host "[$Scenario $size] $name warmup $($warmup.seconds) s, exit $($warmup.exit)"
    }
    for ($run = 1; $run -le $Runs; $run++) {
        $offset = ($run - 1) % $active.Count
        foreach ($name in @($active[$offset..($active.Count - 1)]) + @(if ($offset) { $active[0..($offset - 1)] })) {
            if ($failed.Contains($name)) { continue }
            $generator = $all[$name]
            $directory = Join-Path $sites $name
            if (-not $generator.ContainsKey('Warm')) { Initialize-Run $directory $generator $size }
            $timing = Invoke-Timed $directory $generator (Join-Path $logs "$name-$size-$run.log")
            $output = Measure-Output $directory $generator $size
            $record = [ordered]@{ scenario = $Scenario; generator = $name; size = $size; run = $run }
            foreach ($part in $timing, $output) { foreach ($entry in $part.GetEnumerator()) { $record[$entry.Key] = $entry.Value } }
            Add-Content -LiteralPath $jsonl -Value ($record | ConvertTo-Json -Compress)
            Write-Host "[$Scenario $size] run $run $name $($timing.seconds) s, cpu $($timing.cpu) s, $($timing.maxRssMb) MB, pages $($output.pages), ok $($output.ok)"
            if (-not $output.ok) { [void]$failed.Add($name) }
        }
    }
}

Write-Report $jsonl (Join-Path $Results "$Scenario.md")
Get-Content (Join-Path $Results "$Scenario.md")
