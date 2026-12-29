#requires -Version 7
param(
    [Parameter(Mandatory)][string] $AssetsFile,
    [Parameter(Mandatory)][string] $Framework,
    [Parameter(Mandatory)][string] $PackageDirectory,
    [Parameter(Mandatory)][string] $PackageVersion,
    [string] $SwashbuckleVersion,
    [string] $FluentValidationVersion
)

$ErrorActionPreference = 'Stop'
$assets = Get-Content -LiteralPath $AssetsFile -Raw | ConvertFrom-Json -AsHashtable
$target = $assets.targets[$Framework]
$cache = @($assets.packageFolders.Keys)[0]
$modern = $Framework -in 'net8.0','net9.0','net10.0'
if (!$SwashbuckleVersion) { $SwashbuckleVersion = if ($modern) { '8.1.4' } else { '7.3.2' } }
$ui = if ($Framework -eq 'net10.0') { '11.0.1' } elseif ($modern) { '10.3.1' } else { '7.3.2' }
$expected = @(
    "Swashbuckle.AspNetCore/$SwashbuckleVersion"
    "Swashbuckle.AspNetCore.SwaggerGen/$SwashbuckleVersion"
    "Swashbuckle.AspNetCore.Swagger/$SwashbuckleVersion"
    "Swashbuckle.AspNetCore.SwaggerUI/$ui"
    'Microsoft.OpenApi/1.6.30'
    'Microsoft.OpenApi.Readers/1.6.30'
)
$packages = @{ 'Bing.Extensions.Swashbuckle' = $Framework }
if ($FluentValidationVersion) {
    $expected += "FluentValidation/$FluentValidationVersion"
    $packages['Bing.Extensions.Swashbuckle.FluentValidation'] = if ($Framework -eq 'net9.0') { 'net8.0' } else { $Framework }
}
foreach ($dependency in $expected) {
    if (!$target.Contains($dependency)) { throw "$Framework missing $dependency" }
}
foreach ($id in $packages.Keys) {
    $entry = "lib/$($packages[$id])/$id.dll"
    if ($entry -notin $target["$id/$PackageVersion"].compile.Keys) { throw "$Framework missing $entry" }
    $file = "$id.$PackageVersion.nupkg"
    $cached = Join-Path $cache "$id/$PackageVersion/$file".ToLowerInvariant()
    $hash = (Get-FileHash -LiteralPath (Join-Path $PackageDirectory $file) -Algorithm SHA256).Hash
    if ($hash -ne (Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash) { throw "SHA256 mismatch for $file" }
    Write-Host "$Framework $entry SHA256($file)=$hash"
}
Write-Host "RESOLVED_PACKAGES_PASS $Framework $expected"
