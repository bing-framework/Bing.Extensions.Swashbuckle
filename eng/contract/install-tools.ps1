$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Push-Location $PSScriptRoot
try {
    npm ci --ignore-scripts
    if ($LASTEXITCODE -ne 0) { throw 'Unable to install locked Spectral dependencies.' }
} finally { Pop-Location }

$taskVersion = '1.34.1'
$taskOs = if ($IsWindows) { 'windows' } elseif ($IsMacOS) { 'darwin' } elseif ($IsLinux) { 'linux' } else { throw 'Unsupported OS for oasdiff.' }
$taskArch = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()) {
    'X64' { 'amd64' }
    'Arm64' { 'arm64' }
    default { throw 'oasdiff requires x64 or arm64.' }
}
if ($taskOs -eq 'darwin') { $taskArch = 'all' }
$taskDirectory = Join-Path $taskRoot "artifacts/tools/oasdiff/$taskVersion/$taskOs-$taskArch"
$taskExecutable = Join-Path $taskDirectory $(if ($IsWindows) { 'oasdiff.exe' } else { 'oasdiff' })
if (Test-Path -LiteralPath $taskExecutable) {
    $taskInstalledVersion = & $taskExecutable --version
    if ($LASTEXITCODE -eq 0 -and $taskInstalledVersion -match "\b$([regex]::Escape($taskVersion))\b") {
        Write-Output "OASDIFF_PATH=$taskExecutable"
        exit 0
    }
    throw "Unexpected oasdiff version at $taskExecutable; remove that tool directory before reinstalling."
}
New-Item -ItemType Directory -Force -Path $taskDirectory | Out-Null
$taskAsset = "oasdiff_${taskVersion}_${taskOs}_${taskArch}.tar.gz"
$taskUrl = "https://github.com/oasdiff/oasdiff/releases/download/v$taskVersion"
$taskArchive = Join-Path $taskDirectory $taskAsset
Invoke-WebRequest "$taskUrl/$taskAsset" -OutFile $taskArchive
$taskChecksumFile = Join-Path $taskDirectory 'checksums.txt'
Invoke-WebRequest "$taskUrl/checksums.txt" -OutFile $taskChecksumFile
$taskChecksums = Get-Content -LiteralPath $taskChecksumFile -Raw
$taskExpected = ($taskChecksums -split "`n" | Where-Object { $_ -match "\s+$([regex]::Escape($taskAsset))\s*$" }) -split '\s+' | Select-Object -First 1
if (-not $taskExpected -or (Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash -ne $taskExpected) {
    throw 'oasdiff release checksum mismatch.'
}
tar -xzf $taskArchive -C $taskDirectory
if ($LASTEXITCODE -ne 0) { throw 'Unable to extract oasdiff release.' }
if (-not $IsWindows) { & chmod +x $taskExecutable }
& $taskExecutable --version
if ($LASTEXITCODE -ne 0) { throw 'oasdiff tool failed to start.' }
Write-Output "OASDIFF_PATH=$taskExecutable"
