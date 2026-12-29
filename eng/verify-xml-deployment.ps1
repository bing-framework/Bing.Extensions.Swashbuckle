[CmdletBinding()]
param(
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]*$')]
    [string] $RunName = ('run-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [string[]] $CompilerSdkVersion = @('3.1.426', '6.0.428', '8.0.424', '10.0.400'),
    [ValidateSet('net6.0', 'net10.0')]
    [string[]] $Frameworks = @('net6.0', 'net10.0'),
    [string] $FixtureReferenceVersion = '6.0.36',
    [string] $RuntimeIdentifier = 'win-x64',
    [string] $PublishRuntimeVersion = '10.0.11',
    [ValidateRange(30, 1800)]
    [int] $CommandTimeoutSeconds = 300,
    [switch] $SkipPublish
)

$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifactRoot = Join-Path $repoRoot 'artifacts/xml-deployment-20261212'
$runRoot = Join-Path $artifactRoot $RunName
if (Test-Path -LiteralPath $runRoot) {
    throw "The evidence directory already exists: $runRoot. Choose a fresh -RunName; previous evidence is immutable."
}
[IO.Directory]::CreateDirectory($runRoot) | Out-Null
$projectPath = Join-Path $repoRoot 'tests/XmlDeploymentProbe/XmlDeploymentProbe.csproj'
$fixtureSource = Join-Path $repoRoot 'tests/XmlDeploymentProbe/Fixtures.cs'
$dotnetPath = (Get-Command dotnet -ErrorAction Stop).Source
$dotnetRoot = Split-Path -Parent $dotnetPath
$commands = [Collections.Generic.List[object]]::new()
$cells = [Collections.Generic.List[object]]::new()
$fixtures = [Collections.Generic.List[object]]::new()

function Get-SourceScope {
    $paths = @(
        Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src/Bing.Extensions.Swashbuckle/Bing/Swashbuckle/XmlComments') -File -Filter '*.cs'
        Get-ChildItem -LiteralPath (Join-Path $repoRoot 'tests/XmlDeploymentProbe') -File -Filter '*.cs'
        Get-Item -LiteralPath $projectPath, (Join-Path $repoRoot 'eng/verify-xml-deployment.ps1'), (Join-Path $repoRoot 'asset/props/swashbuckle.props')
    )
    @($paths | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($repoRoot, $_.FullName).Replace('\', '/')
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }
    })
}

