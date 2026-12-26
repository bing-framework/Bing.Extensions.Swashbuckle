# 同一字符串写入 C# 和 TypeScript，花括号不能在 Liquid 模板内展开。
function ConvertTo-SdkLiteral([string] $Value) {
    return [System.Text.Json.JsonSerializer]::Serialize($Value, [string]).Replace('{','\u007B').Replace('}','\u007D')
}

# oneOf 可以写在请求或响应上，discriminator 可以写在所有分支共用的基类上。
# 先校验两者完全对应，再让两个生成器共用同一份分支表。
function ConvertTo-SdkInheritedBodies($Document, $Name, $ResponseBodies, $Requests) {
    $schemas = $Document.components.schemas
    $dispatch = [ordered]@{}
    if (!$schemas -or !($schemas.psbase.Values | Where-Object { $_.allOf } | Select-Object -First 1)) { return $dispatch }

    function Convert-Union($Union, $Location, $base = $null) {
        $branchLocation = if ($base) { "$Location/discriminator/mapping" } else { "$Location/oneOf" }
        $references = $Union.oneOf
        if ($base) {
            # 集合可能仅引用基类，没有另一个单条 oneOf 操作。分支只来自显式映射。
            $references = @($Union.discriminator.mapping.psbase.Values | ForEach-Object { @{ '$ref' = $_ } })
        }
        $branches = @($references | ForEach-Object { Resolve-SdkSchema $_ $schemas })
        if (!($branches | Where-Object { $_.allOf })) { return }
        $children = [ordered]@{}
        foreach ($branch in $references) {
            if ($branch.'$ref' -cnotmatch '^#/components/schemas/([A-Z][A-Za-z0-9_]*)$') {
                Stop-SdkSchemaError $Name $branchLocation "expected local model references."
            }
            $child = $Matches[1]
            if ($children.Contains($child)) { Stop-SdkSchemaError $Name $branchLocation "duplicate branch $child." }
            $parents = @($schemas[$child].allOf | Where-Object { $_.'$ref' })
            if ($parents.Count -ne 1 -or $parents[0].'$ref' -cnotmatch '^#/components/schemas/([A-Z][A-Za-z0-9_]*)$' -or
                ($base -and $base -cne $Matches[1])) {
                Stop-SdkSchemaError $Name $branchLocation "$child must inherit the same base as the other branches."
            }
            $base = $Matches[1]
            $children[$child] = $branch.'$ref'
        }
        $model = $schemas[$base]
        $disc = $Union.discriminator ?? $model.discriminator
        $key = $disc.propertyName
        if (!$key -or !$disc.mapping -or !$model.properties -or $model.properties[$key].type -cne 'string') {
            Stop-SdkSchemaError $Name $branchLocation "expected a string discriminator and explicit mapping on $base."
        }
        # 共用基类的请求和响应必须使用同一映射。
        $model.discriminator ??= $disc
        $tagSchema = $model.properties[$key]
        $labels = [ordered]@{}
        foreach ($child in $children.Keys) {
            $labelsForChild = @($disc.mapping.psbase.Keys | Where-Object { $disc.mapping[$_] -ceq $children[$child] })
            if ($labelsForChild.Count -ne 1) { Stop-SdkSchemaError $Name $branchLocation "expected one mapping for $child." }
            $label = $labelsForChild[0]
            if (($tagSchema.Contains('enum') -and $tagSchema.enum -cnotcontains $label) -or
                ($tagSchema.Contains('const') -and $tagSchema.const -cne $label)) {
                Stop-SdkSchemaError $Name "#/components/schemas/$(ConvertTo-SdkPointerToken $base)/properties/$(ConvertTo-SdkPointerToken $key)" "discriminator excludes mapped label $label."
            }
            $labels[$child] = ConvertTo-SdkLiteral $label
            if ($model.discriminator.propertyName -cne $key -or !$model.discriminator.mapping -or
                $model.discriminator.mapping[$label] -cne $children[$child]) {
                Stop-SdkSchemaError $Name $branchLocation "conflicting discriminator mapping for $child."
            }
            # 分支可以用 const 或单值枚举收窄基类标签。只消除这一个重复字段。
            $variant = $schemas[$child]
            foreach ($part in @($variant) + $variant.allOf) {
                if (!$part.properties -or !$part.properties.Contains($key)) { continue }
                $tag = $part.properties[$key]
                if ($tag -isnot [Collections.IDictionary] -or ($tag.type -and $tag.type -cne 'string') -or
                    ($tag.Contains('const') -and ($tag.const -isnot [string] -or $tag.const -cne $label)) -or
                    ($tag.Contains('enum') -and ($tag.enum.Length -ne 1 -or $tag.enum[0] -isnot [string] -or $tag.enum[0] -cne $label))) {
                    $owner = "#/components/schemas/$(ConvertTo-SdkPointerToken $child)"
                    if ($part -ne $variant) { $owner += "/allOf/$([array]::IndexOf($variant.allOf, $part))" }
                    Stop-SdkSchemaError $Name "$owner/properties/$(ConvertTo-SdkPointerToken $key)" "tag conflicts with discriminator mapping."
                }
                $part.properties.Remove($key)
                if ($part.required) { $part.required = @($part.required | Where-Object { $_ -cne $key }) }
            }
        }
        if ($disc.mapping.psbase.Count -ne $children.Count -or $model.discriminator.mapping.psbase.Count -ne $children.Count) {
            Stop-SdkSchemaError $Name $branchLocation "inconsistent mapping for $base."
        }
        # 映射已限定了合法字符串，避免 NSwag 为同一个字段再生成一个不兼容的枚举类型。
        $tagSchema.Remove('enum')
        $tagSchema.Remove('const')
        $dispatch[$base] = @{ Key = (ConvertTo-SdkLiteral $key); Labels = $labels }
        $Union.Remove('oneOf')
        if (![object]::ReferenceEquals($Union, $model)) {
            $Union.Remove('discriminator')
            $Union.Remove('type')
            $Union.'$ref' = "#/components/schemas/$base"
        }
    }

    # 只沿 Schema 的结构位置查找内联联合。引用的模型在 components 中各自处理，避免展开递归类型。
    function Convert-BodySchema($Schema, $Location) {
        if ($Schema -isnot [Collections.IDictionary]) { return }
        if ($Schema.oneOf) { Convert-Union $Schema $Location }
        if ($Schema.items) { Convert-BodySchema $Schema.items "$Location/items" }
        if ($Schema.properties) {
            foreach ($property in $Schema.properties.GetEnumerator()) {
                Convert-BodySchema $property.Value "$Location/properties/$(ConvertTo-SdkPointerToken $property.Key)"
            }
        }
        for ($i = 0; $i -lt $Schema.allOf.Length; $i++) {
            Convert-BodySchema $Schema.allOf[$i] "$Location/allOf/$i"
        }
    }
    foreach ($entry in $schemas.GetEnumerator()) {
        Convert-BodySchema $entry.Value "#/components/schemas/$(ConvertTo-SdkPointerToken $entry.Key)"
    }
    function Convert-BodyContent($Body, $Location) {
        if (!$Body.content) { return }
        foreach ($media in $Body.content.GetEnumerator()) {
            Convert-BodySchema $media.Value.schema "$Location/content/$(ConvertTo-SdkPointerToken $media.Key)/schema"
        }
    }
    function Convert-Responses($Responses, $Location) {
        if (!$Responses) { return }
        foreach ($response in $Responses.GetEnumerator()) {
            if (!$response.Value.content) { continue }
            $ResponseBodies.Add($response.Value)
            Convert-BodyContent $response.Value "$Location/$(ConvertTo-SdkPointerToken $response.Key)"
        }
    }
    Convert-Responses $Document.components.responses '#/components/responses'
    if ($Document.components.requestBodies) {
        foreach ($entry in $Document.components.requestBodies.GetEnumerator()) {
            Convert-BodyContent $entry.Value "#/components/requestBodies/$(ConvertTo-SdkPointerToken $entry.Key)"
        }
    }
    foreach ($path in $Document.paths.GetEnumerator()) {
        foreach ($method in $path.Value.GetEnumerator()) {
            $location = "#/paths/$(ConvertTo-SdkPointerToken $path.Key)/$($method.Key)"
            Convert-Responses $method.Value.responses "$location/responses"
            $body = $method.Value.requestBody
            if (!$body) { continue }
            if ($body.'$ref' -cmatch '^#/components/requestBodies/([^/]+)$') {
                $body = $Document.components.requestBodies[$Matches[1]]
            } else {
                Convert-BodyContent $body "$location/requestBody"
            }
            $Requests.Add(@{ Operation = $method.Value; Body = $body })
        }
    }
    foreach ($entry in $schemas.GetEnumerator()) {
        $model = $entry.Value
        if ($model.discriminator.mapping -and !$model.anyOf -and !$model.oneOf -and !$dispatch.Contains($entry.Key)) {
            Convert-Union $model "#/components/schemas/$(ConvertTo-SdkPointerToken $entry.Key)" $entry.Key
        }
    }
    foreach ($base in $dispatch.Keys) { $schemas[$base].Remove('discriminator') }
    return $dispatch
}

