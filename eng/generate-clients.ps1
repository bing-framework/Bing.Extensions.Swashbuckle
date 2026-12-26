param(
    [string] $InputDirectory = 'artifacts/openapi',
    [string] $OutputDirectory = 'artifacts/sdk',
    [string[]] $DocumentNames = @()
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/sdk/ConvertTo-SdkInput.ps1"

function Invoke-SdkGenerator($Executable, $Configuration) {
    & $Executable run $Configuration 2>&1 | Tee-Object -Variable messages
    if ($LASTEXITCODE) {
        # 保留完整控制台日志，清单只取 NSwag 报告的异常摘要。
        $cause = $messages | Where-Object { $_ -match '^[\w.]+Exception:' } | Select-Object -First 1
        if (!$cause) { $cause = "NSwag exited with code $LASTEXITCODE." }
        throw "$cause"
    }
}

$taskRoot = Split-Path $PSScriptRoot -Parent
$taskInput = [IO.Path]::GetFullPath($InputDirectory, $PWD.Path)
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
Push-Location $taskRoot
try {
    New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
    $taskManifest = [ordered]@{ tool='NSwag.ConsoleCore'; version='14.7.1'; inputDirectory=$taskInput; outputDirectory=$taskOutput; documents=@(); status='RUNNING' }
    $taskManifestPath = Join-Path $taskOutput 'manifest.json'
    $taskStaging = Join-Path $taskOutput ('.generation-' + [Guid]::NewGuid().ToString('N'))
    $taskFailure = [ordered]@{stage='selection'}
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
            $taskFailure = [ordered]@{stage='preflight'; document=$taskFile.Name}
            $null = $taskFound.Add($taskName)
            $taskIdentifier = $taskName -replace '[^A-Za-z0-9_]', '_'
            if ($taskIdentifier -notmatch '^[A-Za-z]') { $taskIdentifier = 'Document_' + $taskIdentifier }
            if (-not $taskIdentifiers.Add($taskIdentifier)) { throw "Document names collide in generated code: $taskName / $taskIdentifier" }
            $jsonOptions = if ($PSVersionTable.PSVersion -ge [version]'7.5') { @{ DateKind='String' } } else { @{} }
            $taskDocument = Get-Content -LiteralPath $taskFile.FullName -Raw | ConvertFrom-Json -AsHashtable @jsonOptions
            if ($taskDocument.openapi -notmatch '^3\.[01]\.[0-9]+$' -and $taskDocument.swagger -ne '2.0') {
                throw "Unsupported document version: $($taskFile.Name). Supply OpenAPI 3.0, 3.1 or Swagger 2.0."
            }
            if ($taskDocument.paths -isnot [Collections.IDictionary]) { throw "Missing paths object: $($taskFile.Name)" }
            $taskIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            $taskOperationCount = 0
            foreach ($taskPath in $taskDocument.paths.GetEnumerator()) {
                foreach ($taskOperation in $taskPath.Value.GetEnumerator()) {
                    if ($taskMethods -cnotcontains $taskOperation.Key) { continue }
                    $taskId = $taskOperation.Value.operationId
                    if ([string]::IsNullOrWhiteSpace($taskId) -or -not $taskIds.Add($taskId)) {
                        $taskFailure.location = "#/paths/$(ConvertTo-SdkPointerToken $taskPath.Key)/$($taskOperation.Key)/operationId"
                        throw "Missing or duplicate operationId at $($taskFile.Name): $($taskOperation.Key) $($taskPath.Key) ($taskId)."
                    }
                    $taskOperationCount++
                }
            }
            $projection = ConvertTo-SdkInput $taskDocument $taskFile.Name
            $taskSelected += @{ Name=$taskName; Identifier=$taskIdentifier; Input=$taskFile.FullName; OperationCount=$taskOperationCount; Projection=$projection }
        }
        $taskFailure = [ordered]@{stage='selection'}
        foreach ($taskRequested in $DocumentNames) {
            if (-not $taskFound.Contains($taskRequested)) { throw "Requested document was not found: $taskRequested" }
        }
        $taskFailure = [ordered]@{stage='tool'}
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
            $taskFailure = [ordered]@{stage='generation'; document=[IO.Path]::GetFileName($taskEntry.Input)}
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
            $projection = $taskEntry.Projection
            if ($projection) {
                $taskConfiguration.documentGenerator.fromDocument = @{json=$projection.Json}
            }
            if ($projection.ValueTypes.Count -or $projection.Dispatch.Count) {
                # 保留每个文档的独立模板，使 NSwag 配置可以在生成完成后原样重放。
                $cs = $taskConfiguration.codeGenerators.openApiToCSharpClient
                $cs.excludedTypeNames = @($projection.ValueTypes.Keys)
                $templatePath = "configuration/$($taskEntry.Identifier).csharp"
                $folder = New-Item -ItemType Directory -Path (Join-Path $taskStaging $templatePath)
                Copy-Item (Join-Path $cs.templateDirectory 'Client.*.liquid') $folder.FullName
                $template = Get-Content (Join-Path $cs.templateDirectory 'JsonValue.cs.txt') -Raw
                $integerRule = Get-Content (Join-Path $cs.templateDirectory 'JsonInteger.cs.txt') -Raw
                $footer = foreach ($id in $projection.ValueTypes.Keys) {
                    $check = $projection.ValueTypes[$id].Check
                    $rule = if ($check.Contains('IsInteger(value)')) { $integerRule } else { '' }
                    # C# 属性不能和包含它的模型同名。
                    $payload = if ($id -ceq 'Value') { 'Element' } else { 'Value' }
                    $template.Replace('__INTEGER_RULE__', $rule).Replace('__PAYLOAD__', $payload).Replace('__TYPE__', $id).Replace('__CHECK__', $check)
                }
                $converters = foreach ($base in $projection.Dispatch.Keys) {
                    $info = $projection.Dispatch[$base]
                    $cases = foreach ($entry in $info.Labels.GetEnumerator()) {
                        "                    $($entry.Value) => body.Deserialize<$($entry.Key)>(options)!,"
                    }
                    $tags = foreach ($entry in $info.Labels.GetEnumerator()) {
                        "            if (type == typeof($($entry.Key))) return $($entry.Value);"
                    }
                    $converter = Get-Content (Join-Path $cs.templateDirectory 'JsonDiscriminator.cs.txt') -Raw
                    $converter.Replace('__TYPE__', $base).Replace('__KEY__', $info.Key).Replace('__CASES__', ($cases -join "`n")).Replace('__TAGS__', ($tags -join "`n"))
                }
                @($footer; $converters) | Set-Content (Join-Path $folder.FullName 'File.Footer.liquid')
                if ($projection.Dispatch.Count) {
                    # 由 NSwag 提供实际 C# 属性名，保留 message-kind 等 JSON 字段名的映射。
                    $write = Get-Content (Join-Path $cs.templateDirectory 'JsonDiscriminatorWrite.liquid') -Raw
                    $bodies = foreach ($base in $projection.Dispatch.Keys) {
                        $write.Replace('__TYPE__', $base).Replace('__KEY__', $projection.Dispatch[$base].Key)
                    }
                    $bodies | Set-Content (Join-Path $folder.FullName 'Class.Body.liquid')
                }
                # 只为新增类型省略未设置的属性。显式 JSON null 由值对象保留。
                $annotations = foreach ($id in $projection.ValueTypes.Keys) {
                    "{% if property.Type == '$($id)?' %}"
                    '[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]'
                    '{% endif %}'
                }
                $annotations | Set-Content (Join-Path $folder.FullName 'Class.Property.Annotations.liquid')
                $cs.templateDirectory = $folder.FullName
            }
            if ($projection.Unions.Count) {
                $ts = $taskConfiguration.codeGenerators.openApiToTypeScriptClient
                $taskConfiguration.codeGenerators.Remove('openApiToTypeScriptClient')
                $ts.excludedTypeNames = @($projection.Unions.Keys)
                $unionFile = "$($taskEntry.Identifier).unions.ts"
                @($projection.Unions.Values; $projection.Visitors) | Set-Content (Join-Path $taskStaging "configuration/$unionFile")
                $ts.extensionCode = $unionFile
                if ($projection.Dispatch.Count) {
                    $tsTemplatePath = "configuration/$($taskEntry.Identifier).typescript"
                    $tsFolder = New-Item -ItemType Directory -Path (Join-Path $taskStaging $tsTemplatePath)
                    Copy-Item (Join-Path $ts.templateDirectory 'Client.*.liquid') $tsFolder.FullName
                    # 读取函数由响应 Schema 确定，匿名对象和数组也不依赖 NSwag 的类型名称。
                    '}){% if response.IsSuccess and response.ExtensionData.x-bing-sdk-reader %}.then({{ response.ExtensionData.x-bing-sdk-reader }}){% endif %};' |
                        Set-Content (Join-Path $tsFolder.FullName 'Client.ProcessResponse.ReadBodyEnd.liquid')
                    $ts.templateDirectory = $tsFolder.FullName
                }
                $tsConfig = @{runtime=$taskConfiguration.runtime; documentGenerator=@{fromDocument=@{json=$projection.TypeScript}}; codeGenerators=@{openApiToTypeScriptClient=$ts}}
                $tsPath = Join-Path $taskStaging "configuration/$($taskEntry.Identifier).typescript.nswag.json"
                $tsConfig | ConvertTo-Json -Depth 30 | Set-Content $tsPath
                Invoke-SdkGenerator $taskExecutable $tsPath
            }
            $taskConfiguration | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
            Invoke-SdkGenerator $taskExecutable $taskConfigPath
            $taskFinalCSharp = Join-Path $taskOutput "csharp/$($taskEntry.Identifier).cs"
            $taskFinalTypeScript = Join-Path $taskOutput "typescript/$($taskEntry.Identifier).ts"
            $taskConfiguration.codeGenerators.openApiToCSharpClient.output = $taskFinalCSharp
            if ($projection.ValueTypes.Count -or $projection.Dispatch.Count) { $cs.templateDirectory = Join-Path $taskOutput $templatePath }
            if ($projection.Unions.Count) {
                $ts.output = $taskFinalTypeScript
                if ($projection.Dispatch.Count) { $ts.templateDirectory = Join-Path $taskOutput $tsTemplatePath }
                $tsConfig | ConvertTo-Json -Depth 30 | Set-Content $tsPath
            } else { $taskConfiguration.codeGenerators.openApiToTypeScriptClient.output = $taskFinalTypeScript }
            $taskConfiguration | ConvertTo-Json -Depth 30 | Set-Content -LiteralPath $taskConfigPath -Encoding utf8
            $taskManifest.documents += @{name=$taskEntry.Name; status='GENERATED'; operations=$taskEntry.OperationCount; csharp=$taskFinalCSharp; typescript=$taskFinalTypeScript}
        }
        # 三个子目录由生成器独占。全部生成成功才替换，清除已删除文档的旧代码。
        $taskFailure = [ordered]@{stage='publish'}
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
        $taskFailure.reason = $_.Exception.Data['reason'] ?? $_.Exception.Message
        if ($_.Exception.Data['location']) { $taskFailure.location = $_.Exception.Data['location'] }
        # 共享组件没有唯一调用方，只有操作内的节点才记录路由及 operationId。
        $operationLocation = $_.Exception.Data['operationLocation'] ?? $taskFailure.location
        if ($operationLocation -cmatch '^#/paths/([^/]+)/([^/]+)/' -and $Matches[2] -cin $taskMethods) {
            $taskFailure.path = $Matches[1].Replace('~1', '/').Replace('~0', '~')
            $method = $Matches[2]
            $taskFailure.method = $method.ToUpperInvariant()
            $id = $taskDocument.paths[$taskFailure.path][$method].operationId
            if ($id) { $taskFailure.operationId = $id }
        }
        $taskManifest.failure = $taskFailure
        $message = $_.Exception.Message
        if ($taskFailure.document -and !$message.Contains($taskFailure.document)) { $message = "$($taskFailure.document) $message" }
        if ($taskFailure.method) { $message += " [$($taskFailure.method) $($taskFailure.path) $($taskFailure.operationId)]" }
        $taskManifest.error = $message
        throw $message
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