function Invoke-ProbeCommand {
    param([string] $Name, [string] $Executable, [string[]] $Arguments)
    $logPath = Join-Path $runRoot ($Name + '.log')
    [IO.Directory]::CreateDirectory((Split-Path -Parent $logPath)) | Out-Null
    Write-Host "Running $Name"
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $Executable
    $startInfo.WorkingDirectory = $repoRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR'] = Join-Path $runRoot 'bundle-extraction'
    foreach ($argument in $Arguments) { $startInfo.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $null = $process.Start()
    $standardOutput = $process.StandardOutput.ReadToEndAsync()
    $standardError = $process.StandardError.ReadToEndAsync()
    $finished = $process.WaitForExit($CommandTimeoutSeconds * 1000)
    if (-not $finished) {
        $process.Kill($true)
        $process.WaitForExit()
    }
    $timer.Stop()
    $stdout = $standardOutput.GetAwaiter().GetResult()
    $stderr = $standardError.GetAwaiter().GetResult()
    $exitCode = if ($finished) { $process.ExitCode } else { 124 }
    $record = [ordered]@{
        name = $Name
        executable = $Executable
        arguments = $Arguments
        exitCode = $exitCode
        timedOut = -not $finished
        elapsedSeconds = [Math]::Round($timer.Elapsed.TotalSeconds, 3)
        log = [IO.Path]::GetRelativePath($runRoot, $logPath).Replace('\', '/')
    }
    $commands.Add($record)
    $commandLine = [ordered]@{ executable = $Executable; arguments = $Arguments } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText($logPath, $commandLine + [Environment]::NewLine + $stdout + [Environment]::NewLine + $stderr)
    $process.Dispose()
    if ($exitCode -ne 0) { Write-Host "Failed $Name (exit $exitCode); see $logPath" }
    [pscustomobject]@{ ExitCode = $exitCode; StandardOutput = $stdout; StandardError = $stderr }
}

function Invoke-ProbeCell {
    param([string] $Name, [string] $Executable, [string[]] $PrefixArguments,
        [string] $Mode, [string] $FixturePath, [string] $XmlPath, [string] $Compiler,
        [ValidateSet('readable', 'unavailable')][string] $ExpectedMetadata)
    $cellRoot = Join-Path $runRoot ('cells/' + $Name)
    [IO.Directory]::CreateDirectory($cellRoot) | Out-Null
    $resultPath = Join-Path $cellRoot 'result.json'
    $arguments = @($PrefixArguments) + @(
        '--mode', $Mode, '--fixture', $FixturePath, '--xml', $XmlPath,
        '--result', $resultPath, '--work-directory', (Join-Path $cellRoot 'inputs'),
        '--compiler', $Compiler, '--expected-metadata', $ExpectedMetadata
    )
    $execution = Invoke-ProbeCommand -Name ('cells/' + $Name + '/run') -Executable $Executable -Arguments $arguments
    $report = if (Test-Path -LiteralPath $resultPath) { Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json } else { $null }
    $passed = $execution.ExitCode -eq 0 -and $null -ne $report -and $report.Passed
    $binaryPath = if ($PrefixArguments.Count -gt 0) { $PrefixArguments[0] } else { $Executable }
    $cells.Add([ordered]@{
        name = $Name
        status = if ($passed) { 'PASS' } else { 'FAIL' }
        expectedMetadata = $ExpectedMetadata
        expectedOutcome = if ($ExpectedMetadata -eq 'readable') { 'equal-direct-binding-and-explicit-default-root-slot-resolve; unproved-cases-rejected' } else { 'generic-reference-and-explicit-default-slot-conservatively-rejected; explicit-text-control-resolves' }
        checks = if ($report) { @($report.Cases).Count } else { 0 }
        passedChecks = if ($report) { @($report.Cases | Where-Object Passed).Count } else { 0 }
        binary = $binaryPath
        binarySha256 = (Get-FileHash -LiteralPath $binaryPath -Algorithm SHA256).Hash
        evidence = [IO.Path]::GetRelativePath($runRoot, $resultPath).Replace('\', '/')
    })
    if ($report) { Write-Host $execution.StandardOutput.Trim() }
}

function Add-BlockedCell {
    param([string] $Name, [string] $Reason)
    $cells.Add([ordered]@{ name = $Name; status = 'BLOCKED'; reason = $Reason })
}

$sourceBefore = Get-SourceScope
$manifest = [ordered]@{
    schemaVersion = 1
    runName = $RunName
    startedUtc = [DateTime]::UtcNow.ToString('o')
    baseCommit = (& git -C $repoRoot rev-parse HEAD | Out-String).Trim()
    configuration = [ordered]@{
        compilerSdks = $CompilerSdkVersion
        fixtureLanguageVersion = '8.0'
        fixtureReferenceVersion = $FixtureReferenceVersion
        frameworks = $Frameworks
        publishFramework = 'net10.0'
        runtimeIdentifier = $RuntimeIdentifier
        publishRuntimeVersion = $PublishRuntimeVersion
        commandTimeoutSeconds = $CommandTimeoutSeconds
        skipPublish = [bool]$SkipPublish
        requestedConcurrency = 1
        maxActualParallelism = 1
    }
    changeImpact = [ordered]@{
        changedFiles = @('tests/XmlDeploymentProbe/*', 'eng/verify-xml-deployment.ps1', 'docs/xml-deployment-matrix.md')
        changedProjects = @('XmlDeploymentProbe')
        changedPublicContracts = @()
        changedRuntimePaths = @('probe source-links production XML builder and inheritance resolver')
        changedProviders = @()
        changedTFMs = @()
        changedBuildPackaging = @('isolated consumer publish only')
        changedBenchmarkHarness = $false
        changedDocsOnly = $false
        affectedDependents = @()
        riskLevel = 'MEDIUM'
    }
    sourceScopeBefore = $sourceBefore
    fixtures = $fixtures
    commands = $commands
    cells = $cells
}

try {
    $null = Invoke-ProbeCommand -Name 'environment/dotnet-info' -Executable $dotnetPath -Arguments @('--info')
    $referenceRoot = Join-Path $dotnetRoot ('packs/Microsoft.NETCore.App.Ref/' + $FixtureReferenceVersion + '/ref/net6.0')
    if (-not (Test-Path -LiteralPath $referenceRoot)) { throw "Fixture reference pack unavailable: $referenceRoot" }
    $referenceArguments = @(Get-ChildItem -LiteralPath $referenceRoot -File -Filter '*.dll' | Sort-Object Name | ForEach-Object { '/reference:"' + $_.FullName + '"' })
    foreach ($sdk in $CompilerSdkVersion) {
        $compilerPath = Join-Path $dotnetRoot ('sdk/' + $sdk + '/Roslyn/bincore/csc.dll')
        if (-not (Test-Path -LiteralPath $compilerPath)) {
            Add-BlockedCell -Name ('compiler-' + $sdk) -Reason "Compiler SDK not installed: $compilerPath"
            continue
        }
        $version = Invoke-ProbeCommand -Name ('compiler/' + $sdk + '/version') -Executable $dotnetPath -Arguments @('exec', $compilerPath, '-version')
        $fixtureRoot = Join-Path $runRoot ('compiler/' + $sdk)
        $assemblyPath = Join-Path $fixtureRoot 'XmlDeploymentFixture.dll'
        $xmlPath = Join-Path $fixtureRoot 'compiler-comments.xml'
        $responsePath = Join-Path $fixtureRoot 'compile.rsp'
        $response = @('/nostdlib+', '/target:library', '/langversion:8.0', '/nullable:enable', '/deterministic+', '/nologo', '/warnaserror+', '/nowarn:1591',
            ('/out:"' + $assemblyPath + '"'), ('/doc:"' + $xmlPath + '"')) + $referenceArguments + @('"' + $fixtureSource + '"')
        [IO.File]::WriteAllLines($responsePath, $response)
        $compile = Invoke-ProbeCommand -Name ('compiler/' + $sdk + '/compile') -Executable $dotnetPath -Arguments @('exec', $compilerPath, '/noconfig', ('@' + $responsePath))
        if ($compile.ExitCode -ne 0) {
            Add-BlockedCell -Name ('compiler-' + $sdk) -Reason 'Fixture compilation failed; inspect compiler log.'
            continue
        }
        $fixtures.Add([ordered]@{
            sdk = $sdk
            compilerVersion = $version.StandardOutput.Trim()
            compilerSha256 = (Get-FileHash -LiteralPath $compilerPath -Algorithm SHA256).Hash
            assembly = $assemblyPath
            assemblySha256 = (Get-FileHash -LiteralPath $assemblyPath -Algorithm SHA256).Hash
            xml = $xmlPath
            xmlSha256 = (Get-FileHash -LiteralPath $xmlPath -Algorithm SHA256).Hash
        })
    }

    foreach ($framework in $Frameworks) {
        $buildRoot = Join-Path $runRoot ('host/' + $framework)
        $objPath = Join-Path $buildRoot 'obj/'
        $binPath = Join-Path $buildRoot 'bin/'
        $build = Invoke-ProbeCommand -Name ('host/' + $framework + '/build') -Executable $dotnetPath -Arguments @(
            'build', $projectPath, '-c', 'Release', '-f', $framework, '-o', $binPath,
            ('-p:BaseIntermediateOutputPath=' + $objPath), ('-p:MSBuildProjectExtensionsPath=' + $objPath), '-nologo')
        if ($build.ExitCode -ne 0) {
            Add-BlockedCell -Name ('host-' + $framework) -Reason 'Probe host build failed; inspect build log.'
            continue
        }
        $hostPath = Join-Path $binPath 'XmlDeploymentProbe.dll'
        foreach ($fixture in $fixtures) {
            foreach ($mode in @('file', 'memory')) {
                Invoke-ProbeCell -Name ($framework + '-' + $fixture.sdk + '-' + $mode) -Executable $dotnetPath -PrefixArguments @($hostPath) `
                    -Mode $mode -FixturePath $fixture.assembly -XmlPath $fixture.xml -Compiler $fixture.compilerVersion `
                    -ExpectedMetadata $(if ($mode -eq 'file') { 'readable' } else { 'unavailable' })
            }
        }
        Invoke-ProbeCell -Name ($framework + '-self') -Executable $dotnetPath -PrefixArguments @($hostPath) `
            -Mode 'self' -FixturePath 'self' -XmlPath (Join-Path $binPath 'fixture-comments.xml') -Compiler 'host SDK (see build and environment logs)' -ExpectedMetadata readable
    }

    if (-not $SkipPublish) {
        $publishModes = @(
            @{ Name = 'self-contained'; SingleFile = $false; Extract = $false; Trimmed = $false; Metadata = 'readable' },
            @{ Name = 'single-file'; SingleFile = $true; Extract = $false; Trimmed = $false; Metadata = 'unavailable' },
            @{ Name = 'single-file-extracted'; SingleFile = $true; Extract = $true; Trimmed = $false; Metadata = 'readable' },
            @{ Name = 'trimmed-rooted'; SingleFile = $false; Extract = $false; Trimmed = $true; Metadata = 'readable' },
            @{ Name = 'trimmed-single-file-rooted'; SingleFile = $true; Extract = $false; Trimmed = $true; Metadata = 'unavailable' }
        )
        foreach ($mode in $publishModes) {
            $publishRoot = Join-Path $runRoot ('publish/' + $mode.Name)
            $objPath = Join-Path $publishRoot 'obj/'
            $binPath = Join-Path $publishRoot 'bin/'
            $outPath = Join-Path $publishRoot 'app/'
            $publish = Invoke-ProbeCommand -Name ('publish/' + $mode.Name + '/publish') -Executable $dotnetPath -Arguments @(
                'publish', $projectPath, '-c', 'Release', '-f', 'net10.0', '-r', $RuntimeIdentifier, '--self-contained', 'true', '-o', $outPath,
                ('-p:BaseIntermediateOutputPath=' + $objPath), ('-p:MSBuildProjectExtensionsPath=' + $objPath), ('-p:OutputPath=' + $binPath),
                ('-p:RuntimeFrameworkVersion=' + $PublishRuntimeVersion), ('-p:PublishSingleFile=' + $mode.SingleFile.ToString().ToLowerInvariant()),
                ('-p:IncludeAllContentForSelfExtract=' + $mode.Extract.ToString().ToLowerInvariant()),
                ('-p:PublishTrimmed=' + $mode.Trimmed.ToString().ToLowerInvariant()), '-p:TrimMode=full', '-nologo')
            if ($publish.ExitCode -ne 0) {
                Add-BlockedCell -Name $mode.Name -Reason 'Publish failed; inspect publish log. This is not successful deployment evidence.'
                continue
            }
            $exeSuffix = if ($RuntimeIdentifier.StartsWith('win-')) { '.exe' } else { '' }
            $executable = Join-Path $outPath ('XmlDeploymentProbe' + $exeSuffix)
            $publishedXml = Join-Path $outPath 'fixture-comments.xml'
            if (-not (Test-Path -LiteralPath $publishedXml)) {
                Copy-Item -LiteralPath (Join-Path $binPath 'fixture-comments.xml') -Destination $publishedXml
            }
            Invoke-ProbeCell -Name $mode.Name -Executable $executable -PrefixArguments @() `
                -Mode 'self' -FixturePath 'self' -XmlPath $publishedXml -Compiler 'host SDK (see publish and environment logs)' -ExpectedMetadata $mode.Metadata
        }
    }
}
catch {
    $manifest.fatalError = $_.ToString()
    Write-Host $manifest.fatalError
}
finally {
    $sourceAfter = Get-SourceScope
    $manifest.sourceScopeAfter = $sourceAfter
    $manifest.candidateConsistent = ($sourceBefore | ConvertTo-Json -Depth 8 -Compress) -eq ($sourceAfter | ConvertTo-Json -Depth 8 -Compress)
    $manifest.finishedUtc = [DateTime]::UtcNow.ToString('o')
    $manifest.passed = -not $manifest.Contains('fatalError') -and $manifest.candidateConsistent -and $cells.Count -gt 0 -and @($cells | Where-Object { $_.status -ne 'PASS' }).Count -eq 0
    [IO.File]::WriteAllText((Join-Path $runRoot 'manifest.json'), ($manifest | ConvertTo-Json -Depth 14))
}

Write-Host "Evidence: $runRoot"
Write-Host ("Cells: {0}/{1}; candidate consistent: {2}" -f @($cells | Where-Object { $_.status -eq 'PASS' }).Count, $cells.Count, $manifest.candidateConsistent)
if (-not $manifest.passed) { exit 1 }
