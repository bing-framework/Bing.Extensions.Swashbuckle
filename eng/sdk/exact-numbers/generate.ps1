param([string] $ArtifactDirectory = 'artifacts/followup-20261203/sdk-precision')
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
Push-Location $taskRoot
try {
    $taskOutput = [IO.Path]::GetFullPath($ArtifactDirectory)
    $taskGenerated = Join-Path $taskOutput 'generated'
    New-Item -ItemType Directory -Force -Path $taskGenerated | Out-Null
    $taskInput = Join-Path $taskRoot 'tests/SdkPrecision.Fixture/numeric.openapi.json'
    $taskMapping = Join-Path $taskRoot 'tests/SdkPrecision.Fixture/mapping.json'
    $taskProjected = Join-Path $taskOutput 'strings.openapi.json'
    & python (Join-Path $PSScriptRoot 'project.py') --input $taskInput --mapping $taskMapping --output $taskProjected --report (Join-Path $taskOutput 'projection.json')
    if ($LASTEXITCODE -ne 0) { throw 'Explicit numeric string projection failed.' }
    $taskTools = & dotnet tool list --tool-path (Join-Path $taskRoot 'artifacts/tools/nswag')
    if ($LASTEXITCODE -ne 0 -or -not ($taskTools -match 'nswag.consolecore\s+14\.7\.1\s')) {
        throw 'This harness requires the existing local NSwag.ConsoleCore 14.7.1; it never installs or upgrades tools.'
    }
    $taskConfig = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'client.nswag.json') -Raw | ConvertFrom-Json -AsHashtable
    $taskConfig.documentGenerator.fromDocument.url = $taskProjected
    $taskConfig.codeGenerators.openApiToCSharpClient.output = Join-Path $taskGenerated 'Client.cs'
    $taskConfig.codeGenerators.openApiToTypeScriptClient.output = Join-Path $taskGenerated 'Client.ts'
    $taskConfigPath = Join-Path $taskOutput 'clients.nswag.json'
    $taskConfig | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
    $taskNswag = Join-Path $taskRoot ('artifacts/tools/nswag/' + $(if ($IsWindows) { 'nswag.exe' } else { 'nswag' }))
    & $taskNswag run $taskConfigPath
    if ($LASTEXITCODE -ne 0) { throw 'NSwag generation failed.' }
    Write-Output "SDK_PRECISION_GENERATED $taskGenerated"
} finally { Pop-Location }
