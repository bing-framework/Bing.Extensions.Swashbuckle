$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
Push-Location $taskRoot
try {
    ./eng/export-documents.ps1 -OutputDirectory artifacts/sdk/openapi
    ./eng/generate-clients.ps1 -InputDirectory artifacts/sdk/openapi -OutputDirectory artifacts/sdk
    dotnet build tests/SdkConsumer.CSharp/SdkConsumer.CSharp.csproj -c Release -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Generated C# SDK compilation failed.' }
    Push-Location tests/SdkConsumer.TypeScript
    try {
        npm ci --ignore-scripts --no-fund
        if ($LASTEXITCODE -ne 0) { throw 'SDK TypeScript tool restore failed.' }
        npm audit --audit-level=high
        if ($LASTEXITCODE -ne 0) { throw 'SDK TypeScript dependency audit failed.' }
        npm run build
        if ($LASTEXITCODE -ne 0) { throw 'Generated TypeScript SDK compilation failed.' }
    } finally { Pop-Location }
    node --test tests/sdk/generation.test.cjs
    if ($LASTEXITCODE -ne 0) { throw 'SDK generation regression failed.' }
    node eng/sdk/verify-http.cjs
    if ($LASTEXITCODE -ne 0) { throw 'Generated SDK HTTP integration failed.' }
    Write-Output 'SDK_VERIFICATION_PASS'
} finally { Pop-Location }
