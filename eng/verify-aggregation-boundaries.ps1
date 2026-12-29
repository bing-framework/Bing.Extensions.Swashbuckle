param(
    [string]$OutputDirectory = 'artifacts/optimization-20261202/parser-probe',
    [ValidateSet('net8.0', 'net9.0', 'net10.0')][string]$Framework = 'net10.0'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Push-Location $repo
try {
    $output = [IO.Path]::GetFullPath($OutputDirectory, $repo)
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    dotnet build tests/Aggregation.ParserProbe/Aggregation.ParserProbe.csproj -c Release -f $Framework *> (Join-Path $output 'build.log')
    if ($LASTEXITCODE -ne 0) { throw 'Parser probe build failed; see build.log.' }
    $dll = Join-Path $repo "tests/Aggregation.ParserProbe/bin/Release/$Framework/Aggregation.ParserProbe.dll"
    $results = @()
    foreach ($mode in @('valid', 'deep-json', 'deep-yaml', 'recursive-alias', 'expanded-alias')) {
        $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
        $start.ArgumentList.Add($dll)
        $start.ArgumentList.Add($mode)
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $process = [Diagnostics.Process]::Start($start)
        try {
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            $finished = $process.WaitForExit(30000)
            if (-not $finished) { $process.Kill($true); $process.WaitForExit() }
            $text = $stdout.GetAwaiter().GetResult()
            [IO.File]::WriteAllText((Join-Path $output "$mode.stdout.txt"), $text)
            [IO.File]::WriteAllText((Join-Path $output "$mode.stderr.txt"), $stderr.GetAwaiter().GetResult())
            $passed = $finished -and $process.ExitCode -eq 0 -and $text.Contains("PARSER_PROBE_PASS $mode")
            $results += [ordered]@{ mode=$mode; expected=$(if ($mode -eq 'valid') {'EXPECTED_SUCCESS'} else {'EXPECTED_RESOURCE_REJECTION'}); passed=$passed; timedOut=(-not $finished); exitCode=$process.ExitCode }
            if (-not $passed) { throw "Parser boundary failed: $mode" }
        } finally { $process.Dispose() }
    }
} finally {
    if ($results) {
        [ordered]@{ framework=$Framework; timeoutSeconds=30; assemblySha256=(Get-FileHash $dll).Hash; cases=$results } |
            ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $output 'result.json') -Encoding utf8
    }
    Pop-Location
}
