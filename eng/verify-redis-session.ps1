# 在同一台测试机启动两个独立进程，只共享 Redis 和本次运行的密钥目录。
$ErrorActionPreference = 'Stop'
if (-not $env:SWAGGER_TEST_REDIS) { throw 'Set SWAGGER_TEST_REDIS to an isolated Redis test database.' }
$root = Split-Path $PSScriptRoot
$dll = Join-Path $root 'samples/Bing.Samples.Api_v10/bin/Release/net10.0/Bing.Samples.Api_v10.dll'
if (!(Test-Path $dll)) { throw 'Build Bing.Samples.Api_v10 in Release first.' }
$keys = [IO.Directory]::CreateTempSubdirectory('swagger-e03-')
$processes = @()
try {
    $urls = foreach ($instance in 'A', 'B') {
        $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
        $listener.Start()
        $url = "http://127.0.0.1:$($listener.LocalEndpoint.Port)"
        $listener.Stop()
        $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.WorkingDirectory = $root
        $start.ArgumentList.Add($dll)
        $start.ArgumentList.Add('--urls')
        $start.ArgumentList.Add($url)
        $start.Environment['Swagger__Redis'] = $env:SWAGGER_TEST_REDIS
        $start.Environment['Swagger__SharedKeys'] = $keys.FullName
        $start.Environment['Swagger__ApplicationName'] = $keys.Name
        $start.Environment['Logging__LogLevel__Default'] = 'Error'
        $server = [Diagnostics.Process]::Start($start)
        $processes += $server
        $deadline = [DateTime]::UtcNow.AddSeconds(30)
        while ($true) {
            if ($server.HasExited) { throw "Sample $instance exited: $($server.ExitCode)" }
            if ([DateTime]::UtcNow -gt $deadline) { throw "Sample $instance did not start" }
            try {
                $null = Invoke-WebRequest "$url/docs/login.html" -TimeoutSec 2
                break
            } catch { Start-Sleep -Milliseconds 150 }
        }
        $url
    }
    node (Join-Path $root 'tests/browser/redis-session.cjs') @urls
    if ($LASTEXITCODE) { throw 'Redis session browser test failed' }
} finally {
    foreach ($server in $processes) {
        if (!$server.HasExited) { $server.Kill(); $server.WaitForExit() }
        $server.Dispose()
    }
    if ($keys.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and $keys.Name -like 'swagger-e03-*') {
        Remove-Item -LiteralPath $keys.FullName -Recurse -Force
    }
}
