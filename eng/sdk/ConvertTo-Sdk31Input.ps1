# 只投影传给 NSwag 的副本。OpenAPI 的 example、default、扩展等是数据，不作为 Schema 递归。
function ConvertTo-Sdk31Input($Document, $Name) {
    $schemas = $Document.components.schemas
    if ($null -eq $schemas) {
        if (!$Document.components) { $Document.components = @{} }
        $schemas = $Document.components.schemas = @{}
    }
    $values = [ordered]@{}
    $tags = @{}

    # NSwag 能直接保留单继承。只沿 allOf 基类链检查，普通属性的递归引用不属于继承环。
    function Assert-ObjectInheritance($Id) {
        $location = "#/components/schemas/$(ConvertTo-SdkPointerToken $Id)/allOf"
        $visited = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $fields = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $closedParts = @()
        while ($Id) {
            if (!$visited.Add($Id)) { Stop-SdkSchemaError $Name $location "inheritance cycle at $Id." }
            $model = $schemas[$Id]
            $parent = $null
            $parts = @($model)
            if ($model -is [Collections.IDictionary] -and $model.Contains('allOf')) {
                $items = $model.allOf
                $refs = @($items | Where-Object { $_.'$ref' })
                if ($items -isnot [array] -or $items.Length -gt 2 -or $refs.Count -ne 1) {
                    Stop-SdkSchemaError $Name $location "expected one base reference and at most one inline object."
                }
                $ref = $refs[0].'$ref'
                if ($ref -cnotmatch '^#/components/schemas/([^/]+)$' -or !$schemas.Contains($Matches[1])) {
                    Stop-SdkSchemaError $Name "#/components/schemas/$(ConvertTo-SdkPointerToken $Id)/allOf/$([array]::IndexOf($items, $refs[0]))" "unresolved local schema $ref."
                }
                $parent = $Matches[1]
                $parts += @($items | Where-Object { !$_.'$ref' })
            }
            foreach ($part in $parts) {
                if ($part -isnot [Collections.IDictionary] -or ($part.type -and $part.type -cne 'object') -or
                    !($part.type -or $part.properties -or $part.allOf) -or $part.oneOf -or $part.anyOf) {
                    Stop-SdkSchemaError $Name $location "$Id must be an object model."
                }
                foreach ($field in $part.properties.psbase.Keys) {
                    if (!$fields.Add($field)) { Stop-SdkSchemaError $Name $location "duplicate inherited property $field." }
                }
                if ($part.additionalProperties -is [bool] -and !$part.additionalProperties) {
                    $closedParts += @{ Model = $Id; FieldCount = [int]$part.properties.psbase.Count }
                }
            }
            $Id = $parent
        }
        # allOf 各部分独立验证整个对象，禁止额外属性时必须能容纳全部继承字段。
        foreach ($part in $closedParts) {
            if ($fields.Count -gt $part.FieldCount) {
                Stop-SdkSchemaError $Name $location "$($part.Model) additionalProperties false excludes inherited or derived fields."
            }
        }
    }

    # 由两种生成器共同引用占位模型。实际类型由 C# 模板和 TypeScript extensionCode 提供。
    function Add-ValueSchema($Location, $Hint, $ModelName, $Ts, $Check, $Parameter) {
        if ($Parameter) { Stop-SdkSchemaError $Name $Location "custom value unions and literals require a JSON body, not a parameter." }
        $id = $ModelName
        if (!$id) {
            $suffix = $Hint -creplace '[^a-zA-Z0-9]', ''
            if (!$suffix) { $suffix = 'Value' }
            $prefix = 'Sdk' + $suffix.Substring(0, 1).ToUpperInvariant() + $suffix.Substring(1)
            $id = $prefix
            for ($i = 2; $schemas.Contains($id); $i++) { $id = "$prefix$i" }
        }
        if ($id -cnotmatch '^[A-Z][A-Za-z0-9_]*$') { Stop-SdkSchemaError $Name $Location "unsupported SDK value name $id." }
        $values[$id] = @{ TypeScript=$Ts; Check=$Check }
        $stub = @{type='object'; additionalProperties=$false}
        if ($ModelName) { return $stub }
        $schemas[$id] = $stub
        return @{'$ref'="#/components/schemas/$id"}
    }

    function Convert-Schema($Schema, $Location, $Hint, $ModelName, $Parameter = $false) {
        if ($Schema -is [bool]) {
            if (!$Schema) { Stop-SdkSchemaError $Name $Location "false schema permits no value." }
            return Add-ValueSchema $Location $Hint $ModelName 'unknown' 'true' $Parameter
        }
        if ($Schema -isnot [Collections.IDictionary]) { Stop-SdkSchemaError $Name $Location "expected a schema." }
        foreach ($keyword in '$schema','$dynamicRef','$defs','if','not','prefixItems','contains','patternProperties',
            'unevaluatedItems','unevaluatedProperties','dependentSchemas','propertyNames') {
            if ($Schema.Contains($keyword)) { Stop-SdkSchemaError $Name $Location "unsupported $keyword." }
        }
        $Schema.Remove('nullable') # 3.1 的 null 由 type 明确声明。
        if ($Schema.Contains('$ref')) {
            $ref = $Schema.'$ref'
            if ($ref -cnotmatch '^#/components/schemas/([^/]+)$' -or !$schemas.Contains($Matches[1])) {
                Stop-SdkSchemaError $Name $Location "unresolved local schema $ref."
            }
            if ($Parameter -and $values.Contains($Matches[1])) { Stop-SdkSchemaError $Name $Location "unsupported parameter type $ref." }
            foreach ($key in $Schema.psbase.Keys) {
                if ($key -cnotin '$ref','title','description','examples','example','deprecated','readOnly','writeOnly' -and $key -cnotlike 'x-*') {
                    Stop-SdkSchemaError $Name $Location "unsupported sibling $key of $ref."
                }
            }
            return $Schema
        }
        if ($Schema.Contains('allOf')) {
            if (!$ModelName) { Stop-SdkSchemaError $Name $Location "allOf requires a named model." }
            for ($i = 0; $i -lt $Schema.allOf.Length; $i++) {
                $Schema.allOf[$i] = Convert-Schema $Schema.allOf[$i] "$Location/allOf/$i" $Hint $null
            }
        }
        if (($Schema.oneOf -or $Schema.anyOf) -and !($ModelName -and $Schema.discriminator.mapping)) {
            Stop-SdkSchemaError $Name $Location "oneOf/anyOf requires a named model with an explicit discriminator mapping."
        }
        $types = @()
        if ($Schema.Contains('type')) {
            $types = @($Schema.type)
            if (!$types.Count -or @($types | Select-Object -Unique).Count -ne $types.Count -or
                @($types | Where-Object { $_ -cnotin 'integer','number','string','boolean','array','object','null' }).Count) {
                Stop-SdkSchemaError $Name $Location "invalid type."
            }
        }
        $single = $Schema.enum -is [array] -and $Schema.enum.Length -eq 1
        if ($Schema.Contains('const') -or $single) {
            if ($Schema.Contains('const') -and $Schema.Contains('enum')) { Stop-SdkSchemaError $Name $Location "combined const and enum are unsupported." }
            $literal = $Schema.const
            if ($single) { $literal = $Schema.enum[0] }
            if ($null -eq $literal) {
                $kind = 'null'; $ts = 'null'; $check = 'kind == JsonValueKind.Null'
            } elseif ($literal -is [string]) {
                $kind = 'string'
                # 常量按字符串写入代码，花括号也需转义，避免被 Liquid 当作模板。
                $ts = [System.Text.Json.JsonSerializer]::Serialize($literal, [string]).Replace('{','\u007B').Replace('}','\u007D')
                $check = "kind == JsonValueKind.String && value.GetString() == $ts"
            } elseif ($literal -is [bool]) {
                $kind = 'boolean'; $ts = $literal.ToString().ToLowerInvariant(); $check = "kind == JsonValueKind.$literal"
            } elseif ($literal -is [long] -and [Math]::Abs([double]$literal) -le 9007199254740991) {
                $kind = 'integer'; $ts = "$literal"; $check = "IsInteger(value) && value.TryGetDecimal(out var n) && n == $ts"
            } else { Stop-SdkSchemaError $Name $Location "unsupported const or single-value enum." }
            if ($types.Count -and $types -cnotcontains $kind -and !($kind -eq 'integer' -and $types -ccontains 'number')) {
                Stop-SdkSchemaError $Name $Location "const or enum conflicts with type."
            }
            return Add-ValueSchema $Location $Hint $ModelName $ts $check $Parameter
        }
        $nonNull = @($types | Where-Object { $_ -cne 'null' })
        if ($nonNull.Count -gt 1 -or ($types.Count -and !$nonNull.Count)) {
            if ($Schema.enum -or $Schema.format -or $Schema.properties -or $Schema.items) {
                Stop-SdkSchemaError $Name $Location "unsupported constrained type union."
            }
            $checks = foreach ($type in $types) {
                switch -CaseSensitive ($type) {
                    'integer' { 'IsInteger(value)' }
                    'number'  { 'kind == JsonValueKind.Number' }
                    'string'  { 'kind == JsonValueKind.String' }
                    'boolean' { 'kind == JsonValueKind.True || kind == JsonValueKind.False' }
                    'null'    { 'kind == JsonValueKind.Null' }
                    default   { Stop-SdkSchemaError $Name $Location "unsupported type union $types." }
                }
            }
            $ts = ($types -replace '^integer$', 'number' | Select-Object -Unique) -join ' | '
            return Add-ValueSchema $Location $Hint $ModelName $ts ($checks -join ' || ') $Parameter
        }
        foreach ($property in @($Schema.properties.psbase.Keys)) {
            if ($null -eq $property) { continue }
            $child = $Schema.properties[$property]
            if ($ModelName -and $tags[$ModelName] -ceq $property) {
                # 判别字段由后续分支映射检查并生成，不能替换成普通常量模型。
                if ($child -isnot [Collections.IDictionary] -or ($child.type -and $child.type -cne 'string')) {
                    Stop-SdkSchemaError $Name "$Location/properties/$(ConvertTo-SdkPointerToken $property)" "expected a string discriminator, received $child."
                }
                if ($child.Contains('const')) {
                    if ($child.const -isnot [string] -or $child.Contains('enum')) { Stop-SdkSchemaError $Name "$Location/properties/$(ConvertTo-SdkPointerToken $property)" "invalid discriminator const." }
                    $child.enum = @($child.const)
                    $child.Remove('const')
                }
                continue
            }
            $Schema.properties[$property] = Convert-Schema $child "$Location/properties/$(ConvertTo-SdkPointerToken $property)" $property $null $Parameter
        }
        foreach ($key in 'items','additionalProperties') {
            if (!$Schema.Contains($key) -or ($key -eq 'additionalProperties' -and $Schema[$key] -is [bool])) { continue }
            $Schema[$key] = Convert-Schema $Schema[$key] "$Location/$key" "$($Hint)Item" $null $Parameter
        }
        return $Schema
    }

    function Convert-Content($Part, $Location, $Parameter = $false) {
        if (!$Part) { return }
        if ($Part.headers) {
            foreach ($header in $Part.headers.GetEnumerator()) {
                Convert-Content $header.Value "$Location/headers/$(ConvertTo-SdkPointerToken $header.Key)" $true
            }
        }
        if ($Part.Contains('schema')) {
            $Part.schema = Convert-Schema $Part.schema "$Location/schema" $Part.name $null $true
        }
        if (!$Part.content) { return }
        foreach ($entry in $Part.content.GetEnumerator()) {
            if (!$entry.Value.Contains('schema')) { continue }
            $other = $Parameter -or $entry.Key -notmatch '[/+]json$'
            $entry.Value.schema = Convert-Schema $entry.Value.schema "$Location/content/$(ConvertTo-SdkPointerToken $entry.Key)/schema" 'Body' $null $other
        }
    }

    if ($Document.webhooks) { Stop-SdkSchemaError $Name "#/webhooks" "unsupported SDK operations." }
    foreach ($id in $schemas.psbase.Keys) {
        $model = $schemas[$id]
        if ($model -is [Collections.IDictionary] -and $model.Contains('allOf')) { Assert-ObjectInheritance $id }
        $disc = $model.discriminator
        if (!$disc -or !($model.oneOf -or $model.anyOf)) { continue }
        foreach ($ref in $disc.mapping.psbase.Values) {
            if ($ref -cmatch '^#/components/schemas/([^/]+)$') { $tags[$Matches[1]] = $disc.propertyName }
        }
    }
    foreach ($id in @($schemas.psbase.Keys)) {
        $schemas[$id] = Convert-Schema $schemas[$id] "#/components/schemas/$(ConvertTo-SdkPointerToken $id)" $id $id
    }
    foreach ($group in 'parameters','headers','requestBodies','responses') {
        if (!$Document.components[$group]) { continue }
        foreach ($entry in $Document.components[$group].GetEnumerator()) {
            Convert-Content $entry.Value "#/components/$group/$(ConvertTo-SdkPointerToken $entry.Key)" ($group -in 'parameters','headers')
        }
    }
    foreach ($path in $Document.paths.GetEnumerator()) {
        if (!$path.Key.StartsWith('/')) { continue }
        foreach ($method in '', 'get','post','put','patch','delete','head','options','trace') {
            $op = $path.Value
            $location = "#/paths/$(ConvertTo-SdkPointerToken $path.Key)"
            if ($method) {
                $op = $op[$method]
                if (!$op) { continue }
                $location += "/$method"
            }
            for ($i=0; $i -lt $op.parameters.Length; $i++) {
                Convert-Content $op.parameters[$i] "$location/parameters/$i" $true
            }
            Convert-Content $op.requestBody "$location/requestBody"
            if ($op.responses) {
                foreach ($response in $op.responses.GetEnumerator()) {
                    if ($response.Key -notlike 'x-*') { Convert-Content $response.Value "$location/responses/$(ConvertTo-SdkPointerToken $response.Key)" }
                }
            }
        }
    }
    return $values
}
