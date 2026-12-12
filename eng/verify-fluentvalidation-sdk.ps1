$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
    python eng/sdk/check-numeric-boundaries.py artifacts/fluentvalidation/openapi/openapi-v1.json artifacts/fluentvalidation/sdk-numeric-report.json
    if ($LASTEXITCODE -ne 0) { throw 'SDK numeric compatibility report failed.' }
    # Canonical generation is retained separately, including the documented UInt64 tool limitation.
    & ./eng/generate-clients.ps1 -InputDirectory artifacts/fluentvalidation/openapi -OutputDirectory artifacts/fluentvalidation/sdk-full
    python eng/prepare-fluentvalidation-sdk-fixture.py
    if ($LASTEXITCODE -ne 0) { throw 'Canonical document or SDK fixture verification failed.' }
    & ./eng/generate-clients.ps1 -InputDirectory artifacts/fluentvalidation/sdk-fixture -OutputDirectory artifacts/fluentvalidation/sdk
    foreach ($taskFramework in @('net6.0','net10.0')) {
        dotnet run --project tests/FluentValidation.SdkConsumer -c Release -f $taskFramework
        if ($LASTEXITCODE -ne 0) { throw "Generated C# consumer failed: $taskFramework" }
    }
    if (!(Test-Path tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc)) {
        Push-Location tests/SdkConsumer.TypeScript
        try {
            npm ci
            if ($LASTEXITCODE -ne 0) { throw 'Unable to restore the pinned TypeScript compiler.' }
        } finally { Pop-Location }
    }
    node tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc -p tests/SdkConsumer.TypeScript/tsconfig.fluentvalidation.json
    if ($LASTEXITCODE -ne 0) { throw 'Generated TypeScript consumer failed.' }
    dotnet build samples/Bing.Samples.FluentValidation -c Release -f net10.0
    if ($LASTEXITCODE -ne 0) { throw 'HTTP sample build failed.' }
    node eng/sdk/verify-fluentvalidation-http.cjs
    if ($LASTEXITCODE -ne 0) { throw 'Generated FV clients failed actual HTTP integration.' }
    Write-Output 'FV_SDK_SUPPORTED_RANGE_PASS: C# net6/net10 and TypeScript; UInt64 tool limitation recorded separately.'
} finally { Pop-Location }
