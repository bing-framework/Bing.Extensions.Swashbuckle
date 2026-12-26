# 从干净源码验证构建、SDK 与 MSBuild

以下步骤在 Windows 和 PowerShell 7 下验证。准备 .NET 10 SDK（版本选择见 `global.json`）、.NET 6 和 10 的 ASP.NET Core 运行时、Node.js 22 与 npm。首次还原需要访问 NuGet、npm、Maven Central 和 Playwright 下载服务。Python 3 用于打包测试。

从完整检出或源码包解压后的仓库根目录开始。无需复制已有的 `artifacts`、`output`、`bin`、`obj`、`node_modules` 或全局 NSwag。运行以下命令前请打开新 PowerShell 会话，避免覆盖日常缓存配置。若任何命令失败，先查看该步骤的错误。

## 使用空缓存并构建

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$cache = (New-Item -ItemType Directory -Path (Join-Path $env:TEMP ([guid]::NewGuid().ToString('N')))).FullName
$env:NUGET_PACKAGES = "$cache/packages"
$env:NUGET_HTTP_CACHE_PATH = "$cache/http"
$env:DOTNET_CLI_HOME = "$cache/cli"
$env:npm_config_cache = "$cache/npm"
$env:PLAYWRIGHT_BROWSERS_PATH = "$cache/browsers"
dotnet restore Bing.Extensions.Swashbuckle.sln --source https://api.nuget.org/v3/index.json --no-http-cache
dotnet build Bing.Extensions.Swashbuckle.sln -c Release --no-restore
foreach ($p in 'eng/contract','tests/SdkConsumer.TypeScript','eng/scalar','tests/browser') {
    npm ci --prefix $p --ignore-scripts --no-audit --no-fund
}
```

## 启用真实浏览器测试

缺少资源时，Scalar 和 Knife4j 测试会跳过相应方法。需要完整验证时，在同一会话继续运行。

```powershell
node tests/browser/node_modules/playwright/cli.js install chromium --only-shell
$env:BING_SCALAR_BROWSER = (Resolve-Path tests/browser/scalar-compat.cjs).Path
$env:BING_SCALAR_SCRIPT = (Resolve-Path eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js).Path
$env:BING_SCALAR_EVIDENCE = (New-Item -ItemType Directory -Force artifacts/phase10/scalar).FullName
$env:BING_KNIFE4J_JAR = "$cache/knife4j.jar"
Invoke-WebRequest 'https://repo.maven.apache.org/maven2/com/github/xiaoymin/knife4j-openapi3-ui/4.5.0/knife4j-openapi3-ui-4.5.0.jar' -OutFile $env:BING_KNIFE4J_JAR
if ((Get-FileHash $env:BING_KNIFE4J_JAR).Hash -ne '5D50EC693A1FFD5CC3CDC8B924D9A937512FB91854B35C2EDC97436F4DEBDD47') { throw 'Knife4j SHA-256 mismatch' }
$env:BING_KNIFE4J_BROWSER = (Resolve-Path tests/browser/knife4j.cjs).Path
$env:BING_KNIFE4J_EVIDENCE = (New-Item -ItemType Directory -Force artifacts/phase10/knife4j).FullName
dotnet test Bing.Extensions.Swashbuckle.sln -c Release --no-build
```

## 验证独立工具链

```powershell
python -m unittest discover -s tests/packaging -v
./eng/verify-sdk.ps1
node --test tests/msbuild/build.test.cjs
./eng/verify-native-openapi.ps1
```

检查 SDK 输出的 `SDK_GENERATION_PASS` 路径属于本次副本，最后应看到 `SDK_VERIFICATION_PASS`。PowerShell 中的相对输入和输出目录以调用脚本时的当前位置为准。MSBuild 测试会在包含空格的独立项目目录中验证接入、编译和错误传播。详见 [MSBuild 指南](msbuild.md)和[原生 OpenAPI 验证](native-openapi31.md)。

本流程不批准历史契约基线，不推送包。旧框架单独测试、Redis 部署、生产性能和远程 CI 另行验证。