# 两个方向沿用相同的 Schema 路径。读取响应时创建子类，发送请求时只检查，避免修改调用方的对象。
function New-SdkTypeScriptVisitors($Schemas, $Dispatch, $Bodies, [switch] $Request) {
    $cache = @{}
    $arrays = @{}
    $functions = [Collections.Generic.List[string]]::new()
    $children = @{}
    $nested = if ($Request) { 'Checks' } else { 'Nested' }
    if ($Request) {
        foreach ($base in $Dispatch.Keys) {
            $Dispatch[$base].Concrete = [ordered]@{}
            foreach ($child in $Dispatch[$base].Labels.Keys) { $children[$child] = $base }
        }
    }
    function Get-Visitor($Schema) {
        if ($Schema -isnot [Collections.IDictionary]) { return }
        if ($cache.ContainsKey($Schema)) { return $cache[$Schema] }
        if ($Schema.'$ref' -cmatch '^#/components/schemas/([^/]+)$') {
            $id = $Matches[1]
            $base = $children[$id] ?? $id
            if ($Dispatch.Contains($base)) {
                $info = $Dispatch[$base]
                if ($id -cne $base) { $info.Concrete[$id] = $info.Labels[$id] }
                # 只在实际引用时生成该方向的处理函数，子类属性可以再引用当前基类。
                if (!$info.Contains($nested)) {
                    $info[$nested] = @{}
                    foreach ($child in $info.Labels.Keys) { $info[$nested][$child] = Get-Visitor $Schemas[$child] }
                }
                if ($Request) { return "check$id" }
                return "read$id"
            }
            $cache[$Schema] = $null
            $cache[$Schema] = Get-Visitor $Schemas[$id]
            return $cache[$Schema]
        }
        if (!$Schema.items -and !$Schema.properties -and !$Schema.allOf) { return }
        # 递归模型先登记，再访问子节点。
        $name = if ($Request) { "_checkRequest$($cache.Count)" } else { "_readResponse$($cache.Count)" }
        $cache[$Schema] = $name
        if ($Schema.items) {
            $item = Get-Visitor $Schema.items
            if (!$item) { $cache[$Schema] = $null; return }
            if (!$arrays.Contains($item)) {
                $arrays[$item] = $name
                if ($Request) {
                    $functions.Add("function ${name}(value: any[]): void { value.forEach(item => $item(item)); }")
                } else {
                    $functions.Add("function ${name}(value: any[]): any[] { return value == null ? value : value.map($item); }")
                }
            }
            $cache[$Schema] = $arrays[$item]
            return $arrays[$item]
        }
        $steps = @(
            foreach ($part in $Schema.allOf) {
                $visit = Get-Visitor $part
                if (!$visit) { continue }
                if ($Request) { "    $visit(value);" } else { "    value = $visit(value);" }
            }
            if ($Schema.properties) {
                foreach ($property in $Schema.properties.GetEnumerator()) {
                    $visit = Get-Visitor $property.Value
                    if (!$visit) { continue }
                    $key = ConvertTo-SdkLiteral $property.Key
                    $assign = if (!$Request) { "value[$key] = " }
                    "    if (value[$key] != null) $assign$visit(value[$key]);"
                }
            }
        )
        if (!$steps.Count) { $cache[$Schema] = $null; return }
        if ($Request) {
            $functions.Add("function ${name}(value: any): void {`n$($steps -join "`n")`n}")
        } else {
            $functions.Add(@"
function ${name}(value: any): any {
    if (value == null) return value;
$($steps -join "`n")
    return value;
}
"@)
        }
        return $name
    }

    foreach ($entry in $Bodies) {
        if ($Request) {
            $content = $entry.Body.content
            $media = $content.'application/json'
            if (!$media -and $content) {
                $media = $content.GetEnumerator() | Where-Object Key -Match '[/+]json$' | Select-Object -First 1 -ExpandProperty Value
            }
            $entry.Operation['x-bing-sdk-check'] = Get-Visitor $media.schema
        } else {
            $schema = $entry.content.'application/json'.schema ?? ($entry.content.psbase.Values | Select-Object -First 1).schema
            $entry['x-bing-sdk-reader'] = Get-Visitor $schema
        }
    }
    return $functions
}

function New-SdkTypeScriptDispatch($Base, $Info) {
    # 与 NSwag 接口合并，保留原有字段类型，同时允许调用端使用 instanceof。
    $key = $Info.Key
    foreach ($entry in $Info.Labels.GetEnumerator()) {
        "export class $($entry.Key) { readonly $key = $($entry.Value) as const; }"
    }
    "export type $Base = " + ($Info.Labels.Keys -join ' | ') + ';'
    if ($Info.Nested) {
        "function read$Base(value: $Base): $Base {"
        "    switch (value?.[$key]) {"
        foreach ($entry in $Info.Labels.GetEnumerator()) {
            $instance = "Object.assign(new $($entry.Key)(), value)"
            $nested = $Info.Nested[$entry.Key]
            if ($nested) { $instance = "$nested($instance)" }
            "        case $($entry.Value): return $instance;"
        }
        "        default: throw new TypeError('Invalid $Base discriminator ' + $key);"
        '    }'
        '}'
    }
    if (!$Info.Checks) { return }
    foreach ($entry in $Info.Concrete.GetEnumerator()) {
        "function check$($entry.Key)(value: any): void { check$Base(value, $($entry.Value)); }"
    }
    "function check$Base(value: any, expected?: string): void {"
    "    const tag = value?.[$key];"
    "    if ((expected !== undefined && tag !== expected)"
    foreach ($entry in $Info.Labels.GetEnumerator()) {
        "        || (value instanceof $($entry.Key) && tag !== $($entry.Value))"
    }
    "    ) throw new TypeError('Conflicting $Base discriminator ' + $key);"
    '    switch (tag) {'
    foreach ($entry in $Info.Labels.GetEnumerator()) {
        $check = $Info.Checks[$entry.Key]
        if ($check) { "        case $($entry.Value): return $check(value);" }
        else { "        case $($entry.Value): return;" }
    }
    "        default: throw new TypeError('Invalid $Base discriminator ' + $key);"
    '    }'
    '}'
}
