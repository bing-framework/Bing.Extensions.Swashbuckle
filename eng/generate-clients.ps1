param(
    [string] $InputDirectory = 'artifacts/openapi',
    [string] $OutputDirectory = 'artifacts/sdk',
    [string[]] $DocumentNames = @()
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
    $taskInput = [IO.Path]::GetFullPath($InputDirectory)
    $taskOutput = [IO.Path]::GetFullPath($OutputDirectory)
    New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
    $taskManifest = [ordered]@{ tool='NSwag.ConsoleCore'; version='14.7.1'; inputDirectory=$taskInput; outputDirectory=$taskOutput; documents=@(); status='RUNNING' }
    $taskManifestPath = Join-Path $taskOutput 'manifest.json'
    $taskStaging = Join-Path $taskOutput ('.generation-' + [Guid]::NewGuid().ToString('N'))
    try {
        $taskInputs = @(Get-ChildItem -LiteralPath $taskInput -Filter '*.json' -File | Sort-Object -Property Name -CaseSensitive)
        if ($taskInputs.Count -eq 0) { throw "No JSON documents in $taskInput. Export documents first." }
        $taskSelected = @()
        $taskIdentifiers = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $taskFound = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $taskMethods = @('get','post','put','patch','delete','head','options','trace')
        # 先验证全部选中输入，避免缺失 operationId 导致部分客户端被替换。
        foreach ($taskFile in $taskInputs) {
            $taskName = [Uri]::UnescapeDataString(($taskFile.BaseName -replace '^openapi-', ''))
            if ($DocumentNames.Count -gt 0 -and -not ($DocumentNames -ccontains $taskName)) { continue }
            $null = $taskFound.Add($taskName)
            $taskIdentifier = $taskName -replace '[^A-Za-z0-9_]', '_'
            if ($taskIdentifier -notmatch '^[A-Za-z]') { $taskIdentifier = 'Document_' + $taskIdentifier }
            if (-not $taskIdentifiers.Add($taskIdentifier)) { throw "Document names collide in generated code: $taskName / $taskIdentifier" }
            $taskDocument = Get-Content -LiteralPath $taskFile.FullName -Raw | ConvertFrom-Json -AsHashtable
            if ($taskDocument.openapi -notmatch '^3\.0\.' -and $taskDocument.swagger -ne '2.0') {
                throw "Unsupported document version: $($taskFile.Name). Supply OpenAPI 3.0 or Swagger 2.0."
            }
            if ($taskDocument.paths -isnot [Collections.IDictionary]) { throw "Missing paths object: $($taskFile.Name)" }
            $taskIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            $taskOperationCount = 0
            foreach ($taskPath in $taskDocument.paths.GetEnumerator()) {
                foreach ($taskOperation in $taskPath.Value.GetEnumerator()) {
                    if ($taskMethods -cnotcontains $taskOperation.Key) { continue }
                    $taskId = $taskOperation.Value.operationId
                    if ([string]::IsNullOrWhiteSpace($taskId) -or -not $taskIds.Add($taskId)) {
                        throw "Missing or duplicate operationId at $($taskFile.Name): $($taskOperation.Key) $($taskPath.Key) ($taskId)."
                    }
                    $taskOperationCount++
                }
            }
            $taskSelected += @{ Name=$taskName; Identifier=$taskIdentifier; Input=$taskFile.FullName; OperationCount=$taskOperationCount }
        }
        foreach ($taskRequested in $DocumentNames) {
            if (-not $taskFound.Contains($taskRequested)) { throw "Requested document was not found: $taskRequested" }
        }
        $taskToolPath = Join-Path $taskRoot 'artifacts/tools/nswag'
        New-Item -ItemType Directory -Force -Path $taskToolPath | Out-Null
        $taskTools = dotnet tool list --tool-path $taskToolPath
        if ($LASTEXITCODE -ne 0) { throw 'Unable to inspect local SDK tools.' }
        if (-not ($taskTools -match 'nswag.consolecore\s+14\.7\.1\s')) {
            dotnet tool update NSwag.ConsoleCore --version 14.7.1 --tool-path $taskToolPath
            if ($LASTEXITCODE -ne 0) { throw 'Unable to install NSwag.ConsoleCore 14.7.1.' }
        }
        $taskExecutable = Join-Path $taskToolPath $(if ($IsWindows) { 'nswag.exe' } else { 'nswag' })
        foreach ($taskSubdirectory in @('csharp','typescript','configuration')) {
            New-Item -ItemType Directory -Force -Path (Join-Path $taskStaging $taskSubdirectory) | Out-Null
        }
        foreach ($taskEntry in $taskSelected) {
            if ($taskEntry.OperationCount -eq 0) {
                $taskManifest.documents += @{name=$taskEntry.Name; status='SKIPPED_EMPTY'; operations=0}
                continue
            }
            $taskConfiguration = Get-Content (Join-Path $PSScriptRoot 'sdk/client.nswag.json') -Raw | ConvertFrom-Json -AsHashtable
            $taskConfiguration.documentGenerator.fromDocument.url = $taskEntry.Input
            $taskCSharp = Join-Path $taskStaging "csharp/$($taskEntry.Identifier).cs"
            $taskTypeScript = Join-Path $taskStaging "typescript/$($taskEntry.Identifier).ts"
            # @ 转义允许文档名为 class/namespace 等 C# 关键字，CLR 命名空间名称不变。
            $taskConfiguration.codeGenerators.openApiToCSharpClient.namespace = "Bing.Generated.@$($taskEntry.Identifier)"
            $taskConfiguration.codeGenerators.openApiToCSharpClient.output = $taskCSharp
            $taskConfiguration.codeGenerators.openApiToTypeScriptClient.output = $taskTypeScript
            $taskConfiguration.codeGenerators.openApiToCSharpClient.templateDirectory = Join-Path $PSScriptRoot 'sdk/templates/csharp'
            $taskConfiguration.codeGenerators.openApiToTypeScriptClient.templateDirectory = Join-Path $PSScriptRoot 'sdk/templates/typescript'
            $taskConfigPath = Join-Path $taskStaging "configuration/$($taskEntry.Identifier).nswag.json"
            $taskConfiguration | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
            & $taskExecutable run $taskConfigPath
            if ($LASTEXITCODE -ne 0) { throw "Client generation failed for document $($taskEntry.Name)." }
            $taskFinalCSharp = Join-Path $taskOutput "csharp/$($taskEntry.Identifier).cs"
            $taskFinalTypeScript = Join-Path $taskOutput "typescript/$($taskEntry.Identifier).ts"
            $taskConfiguration.codeGenerators.openApiToCSharpClient.output = $taskFinalCSharp
            $taskConfiguration.codeGenerators.openApiToTypeScriptClient.output = $taskFinalTypeScript
            $taskConfiguration | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
            $taskManifest.documents += @{name=$taskEntry.Name; status='GENERATED'; operations=$taskEntry.OperationCount; csharp=$taskFinalCSharp; typescript=$taskFinalTypeScript}
        }
        # 三个子目录由生成器独占。全部生成成功才替换，清除已删除文档的旧代码。
        foreach ($taskSubdirectory in @('csharp','typescript','configuration')) {
            $taskDestination = [IO.Path]::GetFullPath((Join-Path $taskOutput $taskSubdirectory))
            if ([IO.Path]::GetDirectoryName($taskDestination) -ne $taskOutput.TrimEnd([IO.Path]::DirectorySeparatorChar)) {
                throw "Output path escapes SDK directory: $taskDestination"
            }
            if (Test-Path -LiteralPath $taskDestination) { Remove-Item -LiteralPath $taskDestination -Recurse -Force }
            Move-Item -LiteralPath (Join-Path $taskStaging $taskSubdirectory) -Destination $taskDestination
        }
        $taskManifest.status = 'PASS'
    } catch {
        $taskManifest.status = 'FAIL'
        $taskManifest.error = $_.Exception.Message
        throw
    } finally {
        $taskManifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $taskManifestPath -Encoding utf8
        if (Test-Path -LiteralPath $taskStaging) {
            if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($taskStaging)) -ne $taskOutput.TrimEnd([IO.Path]::DirectorySeparatorChar)) {
                throw "Staging path escapes SDK directory: $taskStaging"
            }
            Remove-Item -LiteralPath $taskStaging -Recurse -Force
        }
    }
    Write-Output "SDK_GENERATION_PASS $taskManifestPath"
} finally { Pop-Location }
