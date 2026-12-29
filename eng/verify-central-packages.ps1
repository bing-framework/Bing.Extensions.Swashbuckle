#requires -Version 7
$ErrorActionPreference = 'Stop'
# 预期失败的还原需要先按退出码和 NuGet 诊断核对。
$PSNativeCommandUseErrorActionPreference = $false
$root = Split-Path $PSScriptRoot -Parent
$project = "$root/tests/CentralPackageConsumer/CentralPackageConsumer.csproj"
$assets = "$root/tests/CentralPackageConsumer/obj/project.assets.json"
$version = dotnet msbuild $project -nologo -getProperty:Version
if ($LASTEXITCODE) { throw 'Cannot read consumer version.' }
$cache = Join-Path $root "artifacts/cpm/$([guid]::NewGuid().ToString('N').Substring(0, 10))"
$restore = @('restore', $project, '--configfile', "$root/tests/PackageConsumer/NuGet.Config", '--packages', $cache)

# 先验证旧的直接引用确实触发 NU1605，再用正确配置还原并运行相同的宿主。
foreach ($id in 'Swashbuckle.AspNetCore','Swashbuckle.AspNetCore.SwaggerUI') {
    $log = dotnet @restore "-p:TestDowngrade=$id" -p:TargetFrameworks=net8.0
    if (!$LASTEXITCODE) { throw "Expected a downgrade error for $id." }
    $errors = @((Get-Content $assets -Raw | ConvertFrom-Json).logs | Where-Object level -eq 'Error')
    if ($errors.Count -ne 1 -or $errors[0].code -ne 'NU1605' -or $errors[0].libraryId -ne $id) {
        throw "Unexpected restore failure for $id. $log"
    }
    Write-Host "EXPECTED_DOWNGRADE_PASS $id"
}
dotnet @restore
if ($LASTEXITCODE) { throw 'Central package restore failed.' }
dotnet build $project -c Release --no-restore
if ($LASTEXITCODE) { throw 'Central package build failed.' }
foreach ($tfm in 'net8.0','net9.0','net10.0') {
    $generator = if ($tfm -eq 'net9.0') { '9.0.6' } else { '8.1.4' }
    & "$PSScriptRoot/verify-consumer-packages.ps1" -AssetsFile $assets -Framework $tfm `
        -PackageDirectory "$root/artifacts/packages" -PackageVersion $version -SwashbuckleVersion $generator
    dotnet run --project $project -f $tfm -c Release --no-build --no-restore
    if ($LASTEXITCODE) { throw "Central consumer failed on $tfm." }
}
