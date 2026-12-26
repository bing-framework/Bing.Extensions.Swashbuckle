param(
    [string] $OutputDirectory = 'artifacts/openapi',
    [ValidateSet('Full', 'Reading')]
    [string] $Preset = 'Full',
    [switch] $Swagger2
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [System.IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
Push-Location $taskRoot
try {
    dotnet build samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj -c Release -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Sample build failed.' }
    dotnet run --project samples/Bing.Samples.Api_v10/Bing.Samples.Api_v10.csproj -c Release --no-build --no-launch-profile -- --export-openapi $taskOutput --export-preset $Preset --export-swagger2 $Swagger2.IsPresent.ToString().ToLowerInvariant()
    if ($LASTEXITCODE -ne 0) { throw 'OpenAPI export failed.' }
} finally { Pop-Location }
