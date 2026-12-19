$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
$taskPreviousFixture = $env:BING_ENUM_SDK_FIXTURE
try {
    $taskOutput = Join-Path $taskRoot 'artifacts/enum-sdk'
    $taskToolPath = Join-Path $taskRoot 'artifacts/tools/nswag'
    New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
    New-Item -ItemType Directory -Force -Path $taskToolPath | Out-Null
    $taskTools = dotnet tool list --tool-path $taskToolPath
    if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect local SDK tools.' }
    if (-not ($taskTools -match 'nswag.consolecore\s+14\.7\.1\s')) {
        dotnet tool update NSwag.ConsoleCore --version 14.7.1 --tool-path $taskToolPath
        if ($LASTEXITCODE -ne 0) { throw 'Unable to install pinned NSwag tool.' }
    }
    $env:BING_ENUM_SDK_FIXTURE = Join-Path $taskOutput 'openapi.json'
    dotnet test tests/Bing.Extensions.Swashbuckle.Tests/Bing.Extensions.Swashbuckle.Tests.csproj -c Release -f net10.0 --filter FullyQualifiedName~Sdk_fixture_has_stable_names_and_values -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Enum fixture generation failed.' }
    $taskExecutable = Join-Path $taskToolPath $(if ($IsWindows) { 'nswag.exe' } else { 'nswag' })
    $taskGenerated = Join-Path $taskOutput 'Models.cs'
    & $taskExecutable openapi2csclient "/input:$env:BING_ENUM_SDK_FIXTURE" "/output:$taskGenerated" /namespace:EnumSdkSmoke /GenerateClientClasses:false /GenerateDtoTypes:true /JsonLibrary:SystemTextJson
    if ($LASTEXITCODE -ne 0) { throw 'NSwag generation failed.' }
    dotnet run --project tests/EnumSdkConsumer/EnumSdkConsumer.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Generated enum consumer failed.' }
} finally {
    $env:BING_ENUM_SDK_FIXTURE = $taskPreviousFixture
    Pop-Location
}
