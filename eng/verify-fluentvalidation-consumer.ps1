param(
    [ValidateSet('netstandard2.0','netcoreapp3.1','net5.0','net6.0','net8.0','net9.0','net10.0')][string] $Framework = 'net10.0',
    [ValidateSet('11.12.0','12.2.0')][string] $FluentValidationVersion = '11.12.0',
    [switch] $BuildOnly
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
    if ($FluentValidationVersion -eq '12.2.0' -and $Framework -notin 'net8.0','net9.0','net10.0') { throw 'FV12 requires .NET 8 or newer.' }
    $taskProject = 'tests/FluentValidation.PackageConsumer/FluentValidation.PackageConsumer.csproj'
    $taskVersion = dotnet msbuild $taskProject -getProperty:TestPackageVersion -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Unable to read package version.' }
    $taskPackages = [IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts/fv-cache'))
    # 同一版本号的本地候选会变化，只清除本任务的两个包缓存，不影响宿主 NuGet 缓存。
    foreach ($taskId in @('bing.extensions.swashbuckle','bing.extensions.swashbuckle.fluentvalidation')) {
        $taskCache = [IO.Path]::GetFullPath((Join-Path $taskPackages $taskId))
        if ([IO.Path]::GetDirectoryName($taskCache) -ne $taskPackages) { throw 'Unexpected consumer cache path.' }
        if (Test-Path -LiteralPath $taskCache) { Remove-Item -LiteralPath $taskCache -Recurse -Force }
    }
    $taskProperties = @("-p:TargetFrameworks=$Framework", "-p:TestPackageVersion=$taskVersion", "-p:FvConsumerVersion=$FluentValidationVersion")
    dotnet restore $taskProject --configfile tests/FluentValidation.PackageConsumer/NuGet.Config --packages $taskPackages @taskProperties
    if ($LASTEXITCODE -ne 0) { throw 'Adapter package consumer restore failed.' }
    & "$PSScriptRoot/verify-consumer-packages.ps1" -AssetsFile tests/FluentValidation.PackageConsumer/obj/project.assets.json `
        -Framework $Framework -PackageDirectory artifacts/fluentvalidation/packages -PackageVersion $taskVersion `
        -FluentValidationVersion $FluentValidationVersion
    dotnet build $taskProject -c Release -f $Framework --no-restore @taskProperties
    if ($LASTEXITCODE -ne 0) { throw 'Adapter package consumer build failed.' }
    if (!$BuildOnly -and $Framework -ne 'netstandard2.0') {
        dotnet run --project $taskProject -c Release -f $Framework --no-build --no-restore @taskProperties
        if ($LASTEXITCODE -ne 0) { throw 'Adapter package consumer execution failed.' }
    }
    Write-Output "FV_CONSUMER_PASS framework=$Framework fv=$FluentValidationVersion executed=$(!$BuildOnly -and $Framework -ne 'netstandard2.0')"
} finally { Pop-Location }
