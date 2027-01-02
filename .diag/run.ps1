$tool = Join-Path $env:RUNNER_TEMP 'diag'
Copy-Item .diag $tool -Recurse
Push-Location $tool; dotnet build diag.cs -o out | Select-Object -Last 1; Pop-Location
$diag = Join-Path $tool 'out/diag.dll'
"host: $((Get-Command dotnet).Source)"

Set-Content docs/Expose.cs 'static class Expose { [System.Runtime.InteropServices.DllImport("ntdll.dll")] internal static extern sbyte RtlSetProcessPlaceholderCompatibilityMode(sbyte mode); }'
$program = Get-Content docs/Program.cs -Raw
Set-Content docs/Program.cs ($program.Replace('var builder = StaticSite', "if (Environment.GetEnvironmentVariable(`"EXPOSE`") == `"1`") { Expose.RtlSetProcessPlaceholderCompatibilityMode(2); }`nvar builder = StaticSite"))

function Publish($out) {
  $log = dotnet publish docs -c Release -o $out -v d 2>&1 | Out-String
  "  exit $LASTEXITCODE"
  $log -split "`n" | Select-String 'Generated \d+ pages|InvalidOperationException: |error ' | Select-Object -First 2 | ForEach-Object { "  $($_.Line.Trim())" }
}
foreach ($code in 'main', 'fixed') {
  if ($code -eq 'fixed') { git apply .diag/fix.patch; if ($LASTEXITCODE) { throw 'patch' } }
  foreach ($expose in '0', '1') {
    foreach ($case in 'new and edited page', 'directory becomes a file') {
      "=== code=$code exposed=$expose case=$case"
      $env:EXPOSE = $expose
      $out = Join-Path ([IO.Path]::GetTempPath()) "site-$([guid]::NewGuid().ToString('N'))"
      New-Item -ItemType Directory docs/wwwroot/shape/2026 | Out-Null
      Set-Content docs/wwwroot/shape/2026/a.txt 'a'
      Publish $out
      dotnet $diag register $out
      if ($case -like 'new*') {
        New-Item -ItemType Directory docs/content/zz | Out-Null
        Set-Content docs/content/zz/index.md "---`ntitle: ZZ`ndescription: d`norder: 999`nsection: Guides`n---`n`nAdded body."
        Add-Content docs/content/recipes/index.md "`nEdited body."
      } else {
        Remove-Item docs/wwwroot/shape -Recurse
        Set-Content docs/wwwroot/shape 'file'
      }
      Publish $out
      if ($case -like 'new*') {
        "  added page: $(Test-Path $out/docs/zz/index.html), edit published: $([bool](Select-String -Quiet 'Edited body' $out/docs/recipes/index.html))"
      } else { "  file published: $(Test-Path $out/shape -PathType Leaf)" }
      dotnet $diag after $out
      Remove-Item $out -Recurse -Force
      Remove-Item docs/wwwroot/shape, docs/content/zz -Recurse -Force -ErrorAction Ignore
      git checkout -q docs/content
    }
  }
}
exit 0
