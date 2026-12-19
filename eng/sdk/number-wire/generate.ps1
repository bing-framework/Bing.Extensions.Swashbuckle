param(
    [string] $ArtifactDirectory = 'artifacts/continuation-20261203/sdk-number',
    [string] $InputDocument = 'tests/SdkNumber.Fixture/numeric.openapi.json'
)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
Push-Location $taskRoot
try {
    $taskOutput = [IO.Path]::GetFullPath($ArtifactDirectory)
    $taskAllowedRoots = @('artifacts/continuation-20261203/sdk-number', 'artifacts/sdk-extension-20261204', 'artifacts/sdk-dotted-path-20261204')
    $taskIsAllowed = $false
    foreach ($taskRelative in $taskAllowedRoots) {
        $taskAllowed = [IO.Path]::GetFullPath((Join-Path $taskRoot $taskRelative))
        if ($taskOutput -eq $taskAllowed -or $taskOutput.StartsWith($taskAllowed + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { $taskIsAllowed = $true }
    }
    if (-not $taskIsAllowed) {
        throw 'Generation evidence must stay in a declared SDK artifacts directory.'
    }
    $taskGenerated = Join-Path $taskOutput 'generated'
    New-Item -ItemType Directory -Force -Path $taskGenerated | Out-Null
    $taskInput = (Resolve-Path -LiteralPath $InputDocument).Path
    $taskMapping = Join-Path $taskRoot 'tests/SdkNumber.Fixture/mapping.json'
    $taskView = Join-Path $taskOutput 'internal-dto.openapi.json'
    & python (Join-Path $PSScriptRoot 'project.py') --input $taskInput --mapping $taskMapping --output $taskView --plan (Join-Path $taskOutput 'number-plan.json') --report (Join-Path $taskOutput 'projection.json')
    if ($LASTEXITCODE -ne 0) { throw 'Original number wire adapter planning failed.' }
    $taskTools = & dotnet tool list --tool-path (Join-Path $taskRoot 'artifacts/tools/nswag')
    if ($LASTEXITCODE -ne 0 -or -not ($taskTools -match 'nswag.consolecore\s+14\.7\.1\s')) {
        throw 'This harness requires the existing NSwag.ConsoleCore 14.7.1; it never installs or upgrades tools.'
    }
    $taskConfig = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'client.nswag.json') -Raw | ConvertFrom-Json -AsHashtable
    $taskConfig.documentGenerator.fromDocument.url = $taskView
    $taskConfig.codeGenerators.openApiToCSharpClient.output = Join-Path $taskGenerated 'Client.cs'
    $taskConfig.codeGenerators.openApiToTypeScriptClient.output = Join-Path $taskGenerated 'Client.ts'
    $taskConfigPath = Join-Path $taskOutput 'clients.nswag.json'
    $taskConfig | ConvertTo-Json -Depth 15 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
    $taskNswag = Join-Path $taskRoot ('artifacts/tools/nswag/' + $(if ($IsWindows) { 'nswag.exe' } else { 'nswag' }))
    & $taskNswag run $taskConfigPath
    if ($LASTEXITCODE -ne 0) { throw 'NSwag generation failed.' }
    Write-Output "SDK_NUMBER_GENERATED $taskGenerated"
} finally { Pop-Location }
