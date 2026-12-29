#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('net6.0', 'net8.0', 'net9.0', 'net10.0')]
    [string] $Framework = 'net10.0',
    [string] $PackageVersion,
    [string] $EvidenceDirectory = 'artifacts/optional-package-consumer',
    [switch] $BrowserUI,
    [switch] $SkipPack,
    [string] $PackageDirectory
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'tests/OptionalModules.PackageConsumer/OptionalModules.PackageConsumer.csproj'
$ids = @('Bing.Extensions.Swashbuckle', 'Bing.Extensions.Swashbuckle.Scalar', 'Bing.Extensions.Swashbuckle.Aggregation', 'Bing.Extensions.Swashbuckle.Knife4j')
if ($Framework -eq 'net6.0') { $ids = $ids[0..1] }
$expectedChecks = if ($Framework -eq 'net6.0') { 5 } else { 13 }
$expectedHttp = if ($Framework -eq 'net6.0') { 4 } else { 10 }
$run = Join-Path ([IO.Path]::GetFullPath($EvidenceDirectory, $repo)) ((Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$feed = Join-Path $run 'packages'
$cache = Join-Path $run 'nuget/packages'
$intermediate = (Join-Path $run 'obj') + [IO.Path]::DirectorySeparatorChar
$output = Join-Path $run 'bin'
$commands = [Collections.Generic.List[object]]::new()
$provenance = @()
$candidatePackages = @()
$savedEnvironment = @{}
$status = 'FAIL'
$failure = $null
New-Item -ItemType Directory -Force -Path $feed | Out-Null

function Invoke-Dotnet([string] $Name, [string[]] $Arguments, [int] $TimeoutSeconds = 300) {
    Write-Host "$Name -> $run/$Name.log"
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.WorkingDirectory = $repo
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $finished = $process.WaitForExit($TimeoutSeconds * 1000)
        if (-not $finished) { $process.Kill($true); $process.WaitForExit() }
        $text = $stdout.GetAwaiter().GetResult()
        $errorText = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText((Join-Path $run "$Name.log"), $text + $errorText)
        $commands.Add([ordered]@{ name=$Name; arguments=$Arguments; timeoutSeconds=$TimeoutSeconds; timedOut=(-not $finished); exitCode=$process.ExitCode; elapsedSeconds=$timer.Elapsed.TotalSeconds })
        if (-not $finished -or $process.ExitCode -ne 0) { throw "$Name failed (exit $($process.ExitCode), timeout=$(-not $finished)); see $run/$Name.log." }
        return $text.Trim()
    } finally { $process.Dispose() }
}

function Write-Json([string] $Path, $Value) {
    $Value | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $Path -Encoding utf8
}

function File-Hash([string] $Path) { return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Read-Candidate([string] $Id, [string] $Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $nuspec = @($archive.Entries | Where-Object { $_.FullName -like '*.nuspec' })
        if ($nuspec.Count -ne 1) { throw "Expected one nuspec: $Path" }
        $reader = [IO.StreamReader]::new($nuspec[0].Open())
        try { [xml]$metadata = $reader.ReadToEnd() } finally { $reader.Dispose() }
        if ($metadata.package.metadata.id -cne $Id -or $metadata.package.metadata.version -cne $PackageVersion) { throw "Candidate package identity mismatch: $Path" }
        $entryName = "lib/$Framework/$Id.dll"
        $entry = $archive.GetEntry($entryName)
        if ($null -eq $entry) { throw "Candidate package has no $entryName" }
        $stream = $entry.Open()
        $hasher = [Security.Cryptography.SHA256]::Create()
        try { $assemblyHash = [Convert]::ToHexString($hasher.ComputeHash($stream)).ToLowerInvariant() }
        finally { $hasher.Dispose(); $stream.Dispose() }
        return [ordered]@{ id=$Id; version=$PackageVersion; path=$Path; sha256=(File-Hash $Path); assemblyEntry=$entryName; assemblySha256=$assemblyHash }
    } finally { $archive.Dispose() }
}

try {
    $null = Invoke-Dotnet 'dotnet-info' @('--info')
    if ($SkipPack -and [string]::IsNullOrWhiteSpace($PackageDirectory)) { throw '-SkipPack requires -PackageDirectory containing the local nupkgs for the selected framework.' }
    if (-not $SkipPack -and -not [string]::IsNullOrWhiteSpace($PackageDirectory)) { throw '-PackageDirectory is used only with -SkipPack; normal runs pack into their isolated evidence feed.' }
    $sourceVersion = Invoke-Dotnet 'version-core' @('msbuild', "src/$($ids[0])/$($ids[0]).csproj", '-getProperty:PackageVersion', '-nologo')
    if ([string]::IsNullOrWhiteSpace($PackageVersion)) { $PackageVersion = $sourceVersion }
    if ($PackageVersion -notmatch '^[0-9][0-9A-Za-z.+-]*$') { throw "Invalid candidate version: $PackageVersion" }
    $packIds = $ids
    if ($BrowserUI) {
        if ($Framework -eq 'net6.0') { throw 'The combined browser test requires .NET 8 or later.' }
        $packIds += @('Bing.Extensions.Swashbuckle.Scalar.Assets', 'Bing.Extensions.Swashbuckle.Knife4j.Assets')
    }
    if (-not $SkipPack) {
        if ($PackageVersion -cne $sourceVersion) { throw 'Requested version differs from the source PackageVersion; this gate never rewrites package versions.' }
        foreach ($id in $packIds) {
            if ($id -ne $ids[0]) {
                $version = Invoke-Dotnet "version-$id" @('msbuild', "src/$id/$id.csproj", '-getProperty:PackageVersion', '-nologo')
                if ($version -cne $PackageVersion) { throw "$id source PackageVersion differs from core." }
            }
            $null = Invoke-Dotnet "pack-$id" @('pack', "src/$id/$id.csproj", '-c', 'Release', '-o', $feed)
        }
    } else {
        $inputFeed = [IO.Path]::GetFullPath($PackageDirectory, $repo)
        foreach ($id in $packIds) {
            Copy-Item -LiteralPath (Join-Path $inputFeed "$id.$PackageVersion.nupkg") -Destination $feed
        }
    }
    foreach ($id in $ids) { $candidatePackages += Read-Candidate $id (Join-Path $feed "$id.$PackageVersion.nupkg") }
    Write-Json (Join-Path $run 'candidate-packages.json') ([ordered]@{ packageVersion=$PackageVersion; packedByThisRun=(-not $SkipPack); packages=$candidatePackages })

    # Every run gets a fresh cache, so same-version local candidates cannot reuse stale Bing assemblies.
    $environment = @{
        NUGET_PACKAGES=$cache
        NUGET_HTTP_CACHE_PATH=(Join-Path $run 'nuget/http-cache')
        NUGET_PLUGINS_CACHE_PATH=(Join-Path $run 'nuget/plugins-cache')
    }
    foreach ($key in $environment.Keys) {
        $savedEnvironment[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $environment[$key], 'Process')
    }
    [xml]$config = Get-Content -Raw -LiteralPath (Join-Path $repo 'tests/OptionalModules.PackageConsumer/NuGet.Config')
    $localSource = $config.configuration.packageSources.add | Where-Object { $_.key -eq 'local-candidate' }
    $localSource.value = $feed
    $configPath = Join-Path $run 'NuGet.Config'
    $config.Save($configPath)
    Write-Json (Join-Path $run 'environment.json') ([ordered]@{
        os=[Runtime.InteropServices.RuntimeInformation]::OSDescription; powershell=$PSVersionTable.PSVersion.ToString()
        framework=$Framework; packageVersion=$PackageVersion; feed=$feed; isolatedCache=$cache
        sourceMapping='Bing.Extensions.Swashbuckle* -> local-candidate; * -> nuget.org'
        scopeFiles=@(@('eng/verify-optional-package-consumer.ps1', '.github/workflows/optional-modules.yml', 'tests/browser/package-ui.cjs', 'tests/browser/ui-visual.cjs') + @(
            Get-ChildItem -LiteralPath (Join-Path $repo 'tests/OptionalModules.PackageConsumer') -File | ForEach-Object { [IO.Path]::GetRelativePath($repo, $_.FullName) }
        ) | ForEach-Object { [ordered]@{ path=$_; sha256=(File-Hash (Join-Path $repo $_)) } })
    })
    [xml]$consumer = Get-Content -Raw -LiteralPath $project
    if (@($consumer.Project.ItemGroup.ProjectReference | Where-Object { $null -ne $_ }).Count -ne 0) { throw 'The package consumer must not contain ProjectReference.' }
    $properties = @("-p:TargetFrameworks=$Framework", "-p:TestPackageVersion=$PackageVersion", "-p:BaseIntermediateOutputPath=$intermediate", "-p:MSBuildProjectExtensionsPath=$intermediate", '-p:RestoreFallbackFolders=', '-p:RestoreAdditionalProjectFallbackFolders=')
    if ($BrowserUI) { $properties += '-p:TestUIAssets=true' }
    $null = Invoke-Dotnet 'restore' (@('restore', $project, '--configfile', $configPath, '--packages', $cache, '--no-cache') + $properties)
    $null = Invoke-Dotnet 'build' (@('build', $project, '-c', 'Release', '--no-restore', '--output', $output) + $properties)

    $assets = Get-Content -Raw -LiteralPath (Join-Path $intermediate 'project.assets.json') | ConvertFrom-Json -AsHashtable
    if (@($assets.libraries.Values | Where-Object { $_.type -eq 'project' }).Count -ne 0) { throw 'Restore resolved a project reference.' }
    foreach ($candidate in $candidatePackages) {
        $key = @($assets.libraries.Keys | Where-Object { $_ -ieq "$($candidate.id)/$PackageVersion" })
        if ($key.Count -ne 1 -or $assets.libraries[$key[0]].type -ne 'package') { throw "Restore did not resolve exactly one candidate $($candidate.id)." }
        $installed = Join-Path $cache $assets.libraries[$key[0]].path
        $metadata = Get-Content -Raw -LiteralPath (Join-Path $installed '.nupkg.metadata') | ConvertFrom-Json
        $source = [string]$metadata.source
        if ($source.StartsWith('file:', [StringComparison]::OrdinalIgnoreCase)) { $source = ([Uri]$source).LocalPath }
        if ([IO.Path]::GetFullPath($source).TrimEnd('/','\') -ine $feed.TrimEnd('/','\')) { throw "$($candidate.id) was not restored from this run's local feed." }
        $cachedPackage = Join-Path $installed ($candidate.id.ToLowerInvariant() + '.' + $PackageVersion.ToLowerInvariant() + '.nupkg')
        $cachedAssembly = Join-Path $installed $candidate.assemblyEntry
        $outputAssembly = Join-Path $output ($candidate.id + '.dll')
        if ((File-Hash $cachedPackage) -cne $candidate.sha256 -or (File-Hash $cachedAssembly) -cne $candidate.assemblySha256 -or (File-Hash $outputAssembly) -cne $candidate.assemblySha256) { throw "$($candidate.id) package/cache/output SHA256 mismatch." }
        $provenance += [ordered]@{ id=$candidate.id; version=$PackageVersion; restoredSource=$metadata.source; packageSha256=$candidate.sha256; cachedPackageSha256=(File-Hash $cachedPackage); assemblySha256=$candidate.assemblySha256; outputAssemblySha256=(File-Hash $outputAssembly); matched=$true }
    }
    Write-Json (Join-Path $run 'provenance.json') $provenance
    $null = Invoke-Dotnet 'consumer' @((Join-Path $output 'OptionalModules.PackageConsumer.dll'), '--report', (Join-Path $run 'consumer-result.json'), '--candidate-manifest', (Join-Path $run 'candidate-packages.json')) 30
    $result = Get-Content -Raw -LiteralPath (Join-Path $run 'consumer-result.json') | ConvertFrom-Json
    $httpChecks = @($result.checks | Where-Object { $null -ne $_.statusCode })
    if ('scalar-mobile-css' -notin $httpChecks.name) { throw 'Consumer did not request the Scalar mobile stylesheet.' }
    if (-not $result.passed -or $result.checks.Count -ne $expectedChecks -or $httpChecks.Count -ne $expectedHttp -or $result.assemblies.Count -ne $ids.Count) { throw 'Consumer report is incomplete.' }
    if ($BrowserUI) {
        $assetPackages = foreach ($id in $packIds | Where-Object { $_.EndsWith('.Assets') }) {
            $package = Join-Path $feed "$id.$PackageVersion.nupkg"
            $installed = Join-Path $cache $assets.libraries["$id/$PackageVersion"].path
            $hash = File-Hash $package
            if ($hash -ne (File-Hash (Join-Path $installed "$id.$PackageVersion.nupkg".ToLowerInvariant()))) {
                throw "$id does not match the local package."
            }
            [ordered]@{ id=$id; version=$PackageVersion; sha256=$hash; path=$package }
        }
        Write-Json (Join-Path $run 'ui-assets.json') $assetPackages
        $null = Invoke-Dotnet 'publish-ui' (@('publish', $project, '-f', $Framework, '-c', 'Release', '--no-restore', '-o', (Join-Path $run 'publish')) + $properties)
        foreach ($dir in $output, (Join-Path $run 'publish')) {
            foreach ($file in 'Knife4j/LICENSE.txt','Scalar/LICENSE.txt','Scalar/THIRD_PARTY_NOTICES') {
                if (!(Test-Path (Join-Path $dir "BingUI/$file"))) { throw "Missing UI notice $file." }
            }
            if ((File-Hash "$dir/BingUI/Knife4j/knife4j-openapi3-ui-4.5.0.jar") -ne (File-Hash $env:BING_KNIFE4J_JAR) -or
                (File-Hash "$dir/BingUI/Scalar/standalone.js") -ne (File-Hash $env:BING_SCALAR_SCRIPT)) { throw 'Unexpected UI asset bytes.' }
        }
        node (Join-Path $repo 'tests/browser/package-ui.cjs') (Join-Path $run 'publish/OptionalModules.PackageConsumer.dll') |
            Tee-Object -FilePath (Join-Path $run 'browser-ui.log')
        if ($LASTEXITCODE -ne 0) { throw 'Package UI browser tests failed.' }
    }
    $status = 'PASS'
    Write-Host "OPTIONAL_PACKAGE_GATE_PASS framework=$Framework version=$PackageVersion checks=$expectedChecks http=$expectedHttp assemblies=$($ids.Count) evidence=$run"
} catch {
    $failure = $_.Exception.ToString()
    throw
} finally {
    foreach ($key in $savedEnvironment.Keys) { [Environment]::SetEnvironmentVariable($key, $savedEnvironment[$key], 'Process') }
    Write-Json (Join-Path $run 'result.json') ([ordered]@{
        status=$status; browserUI=$BrowserUI.IsPresent; framework=$Framework; packageVersion=$PackageVersion; packedByThisRun=(-not $SkipPack)
        candidatePackages=$candidatePackages; provenance=$provenance; commands=$commands.ToArray(); failure=$failure
        externalCiStatus='NOT_RUN_BY_LOCAL_SCRIPT'
    })
}
