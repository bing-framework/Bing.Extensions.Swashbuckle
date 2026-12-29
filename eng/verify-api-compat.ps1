#requires -Version 7
param([string] $OutputDirectory = 'artifacts/api-compat')

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$id = 'bing.extensions.swashbuckle'
$baseline = '1.5.4'
$expected = 'BB96E64D873DB3E849F68962708A3A12008BD12763A0C5D27BD03707EB7FD1D3'
# 不复用同版本的本地开发包或 SDK 的增量验证标记。
$run = Join-Path ([IO.Path]::GetFullPath($OutputDirectory, $root)) ([guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run -Force
$file = "$id.$baseline.nupkg"
Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$id/$baseline/$file" -OutFile "$run/$file"
if ((Get-FileHash "$run/$file" -Algorithm SHA256).Hash -ne $expected) {
    throw "Unexpected SHA-256 for the published $file."
}

$project = "$root/src/Bing.Extensions.Swashbuckle/Bing.Extensions.Swashbuckle.csproj"
dotnet pack $project -c Release --artifacts-path "$run/build" -o "$run/packages" `
    -p:EnablePackageValidation=true "-p:PackageValidationBaselinePath=$run/$file" -v:normal *> "$run/validation.log"
if ($LASTEXITCODE) {
    Get-Content "$run/validation.log" -Tail 40
    throw "API compatibility check failed. See $run/validation.log"
}
Write-Host "API_COMPAT_PASS baseline=$baseline sha256=$expected evidence=$run/validation.log"
