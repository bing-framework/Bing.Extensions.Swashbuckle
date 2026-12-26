$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $root = 'artifacts/native-openapi'
    dotnet build samples/Bing.Samples.OpenApi31 -c Release -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw 'Native OpenAPI host build failed.' }
    node --test tests/contract/native31.test.cjs
    if ($LASTEXITCODE) { throw 'Native OpenAPI comparison failed.' }
    foreach ($version in '3.0', '3.1') {
        node eng/contract/check.cjs --current "$root/$version" --output "$root/lint-$version"
        if ($LASTEXITCODE) { throw "Spectral failed for $version." }
    }

    dotnet build eng/openapi-offline -c Release -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw 'Offline delivery tool build failed.' }
    node --test tests/contract/offline-delivery.test.cjs
    if ($LASTEXITCODE) { throw 'Native offline delivery failed.' }

    # 两个版本来自相同的路由，只有本样本要求生成代码一致。真实 HTTP 调用使用 3.1 产物。
    foreach ($version in '3.0', '3.1') {
        ./eng/generate-clients.ps1 -InputDirectory "$root/$version" -OutputDirectory "$root/sdk-$version"
    }
    foreach ($file in 'csharp/native.cs', 'typescript/native.ts') {
        if ((Get-FileHash "$root/sdk-3.0/$file").Hash -ne (Get-FileHash "$root/sdk-3.1/$file").Hash) {
            throw "Native 3.0 and 3.1 clients differ: $file"
        }
    }

    ./eng/generate-clients.ps1 -InputDirectory tests/sdk -DocumentNames Values31,Notices31,Dispatch31,Errors31 -OutputDirectory "$root/sdk-values"
    dotnet build tests/NativeSdkConsumer -c Release -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw 'OpenAPI 3.1 C# SDK compilation failed.' }
    node tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc --strict --target ES2022 --module commonjs --skipLibCheck `
        --typeRoots tests/SdkConsumer.TypeScript/node_modules/@types --outDir "$root/compiled" `
        tests/SdkConsumer.TypeScript/native.ts tests/SdkConsumer.TypeScript/values31.ts tests/SdkConsumer.TypeScript/notices31.ts tests/SdkConsumer.TypeScript/errors31.ts
    if ($LASTEXITCODE) { throw 'OpenAPI 3.1 TypeScript SDK compilation failed.' }
    node --test tests/sdk/native-http.test.cjs
    if ($LASTEXITCODE) { throw 'Generated SDK HTTP verification failed.' }
} finally { Pop-Location }
