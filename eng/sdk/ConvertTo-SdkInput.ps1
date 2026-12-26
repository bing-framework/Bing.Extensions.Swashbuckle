# 只调整 NSwag 的内存输入，不改写发布的 OpenAPI 或生成后的源代码。
. "$PSScriptRoot/ConvertTo-Sdk31Input.ps1"
. "$PSScriptRoot/ConvertTo-SdkInheritedResponses.ps1"

function ConvertTo-SdkPointerToken([string]$Value) {
    return $Value.Replace('~', '~0').Replace('/', '~1')
}

# 保留定位字段，调用方无需从面向开发者的错误消息中反推 Schema 路径。
function Stop-SdkSchemaError($Name, $Location, $Reason, $OperationLocation = $null) {
    $exception = [IO.InvalidDataException]::new("$Name $Location : $Reason")
    $exception.Data['location'] = $Location
    $exception.Data['reason'] = $Reason
    if ($OperationLocation) { $exception.Data['operationLocation'] = $OperationLocation }
    throw $exception
}

function Resolve-SdkSchema($Schema, $Schemas) {
    if ($Schema.'$ref' -cmatch '^#/components/schemas/([^/]+)$') { return $Schemas[$Matches[1]] }
    return $Schema
}

function ConvertTo-SdkInput($Document, $Name) {
    $responseBodies = [Collections.Generic.List[object]]::new()
    $requests = [Collections.Generic.List[object]]::new()
    $dispatch = ConvertTo-SdkInheritedBodies $Document $Name $responseBodies $requests
    $valueTypes = [ordered]@{}
    if ($Document.openapi -match '^3\.1\.') {
        $valueTypes = ConvertTo-Sdk31Input $Document $Name
    }
    $schemas = $Document.components.schemas
    $changed = $false
    foreach ($path in $Document.paths.GetEnumerator()) {
        foreach ($method in $path.Value.GetEnumerator()) {
            $op = $method.Value
            $formSchema = $op.requestBody.content.'multipart/form-data'.schema
            $form = Resolve-SdkSchema $formSchema $schemas
            if (!$form.properties -or !$form.required) { continue }
            # NSwag 从 multipart 属性生成的参数没有复制 required。显式构造其 formData 输入。
            $fields = foreach ($field in $form.properties.GetEnumerator()) {
                $schema = Resolve-SdkSchema $field.Value $schemas
                if ($schema.type -notin 'string','integer','number','boolean') {
                    $operation = "#/paths/$(ConvertTo-SdkPointerToken $path.Key)/$($method.Key)/requestBody"
                    $location = $formSchema.'$ref' ?? "$operation/content/multipart~1form-data/schema"
                    Stop-SdkSchemaError $Name "$location/properties/$(ConvertTo-SdkPointerToken $field.Key)" "unsupported multipart field $($field.Key)" $operation
                }
                $parameter = @{name=$field.Key; in='formData'; required=($form.required -ccontains $field.Key)}
                if ($schema.format -eq 'binary') { $parameter.type = 'file' }
                else { $parameter.schema = $schema }
                $parameter
            }
            $op.parameters = @($op.parameters | Where-Object { $_ }) + @($fields)
            $op.consumes = @('multipart/form-data')
            $op.Remove('requestBody')
            $changed = $true
        }
    }

    $unions = [ordered]@{}
    foreach ($id in $valueTypes.Keys) {
        $unions[$id] = "export type $id = $($valueTypes[$id].TypeScript);"
    }
    $discriminators = @{}
    $parents = @{}
    foreach ($base in $schemas.psbase.Keys) {
        $model = $schemas[$base]
        $disc = $model.discriminator
        if (!$disc -or !($model.anyOf -or $model.oneOf)) { continue }
        $key = $disc.propertyName
        $branches = @($model.anyOf) + @($model.oneOf) | Where-Object { $_ }
        $variants = foreach ($branch in $branches) {
            $ref = $branch.'$ref'
            $tags = @($disc.mapping.psbase.Keys | Where-Object { $disc.mapping[$_] -ceq $ref })
            if ($ref -cnotmatch '^#/components/schemas/([A-Z][A-Za-z0-9_]*)$' -or $tags.Count -ne 1) {
                Stop-SdkSchemaError $Name "#/components/schemas/$(ConvertTo-SdkPointerToken $base)/discriminator" "expected one explicit mapping for $ref"
            }
            $child = $Matches[1]
            $variant = $schemas[$child]
            $tag = $tags[0]
            $values = @($variant.properties.$key.enum | Where-Object { $null -ne $_ })
            if ($base -cnotmatch '^[A-Z][A-Za-z0-9_]*$' -or !$key -or $model.properties.Count -gt 1 -or
                ($model.properties.Count -eq 1 -and !$model.properties.Contains($key)) -or
                !$variant.properties -or $variant.allOf -or $parents.Contains($child) -or
                ($values.Count -and ($values.Count -ne 1 -or $values[0] -cne $tag))) {
                Stop-SdkSchemaError $Name "#/components/schemas/$(ConvertTo-SdkPointerToken $base)/discriminator" "unsupported or ambiguous branch $child"
            }
            $parents[$child] = $base
            $variant.properties.Remove($key)
            $variant.required = @($variant.required | Where-Object { $_ -and $_ -cne $key })
            $variant.type = 'object'
            "($child & { $(ConvertTo-Json $key -Compress): $(ConvertTo-Json $tag -Compress) })"
        }
        if ($disc.mapping.Count -ne $variants.Count) {
            Stop-SdkSchemaError $Name "#/components/schemas/$(ConvertTo-SdkPointerToken $base)/discriminator" "inconsistent mapping"
        }
        $unions[$base] = "export type $base = " + ($variants -join ' | ') + ';'
        $discriminators[$base] = $disc
        $model.Remove('discriminator')
        $model.Remove('anyOf')
        $model.Remove('oneOf')
        $model.Remove('required')
        $model.Remove('properties')
    }
    if (!$unions.Count -and !$dispatch.Count -and !$changed -and $Document.openapi -notmatch '^3\.1\.') { return }
    $result = @{ Unions=$unions; ValueTypes=$valueTypes; Dispatch=$dispatch }
    if ($unions.Count -or $dispatch.Count) {
        # C# 通过 allOf 生成继承与判别转换器。TypeScript 用同一映射构造字面量联合。
        foreach ($base in $dispatch.Keys) {
            $info = $dispatch[$base]
            $fields = "${base}Fields"
            for ($i = 2; $schemas.Contains($fields); $i++) { $fields = "${base}Fields$i" }
            $info.Fields = $fields
            $schemas[$fields] = $schemas[$base]
            foreach ($child in $info.Labels.Keys) {
                foreach ($part in $schemas[$child].allOf) {
                    if ($part.'$ref') { $part.'$ref' = "#/components/schemas/$fields" }
                }
            }
        }
        if ($dispatch.Count) {
            $result.Visitors = @(
                New-SdkTypeScriptVisitors $schemas $dispatch $responseBodies
                if ($requests.Count) { New-SdkTypeScriptVisitors $schemas $dispatch $requests -Request }
            )
            foreach ($base in $dispatch.Keys) {
                $unions[$base] = (New-SdkTypeScriptDispatch $base $dispatch[$base]) -join "`n"
            }
        }
        $result.TypeScript = $Document | ConvertTo-Json -Depth 100 -Compress
        foreach ($response in $responseBodies) { $response.Remove('x-bing-sdk-reader') }
        foreach ($request in $requests) { $request.Operation.Remove('x-bing-sdk-check') }
        foreach ($base in $dispatch.Keys) {
            $schemas.Remove($dispatch[$base].Fields)
            foreach ($child in $dispatch[$base].Labels.Keys) {
                foreach ($part in $schemas[$child].allOf) {
                    if ($part.'$ref') { $part.'$ref' = "#/components/schemas/$base" }
                }
            }
        }
        foreach ($base in $discriminators.Keys) { $schemas[$base].discriminator = $discriminators[$base] }
        foreach ($child in $parents.Keys) {
            $schemas[$child] = @{allOf=@(@{'$ref'="#/components/schemas/$($parents[$child])"}, $schemas[$child])}
        }
    }
    $result.Json = $Document | ConvertTo-Json -Depth 100 -Compress
    return $result
}
